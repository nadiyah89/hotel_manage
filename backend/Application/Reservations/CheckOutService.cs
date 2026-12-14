using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Reservations;

/// <summary>
/// Authoritative application service for hotel check-out.
/// Enforces settled balance, transitions room to Dirty/CleaningRequired,
/// transitions linked reservations to Checked out, closes the persistent folio,
/// creates high-priority housekeeping turnaround task, and emits audit logs.
/// </summary>
public class CheckOutService(
    ApplicationDbContext db,
    BillingService billing,
    ILogger<CheckOutService> logger,
    HotelAuditService? auditService = null,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null,
    WakeUpCallService? wakeUpCallService = null)
{
    /// <summary>
    /// Performs checkout for the given stay ID.
    /// Returns null on success; returns user-facing error on failure.
    /// </summary>
    public async Task<string?> CheckOutAsync(int stayId, string actor, int? propertyId = null)
    {
        var stayQuery = db.CheckIns.AsQueryable();
        if (propertyId.HasValue)
        {
            stayQuery = stayQuery.Where(s => s.PropertyId == propertyId.Value);
        }

        var stay = await stayQuery.FirstOrDefaultAsync(s => s.Id == stayId);
        if (stay == null)
            return "Stay record not found.";

        if (await db.StayDepartures.AnyAsync(d => d.CheckInId == stayId))
            return "This guest stay has already departed.";

        // Enforce zero or settled balance via Folio
        var folio = await billing.FolioAsync(stayId);
        if (folio == null)
            return "Could not compute stay folio.";

        if (!folio.IsSettled)
            return $"Cannot check out with an outstanding balance of {folio.OutstandingBalance:F2}. Please settle all charges before departure.";

        // Check if any open non-cancelled and unpaid food orders remain (orders billed to room are settled via folio)
        var hasUnpaidOrders = await db.FoodOrders.AnyAsync(o =>
            o.RoomId == stay.RoomId &&
            o.CreatedAt >= stay.CheckInDate &&
            o.PaymentStatus != "Paid" &&
            o.PaymentStatus != "BilledToRoom" &&
            o.Status != "Cancelled");

        if (hasUnpaidOrders)
            return "Please settle or close open dining orders for this room before check-out.";

        var activeValetCustody = await db.ValetParkingRecords.AnyAsync(v =>
            v.CheckInId == stayId && v.Status != "ReturnedToGuest");
        if (activeValetCustody)
            return "Please return the guest's valet vehicle and close valet custody before check-out.";

        var storedOrInTransitLuggage = await db.LuggageRecords.AnyAsync(l =>
            l.CheckInId == stayId && (l.Status == "CheckedIn" || l.Status == "InTransit" || l.Status == "Stored"));
        if (storedOrInTransitLuggage)
            return "Please deliver or release all luggage before check-out.";

        var laundryInCustody = await db.LaundryOrders.AnyAsync(o =>
            o.CheckInId == stayId &&
            o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Delivered &&
            o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Cancelled);
        if (laundryInCustody)
            return "Please deliver or complete all laundry orders before check-out.";

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            // 1. Record departure
            var departure = new StayDeparture
            {
                CheckInId = stayId,
                DepartedAt = DateTime.UtcNow,
                RecordedBy = actor
            };
            db.StayDepartures.Add(departure);

            // 2. Set room to Dirty / Cleaning Required
            var roomOp = await db.RoomOperations.FindAsync(stay.RoomId);
            if (roomOp == null)
            {
                roomOp = new RoomOperation { RoomId = stay.RoomId };
                db.RoomOperations.Add(roomOp);
            }
            roomOp.CleaningStatus = CleaningStatus.Dirty;
            roomOp.UpdatedAt = DateTime.UtcNow;
            roomOp.UpdatedBy = actor;

            // 3. Set linked reservation status to "Checked out"
            var linkedBookings = await db.GuestBookings
                .Where(b => b.RoomId == stay.RoomId && b.Status == "Checked in")
                .ToListAsync();

            foreach (var booking in linkedBookings)
            {
                booking.Status = "Checked out";
            }

            // 4. Phase 2: Close persistent Folio
            var persistentFolio = await db.Folios.FirstOrDefaultAsync(f => f.CheckInId == stayId && f.Status == FolioStatus.Open);
            if (persistentFolio != null)
            {
                persistentFolio.Status = FolioStatus.Closed;
                persistentFolio.ClosedAt = DateTime.UtcNow;
                persistentFolio.ConcurrencyToken = Guid.NewGuid().ToString("N");
            }

            var futureTransport = await db.TransportBookings
                .Where(t => t.CheckInId == stayId && (t.Status == "Scheduled" || t.Status == "Dispatched" || t.Status == "InProgress"))
                .ToListAsync();
            foreach (var booking in futureTransport)
            {
                booking.Status = "Cancelled";
                booking.CancelledAt = DateTime.UtcNow;
                booking.Notes = string.IsNullOrWhiteSpace(booking.Notes)
                    ? $"Auto-cancelled on checkout by {actor}."
                    : $"{booking.Notes} | Auto-cancelled on checkout by {actor}.";
            }

            var openConcierge = await db.ConciergeRequests
                .Where(c => c.StayId == stayId && c.Status != "Completed" && c.Status != "Cancelled")
                .ToListAsync();
            foreach (var request in openConcierge)
            {
                request.Status = "Cancelled";
                request.CancelledAt = DateTime.UtcNow;
                request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                    ? $"Auto-cancelled on checkout by {actor}."
                    : $"{request.Notes} | Auto-cancelled on checkout by {actor}.";
            }

            var activeServiceRequests = await db.GuestServiceRequests
                .Where(r => r.CheckInId == stayId && GuestRequestStatus.ActiveStatuses.Contains(r.Status))
                .ToListAsync();
            foreach (var request in activeServiceRequests)
            {
                request.Status = GuestRequestStatus.Cancelled;
                request.CancelledAt = DateTime.UtcNow;
                request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                    ? $"Auto-cancelled on checkout by {actor}."
                    : $"{request.Notes} | Auto-cancelled on checkout by {actor}.";
            }

            // 5. Phase 2: Automatically generate or reuse high-priority Housekeeping task for room turnaround
            var room = await db.Room.FindAsync(stay.RoomId);
            var housekeepingTask = await db.HousekeepingTasks
                .FirstOrDefaultAsync(t =>
                    t.RoomId == stay.RoomId &&
                    t.TaskType == HousekeepingTaskType.CheckOutCleaning &&
                    (t.Status == HousekeepingTaskStatus.Pending ||
                     t.Status == HousekeepingTaskStatus.InProgress ||
                     t.Status == HousekeepingTaskStatus.Completed));

            if (housekeepingTask == null)
            {
                housekeepingTask = new HousekeepingTask
                {
                    RoomId = stay.RoomId,
                    RoomName = room?.Name ?? $"Room #{stay.RoomId}",
                    TaskType = HousekeepingTaskType.CheckOutCleaning,
                    Priority = HousekeepingPriority.High,
                    Status = HousekeepingTaskStatus.Pending,
                    Notes = $"Guest '{stay.GuestName}' departed (Stay #{stayId}). Room turnover required.",
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actor
                };
                db.HousekeepingTasks.Add(housekeepingTask);
            }
            else
            {
                housekeepingTask.Priority = HousekeepingPriority.High;
                housekeepingTask.Notes = string.IsNullOrWhiteSpace(housekeepingTask.Notes)
                    ? $"Guest '{stay.GuestName}' departed (Stay #{stayId}). Room turnover required."
                    : $"{housekeepingTask.Notes} | Guest '{stay.GuestName}' departed (Stay #{stayId}). Room turnover required.";
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            // 6. Emit audit log
            logger.LogInformation(
                "[SharannOS Audit] Guest '{GuestName}' (Stay {StayId}, Room {RoomId}) checked out by {Actor}. Balance: {Outstanding}. Room transitioned to Dirty and Housekeeping task #{TaskId} created.",
                stay.GuestName, stayId, stay.RoomId, actor, folio.OutstandingBalance, housekeepingTask.Id);

            if (auditService != null)
            {
                await auditService.LogAsync(
                    nameof(CheckIn),
                    stayId.ToString(),
                    HotelAuditActions.CheckOut,
                    actor,
                    new { RoomId = stay.RoomId, Guest = stay.GuestName, FolioClosed = persistentFolio?.Id, HousekeepingTaskId = housekeepingTask.Id });
            }

            if (wakeUpCallService != null)
            {
                await wakeUpCallService.SuppressForCheckoutAsync(stayId, actor);
            }

            // Central Automation Engine event publishing (Isolated from checkout transaction outcome)
            if (automationEngine != null)
            {
                try
                {
                    await automationEngine.PublishAsync(
                        Dotnetdashboard.Domain.Automation.AutomationEventTypes.CheckOutCompleted,
                        nameof(CheckIn),
                        stayId.ToString(),
                        new
                        {
                            GuestName = stay.GuestName,
                            Email = stay.Email,
                            MobileNo = stay.MobileNo,
                            RoomNumber = stay.RoomId.ToString(),
                            CheckInDate = stay.CheckInDate.ToString("dd MMM yyyy"),
                            CheckOutDate = stay.CheckOutDate.ToString("dd MMM yyyy")
                        },
                        stay.PropertyId,
                        actor);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to publish CheckOutCompleted event for Stay {StayId} (isolated)", stayId);
                }
            }

            return null; // Success
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            logger.LogError(ex, "[SharannOS Error] Failed to check out stay {StayId}.", stayId);
            throw;
        }
    }

    /// <summary>
    /// Loads the authoritative folio for a given stay.
    /// </summary>
    public async Task<FolioViewModel?> GetFolioAsync(int stayId)
    {
        return await billing.FolioAsync(stayId);
    }
}
