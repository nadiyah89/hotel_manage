using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting;

/// <summary>
/// Authoritative operations service generating live departmental queues for the Manager Command Center.
/// </summary>
public class ManagerCommandCenterService(
    ApplicationDbContext db,
    INightAuditService? nightAuditService = null)
{
    public async Task<ManagerCommandCenterViewModel> GetCommandCenterAsync(int propertyId = 1, DateTime? asOf = null)
    {
        var now = DateTime.UtcNow;
        DateTime today;
        if (asOf.HasValue)
        {
            today = asOf.Value.Date;
        }
        else if (nightAuditService != null)
        {
            var bd = await nightAuditService.GetCurrentBusinessDateAsync();
            today = bd.CurrentBusinessDate.Date;
        }
        else
        {
            today = now.Date;
        }

        var totalRooms = await db.Room.CountAsync(r => r.Status == 1 && r.PropertyId == propertyId);
        var roomOps = await db.RoomOperations.AsNoTracking().Where(o => db.Room.Any(r => r.ID == o.RoomId && r.PropertyId == propertyId)).ToListAsync();

        var cleanRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Clean);
        var dirtyRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Dirty);
        var cleaningRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Cleaning);
        var inspectedRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Inspected);
        var maintenanceRooms = roomOps.Count(o => CleaningStatus.OutOfInventory.Contains(o.CleaningStatus));
        var occupiedRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Occupied);
        var availableRooms = Math.Max(0, totalRooms - occupiedRooms - maintenanceRooms);

        // Front Desk Queues
        var arrivalsExpected = await db.GuestBookings.CountAsync(b =>
            b.PropertyId == propertyId && b.CheckInDate.Date == today && b.Status == "Confirmed");
        var pendingCheckIns = await db.GuestBookings.CountAsync(b =>
            b.PropertyId == propertyId && b.CheckInDate.Date == today && (b.Status == "Confirmed" || b.Status == "Pending"));
        var departuresExpected = await db.CheckIns.CountAsync(s =>
            s.PropertyId == propertyId && s.CheckOutDate.Date == today && !db.StayDepartures.Any(d => d.CheckInId == s.Id));
        var pendingCheckOuts = departuresExpected;

        var inHouseGuests = await db.CheckIns.CountAsync(s =>
            s.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == s.Id));

        var arrivingPhones = await db.GuestBookings
            .Where(b => b.PropertyId == propertyId && b.CheckInDate.Date == today && b.Status == "Confirmed")
            .Select(b => b.MobileNo)
            .ToListAsync();
        var vipArrivals = await db.GuestProfiles
            .CountAsync(p => arrivingPhones.Contains(p.MobileNo) && p.VipTier != GuestVipTier.Standard);

        // Housekeeping Tasks
        var hkTasks = await db.HousekeepingTasks.AsNoTracking()
            .Where(t => db.Room.Any(r => r.ID == t.RoomId && r.PropertyId == propertyId))
            .ToListAsync();
        var hkPending = hkTasks.Count(t => t.Status == "Pending");
        var hkInProgress = hkTasks.Count(t => t.Status == "InProgress");
        var hkAwaitingInspection = hkTasks.Count(t => t.Status == "Completed" && !t.InspectedAt.HasValue);

        // Guest Requests & SLA Breaches
        var activeRequests = await db.GuestServiceRequests
            .Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) &&
                        ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                         (r.RoomId.HasValue && db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId == propertyId)) ||
                         (propertyId == 1 &&
                          (!r.CheckInId.HasValue || !db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId != 1)) &&
                          (!r.RoomId.HasValue || !db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId != 1)))))
            .ToListAsync();
        var openRequests = activeRequests.Count;
        var overdueSlas = activeRequests.Count(r => r.DueAt < now);

        // Departmental Queues
        var openFoodOrders = await db.FoodOrders.CountAsync(o =>
            o.PropertyId == propertyId && (o.Status == "New" || o.Status == "Ordered" || o.Status == "Accepted" || o.Status == "Preparing"));
        var scheduledTransports = await db.TransportBookings.CountAsync(t =>
            (t.Status == "Scheduled" || t.Status == "Dispatched") &&
            (t.PropertyId == propertyId || (!t.PropertyId.HasValue &&
            ((t.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == t.CheckInId.Value && s.PropertyId == propertyId)) ||
             (t.RoomId.HasValue && db.Room.Any(rm => rm.ID == t.RoomId.Value && rm.PropertyId == propertyId))))));

        // Outstanding exposure reconciled with persistent open folios and payments
        var payments = await db.StayPayments
            .Where(p => p.Status != "Voided" && p.Status != "Refunded" && db.CheckIns.Any(s => s.Id == p.CheckInId && s.PropertyId == propertyId))
            .ToListAsync();
        var activeStays = await db.CheckIns
            .Where(s => s.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .ToListAsync();

        var openFolios = await db.Folios
            .Include(f => f.Items)
            .Include(f => f.Payments)
            .AsNoTracking()
            .Where(f => f.Status == FolioStatus.Open && db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId))
            .ToDictionaryAsync(f => f.CheckInId);

        decimal totalOutstanding = 0m;
        foreach (var stay in activeStays)
        {
            if (openFolios.TryGetValue(stay.Id, out var folio))
            {
                if (folio.OutstandingBalance > 0) totalOutstanding += folio.OutstandingBalance;
            }
            else
            {
                var paidForStay = payments.Where(p => p.CheckInId == stay.Id).Sum(p => p.Amount);
                var balance = (stay.TotalAmount - stay.AdvancePaid) - paidForStay;
                if (balance > 0) totalOutstanding += balance;
            }
        }

        // --- Phase 4 Operational Queues ---
        var todaySpaAppointments = await db.SpaBookings
            .CountAsync(s => s.PropertyId == propertyId && s.ScheduledStartTime.Date == today && s.Status != "Cancelled");

        var valetRetrievalRequests = await db.ValetParkingRecords
            .CountAsync(v => (v.Status == "RetrievalRequested" || v.Status == "Requested") &&
                             ((v.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == v.CheckInId.Value && s.PropertyId == propertyId)) ||
                              (v.RoomId.HasValue && db.Room.Any(rm => rm.ID == v.RoomId.Value && rm.PropertyId == propertyId))));

        var todayEvents = await db.MeetingBookings
            .CountAsync(e => e.PropertyId == propertyId && e.StartDateTime.Date == today && e.Status != "Cancelled");

        var upcomingBeoDeadlines = await db.BanquetEventOrders
            .CountAsync(b => b.PropertyId == propertyId && !b.IsCurrentApproved && b.EventDate >= now.Date && b.EventDate <= now.Date.AddDays(2));

        var corporateCreditExceptions = await db.CorporateAccounts
            .CountAsync(c => c.CurrentOutstandingArBalance > c.CreditLimit);

        var cityLedgerOverdueItems = await db.CityLedgerInvoices
            .CountAsync(i => i.Status != "Paid" && i.DueDate < now);

        var departedCheckInIds = await db.StayDepartures
            .Where(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId))
            .Select(d => d.CheckInId)
            .ToListAsync();
        var nightAuditExceptions = await db.CheckIns
            .CountAsync(c => c.PropertyId == propertyId && c.CheckOutDate.Date <= today && !departedCheckInIds.Contains(c.Id));

        return new ManagerCommandCenterViewModel
        {
            PropertyId = propertyId,
            PropertyName = "Sharann Luxury Palace & Resorts",
            AsOf = now,
            TotalRooms = totalRooms,
            CleanRooms = cleanRooms,
            DirtyRooms = dirtyRooms,
            CleaningRooms = cleaningRooms,
            InspectedRooms = inspectedRooms,
            MaintenanceRooms = maintenanceRooms,
            AvailableRooms = availableRooms,
            ArrivalsExpected = arrivalsExpected,
            PendingCheckIns = pendingCheckIns,
            DeparturesExpected = departuresExpected,
            PendingCheckOuts = pendingCheckOuts,
            VIPArrivals = vipArrivals,
            InHouseGuests = inHouseGuests,
            HousekeepingPendingTasks = hkPending,
            HousekeepingInProgressTasks = hkInProgress,
            HousekeepingAwaitingInspection = hkAwaitingInspection,
            OpenGuestRequests = openRequests,
            OverdueSLAs = overdueSlas,
            OpenFoodOrders = openFoodOrders,
            OpenMaintenance = maintenanceRooms,
            OutstandingPayments = totalOutstanding,
            ScheduledTransports = scheduledTransports,
            TodaySpaAppointments = todaySpaAppointments,
            ValetRetrievalRequests = valetRetrievalRequests,
            TodayEvents = todayEvents,
            UpcomingBeoDeadlines = upcomingBeoDeadlines,
            CorporateCreditExceptions = corporateCreditExceptions,
            CityLedgerOverdueItems = cityLedgerOverdueItems,
            NightAuditExceptions = nightAuditExceptions,
            VenueConflicts = 0
        };
    }
}
