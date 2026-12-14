using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Reservations;

public sealed record RoomUpgradeQuote(
    int CheckInId,
    int CurrentRoomId,
    string CurrentRoomName,
    decimal CurrentRate,
    int NewRoomId,
    string NewRoomName,
    decimal NewRate,
    decimal RateDifferencePerNight,
    int RemainingNights,
    decimal TotalBaseCharge,
    decimal EstimatedTax,
    decimal TotalUpgradeCost,
    bool IsCleanAndReady,
    string HousekeepingStatus);

public sealed record RoomUpgradeResult(
    bool Success,
    string? ErrorMessage,
    RoomUpgradeRecord? UpgradeRecord = null,
    int? FolioItemId = null,
    decimal AmountCharged = 0m);

/// <summary>
/// Authoritative domain service governing room upgrades, moves, and historical movement ledger.
/// Enforces property isolation, availability validation, housekeeping readiness, rate snapshotting,
/// and idempotent folio billing.
/// </summary>
public class RoomUpgradeService(
    ApplicationDbContext db,
    RoomAvailabilityService availability,
    FolioLedgerService folioLedger,
    TaxService taxService,
    HotelAuditService auditService,
    ILogger<RoomUpgradeService> logger,
    WakeUpCallService? wakeUpCallService = null)
{
    /// <summary>
    /// Computes a quotation for upgrading or moving a guest to a new room.
    /// </summary>
    public async Task<(RoomUpgradeQuote? Quote, string? Error)> QuoteUpgradeAsync(
        int checkInId,
        int newRoomId,
        int activePropertyId = 1)
    {
        var checkIn = await db.CheckIns.FindAsync(checkInId);
        if (checkIn == null) return (null, "Check-in record not found.");

        if (checkIn.PropertyId != activePropertyId)
            return (null, $"Cross-property upgrade blocked. Stay belongs to Property {checkIn.PropertyId}.");

        var currentRoom = await db.Room.FindAsync(checkIn.RoomId);
        if (currentRoom == null) return (null, "Current room record not found.");

        if (currentRoom.ID == newRoomId)
            return (null, "Guest is already assigned to this room.");

        var newRoom = await db.Room.FindAsync(newRoomId);
        if (newRoom == null || newRoom.Status != 1)
            return (null, "Target room does not exist or is inactive.");

        if (newRoom.PropertyId != activePropertyId)
            return (null, $"Cross-property room selection blocked. Target room belongs to Property {newRoom.PropertyId}.");

        var currentRate = (decimal)(currentRoom.Price ?? 0);
        var newRate = (decimal)(newRoom.Price ?? 0);
        var diffPerNight = Math.Max(0m, newRate - currentRate);

        var remainingNights = Math.Max(1, (checkIn.CheckOutDate.Date - DateTime.UtcNow.Date).Days);
        var baseTotal = diffPerNight * remainingNights;

        var taxBreakdown = taxService.CalculateRoomTax(newRate, baseTotal);
        var totalCost = baseTotal + taxBreakdown.TotalTax;

        var roomOp = await db.RoomOperations.FindAsync(newRoomId);
        var hkStatus = roomOp?.CleaningStatus ?? CleaningStatus.Uninspected;
        var isClean = CleaningStatus.IsReadyForGuest(hkStatus);

        return (new RoomUpgradeQuote(
            CheckInId: checkInId,
            CurrentRoomId: currentRoom.ID,
            CurrentRoomName: currentRoom.Name,
            CurrentRate: currentRate,
            NewRoomId: newRoom.ID,
            NewRoomName: newRoom.Name,
            NewRate: newRate,
            RateDifferencePerNight: diffPerNight,
            RemainingNights: remainingNights,
            TotalBaseCharge: baseTotal,
            EstimatedTax: taxBreakdown.TotalTax,
            TotalUpgradeCost: totalCost,
            IsCleanAndReady: isClean,
            HousekeepingStatus: hkStatus
        ), null);
    }

    /// <summary>
    /// Executes a room upgrade or room move with complete financial safety and immutable audit logging.
    /// </summary>
    public async Task<RoomUpgradeResult> ExecuteUpgradeAsync(
        int checkInId,
        int newRoomId,
        string upgradeType,
        string reason,
        string actor,
        string? authorizedBy = null,
        string? clientOperationId = null,
        int activePropertyId = 1)
    {
        if (!RoomUpgradeType.All.Contains(upgradeType, StringComparer.OrdinalIgnoreCase))
            return new RoomUpgradeResult(false, $"Invalid upgrade type '{upgradeType}'.");

        var checkIn = await db.CheckIns.FirstOrDefaultAsync(c => c.Id == checkInId);
        if (checkIn == null) return new RoomUpgradeResult(false, "Check-in stay not found.");

        var isDeparted = await db.StayDepartures.AnyAsync(d => d.CheckInId == checkInId);
        if (isDeparted) return new RoomUpgradeResult(false, "Cannot upgrade or move a stay that has already departed.");

        // Property Isolation Check
        if (checkIn.PropertyId != activePropertyId)
            return new RoomUpgradeResult(false, $"Cross-property upgrade blocked. Stay belongs to Property {checkIn.PropertyId}.");

        var currentRoom = await db.Room.FindAsync(checkIn.RoomId);
        if (currentRoom == null) return new RoomUpgradeResult(false, "Current assigned room not found.");

        if (currentRoom.ID == newRoomId)
            return new RoomUpgradeResult(false, "Cannot upgrade stay into the same physical room.");

        var newRoom = await db.Room.FindAsync(newRoomId);
        if (newRoom == null || newRoom.Status != 1)
            return new RoomUpgradeResult(false, "Target room is inactive or not found.");

        if (newRoom.PropertyId != activePropertyId)
            return new RoomUpgradeResult(false, $"Cross-property room selection blocked. Target room belongs to Property {newRoom.PropertyId}.");

        // Housekeeping Readiness Check
        var newRoomOp = await db.RoomOperations.FindAsync(newRoomId);
        var targetHkStatus = newRoomOp?.CleaningStatus ?? CleaningStatus.Uninspected;
        if (!CleaningStatus.IsReadyForGuest(targetHkStatus) && !CleaningStatus.IsOutOfInventory(targetHkStatus))
            return new RoomUpgradeResult(false, $"Target Room #{newRoom.Name} is currently {targetHkStatus}. It must be Clean before assignment.");

        if (CleaningStatus.OutOfInventory.Contains(targetHkStatus, StringComparer.OrdinalIgnoreCase))
            return new RoomUpgradeResult(false, $"Target Room #{newRoom.Name} is currently {targetHkStatus} and unavailable.");

        // Availability Check
        var avail = await availability.CheckAsync(newRoomId, DateTime.UtcNow.Date, checkIn.CheckOutDate.Date);
        if (!avail.IsAvailable)
            return new RoomUpgradeResult(false, $"Target Room #{newRoom.Name} is unavailable: {avail.Reason}");

        // Financial Calculation
        var currentRate = (decimal)(currentRoom.Price ?? 0);
        var newRate = (decimal)(newRoom.Price ?? 0);
        var diffPerNight = Math.Max(0m, newRate - currentRate);
        var remainingNights = Math.Max(1, (checkIn.CheckOutDate.Date - DateTime.UtcNow.Date).Days);

        decimal totalBaseCharge = 0m;
        decimal taxAmount = 0m;
        decimal netCharge = 0m;

        if (upgradeType == RoomUpgradeType.PaidUpgrade)
        {
            totalBaseCharge = diffPerNight * remainingNights;
            var taxBreakdown = taxService.CalculateRoomTax(newRate, totalBaseCharge);
            taxAmount = taxBreakdown.TotalTax;
            netCharge = totalBaseCharge + taxAmount;
        }
        else
        {
            // Complimentary, ServiceRecovery, OperationalMove must NEVER charge upgrade revenue
            totalBaseCharge = 0m;
            taxAmount = 0m;
            netCharge = 0m;

            if (string.IsNullOrWhiteSpace(authorizedBy))
                authorizedBy = actor;

            if (string.IsNullOrWhiteSpace(reason))
                return new RoomUpgradeResult(false, $"Reason is mandatory for {upgradeType}.");
        }

        var opId = !string.IsNullOrWhiteSpace(clientOperationId) ? clientOperationId : Guid.NewGuid().ToString("N");
        var idempotencyKey = $"upgrade-{activePropertyId}-{checkIn.Id}-{currentRoom.ID}-{newRoom.ID}-{opId}";

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            int? postedFolioItemId = null;

            // Post to Folio if Paid Upgrade
            if (upgradeType == RoomUpgradeType.PaidUpgrade && netCharge > 0)
            {
                var folio = await folioLedger.GetOrCreateFolioForStayAsync(checkIn.Id, actor);
                if (folio.Status != FolioStatus.Open)
                    return new RoomUpgradeResult(false, $"Stay folio is {folio.Status} and cannot accept charges.");

                var folioItem = await folioLedger.PostChargeAsync(
                    folioId: folio.Id,
                    type: FolioItemType.RoomUpgrade,
                    description: $"Room Upgrade: #{currentRoom.Name} -> #{newRoom.Name} ({remainingNights} night{(remainingNights > 1 ? "s" : "")} @ {diffPerNight:F2}/night)",
                    quantity: 1,
                    unitPrice: totalBaseCharge,
                    taxAmount: taxAmount,
                    discountAmount: 0m,
                    actor: actor,
                    sourceType: "RoomUpgrade",
                    sourceId: checkIn.Id.ToString(),
                    idempotencyKey: idempotencyKey);

                postedFolioItemId = folioItem.Id;
            }

            // Append to RoomUpgradeRecords (immutable movement log)
            var upgradeRecord = new RoomUpgradeRecord
            {
                PropertyId = activePropertyId,
                CheckInId = checkIn.Id,
                PreviousRoomId = currentRoom.ID,
                NewRoomId = newRoom.ID,
                UpgradeType = upgradeType,
                Reason = reason.Trim(),
                PreviousRateSnapshot = currentRate,
                NewRateSnapshot = newRate,
                RateDifferencePerNight = diffPerNight,
                RemainingNights = remainingNights,
                TotalUpgradeCharge = netCharge,
                FolioItemId = postedFolioItemId,
                AuthorizedBy = authorizedBy ?? actor,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actor,
                Notes = $"Move from Room {currentRoom.Name} to {newRoom.Name} ({upgradeType})"
            };

            db.RoomUpgradeRecords.Add(upgradeRecord);

            // Reassign CheckIn to point to new room
            checkIn.RoomId = newRoom.ID;

            // Update Housekeeping statuses
            var currentRoomOp = await db.RoomOperations.FindAsync(currentRoom.ID);
            if (currentRoomOp == null)
            {
                currentRoomOp = new RoomOperation { RoomId = currentRoom.ID };
                db.RoomOperations.Add(currentRoomOp);
            }
            currentRoomOp.CleaningStatus = CleaningStatus.Dirty;
            currentRoomOp.Notes = $"Vacated via room move to Room #{newRoom.Name}";
            currentRoomOp.UpdatedAt = DateTime.UtcNow;
            currentRoomOp.UpdatedBy = actor;

            if (newRoomOp == null)
            {
                newRoomOp = new RoomOperation { RoomId = newRoom.ID };
                db.RoomOperations.Add(newRoomOp);
            }
            newRoomOp.CleaningStatus = CleaningStatus.Occupied;
            newRoomOp.Notes = $"Occupied via room move from Room #{currentRoom.Name}";
            newRoomOp.UpdatedAt = DateTime.UtcNow;
            newRoomOp.UpdatedBy = actor;

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            await auditService.LogAsync(
                nameof(RoomUpgradeRecord),
                upgradeRecord.Id.ToString(),
                $"RoomUpgrade_{upgradeType}",
                actor,
                new
                {
                    CheckInId = checkIn.Id,
                    FromRoom = currentRoom.Name,
                    ToRoom = newRoom.Name,
                    NetCharge = netCharge,
                    UpgradeType = upgradeType,
                    FolioItemId = postedFolioItemId
                });

            logger.LogInformation("[SharannOS Upgrade] CheckIn #{StayId} moved from Room #{From} to #{To} ({Type}). Net: {Net:F2}",
                checkIn.Id, currentRoom.Name, newRoom.Name, upgradeType, netCharge);

            if (wakeUpCallService != null)
            {
                await wakeUpCallService.PropagateRoomChangeAsync(checkIn.Id, newRoom.ID, newRoom.Name, actor);
            }

            await PropagateGuestServicesRoomChangeAsync(checkIn.Id, newRoom.ID, newRoom.Name, actor);

            return new RoomUpgradeResult(true, null, upgradeRecord, postedFolioItemId, netCharge);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            logger.LogError(ex, "[SharannOS Error] Room upgrade failed for CheckIn #{StayId}.", checkInId);
            throw;
        }
    }

    /// <summary>
    /// Retrieves chronological historical room movement records for a stay.
    /// </summary>
    public async Task<List<RoomUpgradeRecord>> GetStayUpgradeHistoryAsync(int checkInId)
    {
        return await db.RoomUpgradeRecords
            .Where(r => r.CheckInId == checkInId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();
    }

    private async Task PropagateGuestServicesRoomChangeAsync(int checkInId, int newRoomId, string newRoomName, string actor)
    {
        var now = DateTime.UtcNow;

        var requests = await db.GuestServiceRequests
            .Where(r => r.CheckInId == checkInId && GuestRequestStatus.ActiveStatuses.Contains(r.Status))
            .ToListAsync();
        foreach (var request in requests)
        {
            request.RoomId = newRoomId;
            request.RoomName = newRoomName;
            request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                ? $"Room changed to {newRoomName} by {actor}."
                : $"{request.Notes} | Room changed to {newRoomName} by {actor}.";
        }

        var conciergeRequests = await db.ConciergeRequests
            .Where(c => c.StayId == checkInId && c.Status != "Completed" && c.Status != "Cancelled")
            .ToListAsync();
        foreach (var request in conciergeRequests)
        {
            request.RoomId = newRoomId;
            request.RoomName = newRoomName;
            request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                ? $"Room changed to {newRoomName}."
                : $"{request.Notes} | Room changed to {newRoomName}.";
        }

        var luggageRecords = await db.LuggageRecords
            .Where(l => l.CheckInId == checkInId && (l.Status == "CheckedIn" || l.Status == "InTransit" || l.Status == "Stored"))
            .ToListAsync();
        foreach (var record in luggageRecords)
        {
            record.RoomId = newRoomId;
            record.RoomName = newRoomName;
            record.Notes = string.IsNullOrWhiteSpace(record.Notes)
                ? $"Room changed to {newRoomName}."
                : $"{record.Notes} | Room changed to {newRoomName}.";
        }

        var transportBookings = await db.TransportBookings
            .Where(t => t.CheckInId == checkInId && (t.Status == "Scheduled" || t.Status == "Dispatched" || t.Status == "InProgress"))
            .ToListAsync();
        foreach (var booking in transportBookings)
        {
            booking.RoomId = newRoomId;
            booking.RoomName = newRoomName;
            booking.Notes = string.IsNullOrWhiteSpace(booking.Notes)
                ? $"Room changed to {newRoomName}."
                : $"{booking.Notes} | Room changed to {newRoomName}.";
        }

        var valetRecords = await db.ValetParkingRecords
            .Where(v => v.CheckInId == checkInId && v.Status != "ReturnedToGuest")
            .ToListAsync();
        foreach (var record in valetRecords)
        {
            record.RoomId = newRoomId;
            record.RoomName = newRoomName;
            record.Notes = string.IsNullOrWhiteSpace(record.Notes)
                ? $"Room changed to {newRoomName}."
                : $"{record.Notes} | Room changed to {newRoomName}.";
        }

        var laundryOrders = await db.LaundryOrders
            .Where(l => l.CheckInId == checkInId && l.Status != LaundryOrderStatus.Delivered && l.Status != LaundryOrderStatus.Cancelled)
            .ToListAsync();
        foreach (var laundry in laundryOrders)
        {
            laundry.RoomId = newRoomId;
            laundry.RoomName = newRoomName;
        }

        await db.SaveChangesAsync();

        if (requests.Count + conciergeRequests.Count + luggageRecords.Count + transportBookings.Count + valetRecords.Count + laundryOrders.Count > 0)
        {
            await auditService.LogAsync(
                "CheckIn",
                checkInId.ToString(),
                "GuestServicesRoomChangePropagated",
                actor,
                new
                {
                    RoomId = newRoomId,
                    RoomName = newRoomName,
                    UpdatedAt = now,
                    Requests = requests.Count,
                    Concierge = conciergeRequests.Count,
                    Luggage = luggageRecords.Count,
                    Transport = transportBookings.Count,
                    Valet = valetRecords.Count,
                    Laundry = laundryOrders.Count
                });
        }
    }
}
