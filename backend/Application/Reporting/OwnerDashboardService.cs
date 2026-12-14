using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting;

/// <summary>
/// Authoritative intelligence service calculating executive metrics for the Owner Mobile Application.
/// All KPI and revenue aggregation occurs strictly server-side.
/// </summary>
public class OwnerDashboardService(
    ApplicationDbContext db,
    INightAuditService? nightAuditService = null)
{
    public async Task<OwnerDashboardViewModel> GetDashboardAsync(int propertyId = 1, DateTime? asOf = null, string period = "today")
    {
        DateTime targetDate;
        if (asOf.HasValue)
        {
            targetDate = asOf.Value.Date;
        }
        else if (nightAuditService != null)
        {
            var bd = await nightAuditService.GetCurrentBusinessDateAsync();
            targetDate = bd.CurrentBusinessDate.Date;
        }
        else
        {
            targetDate = DateTime.UtcNow.Date;
        }
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(targetDate.Year, targetDate.Month, 1);
        var periodKey = (period ?? "today").Trim().ToLowerInvariant();
        var periodStart = periodKey switch
        {
            "yesterday" => targetDate.AddDays(-1),
            "7d" or "7days" or "7-days" => targetDate.AddDays(-6),
            "mtd" => monthStart,
            _ => targetDate
        };
        var periodEndExclusive = periodKey == "yesterday" ? targetDate : targetDate.AddDays(1);
        var businessDate = periodKey == "yesterday" ? targetDate.AddDays(-1) : targetDate;

        var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        var propertyName = await db.HotelProperties.AsNoTracking()
            .Where(p => p.Id == propertyId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync();

        var totalRooms = await db.Room.CountAsync(r => r.Status == 1 && r.PropertyId == propertyId);
        var roomOps = await db.RoomOperations.AsNoTracking().Where(o => db.Room.Any(r => r.ID == o.RoomId && r.PropertyId == propertyId)).ToListAsync();

        var cleanRooms = roomOps.Count(o => CleaningStatus.IsReadyForGuest(o.CleaningStatus));
        var cleaningRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Cleaning);
        var awaitingInspectionRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Inspected);
        var occupiedRooms = await db.CheckIns.CountAsync(s => s.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == s.Id));
        var dirtyRooms = roomOps.Count(o => o.CleaningStatus == CleaningStatus.Dirty);
        var maintenanceRooms = roomOps.Count(o => CleaningStatus.OutOfInventory.Contains(o.CleaningStatus));
        var availableRooms = Math.Max(0, totalRooms - occupiedRooms - maintenanceRooms);

        var occupancyPercent = totalRooms > 0
            ? Math.Round(((decimal)occupiedRooms / totalRooms) * 100m, 1)
            : 0m;

        // Arrivals & Departures
        var arrivalsToday = periodKey switch
        {
            "yesterday" => await db.CheckIns.CountAsync(s => s.PropertyId == propertyId && s.CheckInDate.Date == businessDate),
            "7d" or "7days" or "7-days" or "mtd" => await db.CheckIns.CountAsync(s => s.PropertyId == propertyId && s.CheckInDate.Date >= periodStart && s.CheckInDate.Date < periodEndExclusive),
            _ => await db.CheckIns.CountAsync(s => s.PropertyId == propertyId && s.CheckInDate.Date == businessDate)
        };

        var departuresToday = periodKey switch
        {
            "yesterday" => await db.StayDepartures.CountAsync(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId) && d.DepartedAt.Date == businessDate),
            "7d" or "7days" or "7-days" or "mtd" => await db.StayDepartures.CountAsync(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId) && d.DepartedAt.Date >= periodStart && d.DepartedAt.Date < periodEndExclusive),
            _ => await db.StayDepartures.CountAsync(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId) && d.DepartedAt.Date == targetDate)
        };

        var stayOvers = await db.CheckIns.CountAsync(s =>
            s.PropertyId == propertyId &&
            s.CheckInDate.Date < targetDate &&
            s.CheckOutDate.Date > targetDate &&
            !db.StayDepartures.Any(d => d.CheckInId == s.Id));

        var cancellationsToday = await db.GuestBookings.CountAsync(b =>
            b.PropertyId == propertyId && b.Status == "Cancelled" && b.CancelledAt.HasValue && b.CancelledAt.Value.Date == targetDate);
        var noShowsToday = await db.GuestBookings.CountAsync(b =>
            b.PropertyId == propertyId && b.Status == "No-show" && b.CheckInDate.Date == targetDate);

        // VIP Arrivals
        var arrivingStaysQuery = db.CheckIns.AsNoTracking().Where(s => s.PropertyId == propertyId);
        if (periodKey == "7d" || periodKey == "7days" || periodKey == "7-days" || periodKey == "mtd")
        {
            arrivingStaysQuery = arrivingStaysQuery.Where(s => s.CheckInDate.Date >= periodStart && s.CheckInDate.Date < periodEndExclusive);
        }
        else
        {
            arrivingStaysQuery = arrivingStaysQuery.Where(s => s.CheckInDate.Date == businessDate);
        }
        var arrivingStays = await arrivingStaysQuery.OrderBy(s => s.GuestName).ToListAsync();
        var arrivingPhones = arrivingStays
            .Select(s => s.MobileNo)
            .Distinct()
            .ToList();
        var profiles = await db.GuestProfiles
            .AsNoTracking()
            .Where(p => arrivingPhones.Contains(p.MobileNo))
            .ToDictionaryAsync(p => p.MobileNo);
        var vipArrivals = profiles.Values.Count(p => p.VipTier != GuestVipTier.Standard);

        // Revenue Calculations from Settled Payments & Invoices
        var payments = await db.StayPayments
            .Where(p => p.Status != "Voided" && p.Status != "Refunded" && db.CheckIns.Any(s => s.Id == p.CheckInId && s.PropertyId == propertyId))
            .ToListAsync();

        var periodPayments = payments
            .Where(p =>
            {
                var operationalTimestamp = p.SettledAt ?? p.CreatedAt;
                return operationalTimestamp >= periodStart && operationalTimestamp < periodEndExclusive;
            })
            .ToList();

        var revenueToday = periodPayments.Sum(p => p.Amount);

        var cashCollected = periodPayments.Where(p => p.Method != null && p.Method.Equals("Cash", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Amount);
        var cardCollected = periodPayments.Where(p => p.Method != null && (p.Method.Contains("Card", StringComparison.OrdinalIgnoreCase) || p.Method.Contains("Terminal", StringComparison.OrdinalIgnoreCase))).Sum(p => p.Amount);
        var upiCollected = periodPayments.Where(p => p.Method != null && p.Method.Contains("UPI", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Amount);
        var otherTenderCollected = Math.Max(0m, revenueToday - cashCollected - cardCollected - upiCollected);

        var revenueThisMonth = payments
            .Where(p =>
            {
                var operationalTimestamp = p.SettledAt ?? p.CreatedAt;
                return operationalTimestamp.Date >= monthStart && operationalTimestamp.Date <= targetDate;
            })
            .Sum(p => p.Amount);

        // Room vs Food vs Other revenue from settled Folio Items
        var folioItems = await db.FolioItems
            .Where(i => !i.IsVoided && i.PostedAt >= periodStart && i.PostedAt < periodEndExclusive && db.Folios.Any(f => f.Id == i.FolioId && db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId)))
            .ToListAsync();
        var roomRevenue = folioItems
            .Where(i => i.Type == "RoomCharge" || i.Type == "ExtraGuest")
            .Sum(i => i.NetAmount);
        var foodRevenue = folioItems
            .Where(i => i.Type == "Food" || i.Type == "RoomService")
            .Sum(i => i.NetAmount);
        var otherRevenue = folioItems
            .Where(i => i.Type == "Laundry" || i.Type == "MiniBar" || i.Type == "Spa" || i.Type == "Salon" || i.Type == "Valet" || i.Type == "Service" || i.Type == "Adjustment")
            .Sum(i => i.NetAmount);

        // Outstanding Balance across in-house active stays (Current Point-in-Time Snapshot)
        var activeStays = await db.CheckIns
            .Where(s => s.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .ToListAsync();

        decimal totalOutstanding = 0m;
        foreach (var stay in activeStays)
        {
            var paidForStay = payments.Where(p => p.CheckInId == stay.Id).Sum(p => p.Amount);
            var balance = (stay.TotalAmount - stay.AdvancePaid) - paidForStay;
            if (balance > 0) totalOutstanding += balance;
        }

        // Performance Metrics: Canonical ADR & RevPAR
        var daysInPeriod = periodKey switch
        {
            "yesterday" => 1,
            "7d" or "7days" or "7-days" => 7,
            "mtd" => Math.Max(1, (targetDate - monthStart).Days + 1),
            _ => 1
        };

        var roomNightsCharged = folioItems.Where(i => i.Type == "RoomCharge" || i.Type == "ExtraGuest").Sum(i => i.Quantity);
        var effectiveRoomNights = roomNightsCharged > 0 ? roomNightsCharged : (occupiedRooms * daysInPeriod);
        var adr = effectiveRoomNights > 0 ? Math.Round(roomRevenue / effectiveRoomNights, 2) : 0m;

        var totalAvailableRoomNights = totalRooms * daysInPeriod;
        var revPar = totalAvailableRoomNights > 0 ? Math.Round(roomRevenue / totalAvailableRoomNights, 2) : 0m;

        // Alerts
        var activeRequests = await db.GuestServiceRequests
            .Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) &&
                        ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                         (r.RoomId.HasValue && db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId == propertyId)) ||
                         (propertyId == 1 &&
                          (!r.CheckInId.HasValue || !db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId != 1)) &&
                          (!r.RoomId.HasValue || !db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId != 1)))))
            .ToListAsync();
        var recentlyResolvedRequests = await db.GuestServiceRequests
            .CountAsync(r => r.CompletedAt.HasValue && r.CompletedAt.Value.Date == targetDate &&
                             ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                              (r.RoomId.HasValue && db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId == propertyId))));

        var openComplaints = await db.GuestComplaints.CountAsync(c => (c.Status == "Open" || c.Status == "Investigating") &&
                             ((c.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == c.CheckInId.Value && s.PropertyId == propertyId)) ||
                              (c.RoomId.HasValue && db.Room.Any(rm => rm.ID == c.RoomId.Value && rm.PropertyId == propertyId))));

        // --- Phase 4 Server-Side Metric Aggregations ---
        var overdueArInvoices = await db.CityLedgerInvoices
            .Where(i => i.PropertyId == propertyId && i.Status != "Paid" && i.DueDate < now)
            .ToListAsync();
        var corporateArOverdue = overdueArInvoices.Sum(i => i.OutstandingBalance);

        var corporateAccounts = await db.CorporateAccounts.Where(c => c.PropertyId == propertyId).ToListAsync();
        var corporateCreditExposure = corporateAccounts.Sum(c => c.CurrentOutstandingArBalance);

        // Legacy MICE/event records have no property key. Do not surface global totals on a hotel dashboard.
        const int upcomingEvents = 0;
        const decimal eventDepositsHeld = 0m;

        var departedCheckInIds = await db.StayDepartures
            .Where(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId))
            .Select(d => d.CheckInId)
            .ToListAsync();
        var nightAuditExceptions = await db.CheckIns
            .CountAsync(c => c.PropertyId == propertyId && c.CheckOutDate.Date <= targetDate && !departedCheckInIds.Contains(c.Id));

        var totalTreatmentRooms = await db.SpaTreatmentRooms.CountAsync(r => r.PropertyId == propertyId && r.Status == "Active");
        var todaySpaBookings = await db.SpaBookings
            .CountAsync(b => b.PropertyId == propertyId && b.ScheduledStartTime.Date == targetDate && b.Status != "Cancelled");
        var spaUtilization = totalTreatmentRooms > 0
            ? Math.Round(((decimal)todaySpaBookings / (totalTreatmentRooms * 8)) * 100m, 1) // 8 slots per room day
            : 0m;

        const decimal eventSpaceUtilization = 0m;

        var departures = await db.CheckIns.AsNoTracking()
            .Where(s => s.PropertyId == propertyId && s.CheckOutDate.Date == businessDate)
            .OrderBy(s => s.GuestName)
            .ToListAsync();
        var departedIds = await db.StayDepartures.AsNoTracking()
            .Where(d => db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId))
            .Select(d => d.CheckInId)
            .ToListAsync();

        var activeHkTasks = await db.HousekeepingTasks.AsNoTracking()
            .Where(t => db.Room.Any(r => r.ID == t.RoomId && r.PropertyId == propertyId) &&
                        (t.Status == HousekeepingTaskStatus.Pending || t.Status == HousekeepingTaskStatus.InProgress || (t.Status == HousekeepingTaskStatus.Completed && !t.InspectedAt.HasValue)))
            .ToListAsync();

        var foodOrders = await db.FoodOrders.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.CreatedAt >= periodStart && o.CreatedAt < periodEndExclusive)
            .ToListAsync();
        var openDiningOrders = await db.FoodOrders.CountAsync(o => o.PropertyId == propertyId && (o.Status == "New" || o.Status == "Ordered" || o.Status == "Accepted" || o.Status == "Preparing"));
        var completedDiningOrdersToday = foodOrders.Count(o => o.Status == "Delivered" || o.Status == "Completed");
        var pendingKitchenOrders = await db.FoodOrderItems.CountAsync(i => KitchenItemStatus.ActiveItemStatuses.Contains(i.KitchenStatus) && db.FoodOrders.Any(o => o.Id == i.FoodOrderId && o.PropertyId == propertyId));
        var activeDiningOutlets = await db.DiningVenues.CountAsync(v => v.PropertyId == propertyId && v.IsActive);
        var venues = await db.DiningVenues.AsNoTracking().Where(v => v.PropertyId == propertyId).ToDictionaryAsync(v => v.Id, v => v.Name);
        var outletPerformance = foodOrders
            .GroupBy(o => o.VenueId)
            .Select(g => new OwnerOutletPerformanceItem
            {
                OutletName = g.Key.HasValue && venues.TryGetValue(g.Key.Value, out var venueName) ? venueName : "In-Room Dining",
                OpenOrders = g.Count(o => o.Status == "New" || o.Status == "Ordered" || o.Status == "Accepted" || o.Status == "Preparing"),
                CompletedToday = g.Count(o => o.Status == "Delivered" || o.Status == "Completed"),
                RevenueToday = g.Where(o => o.PaymentStatus == "Paid" || o.PaymentStatus == "BilledToRoom").Sum(o => o.TotalAmount)
            })
            .OrderByDescending(o => o.RevenueToday)
            .ThenByDescending(o => o.OpenOrders)
            .Take(4)
            .ToList();

        var attention = new List<OwnerAttentionItem>();
        attention.AddRange(activeRequests
            .Where(r => r.DueAt < now)
            .OrderBy(r => r.DueAt)
            .Take(3)
            .Select(r => new OwnerAttentionItem
            {
                Severity = "Critical",
                Department = r.Department,
                Title = $"Overdue guest request · {r.GuestName}",
                Detail = $"{r.Category} for {r.RoomName} was due {r.DueAt:HH:mm}.",
                Route = "/Dashboard/Index?mode=quickops&dept=operations&filter=requests"
            }));
        attention.AddRange(roomOps
            .Where(r => CleaningStatus.OutOfInventory.Contains(r.CleaningStatus))
            .OrderByDescending(r => r.UpdatedAt)
            .Take(3)
            .Select(r => new OwnerAttentionItem
            {
                Severity = "Warning",
                Department = "Housekeeping",
                Title = $"Room {r.RoomId} blocked for {r.CleaningStatus}",
                Detail = string.IsNullOrWhiteSpace(r.Notes) ? "Out of inventory room requires management visibility." : r.Notes,
                Route = "/Housekeeping/Index"
            }));
        attention.AddRange(activeHkTasks
            .Where(t => t.Priority == HousekeepingPriority.High)
            .OrderBy(t => t.CreatedAt)
            .Take(3)
            .Select(t => new OwnerAttentionItem
            {
                Severity = "Warning",
                Department = "Housekeeping",
                Title = $"Priority housekeeping · {t.RoomName}",
                Detail = $"{t.TaskType} is {t.Status}.",
                Route = "/Housekeeping/Index"
            }));
        if (totalOutstanding > 0)
        {
            attention.Add(new OwnerAttentionItem
            {
                Severity = "Info",
                Department = "Finance",
                Title = "Outstanding guest ledger balance",
                Detail = $"Open in-house receivables total ₹{totalOutstanding:N0}.",
                Route = "/RoomService/CheckIn"
            });
        }

        return new OwnerDashboardViewModel
        {
            PropertyId = propertyId,
            PropertyName = !string.IsNullOrWhiteSpace(company?.HotelName)
                ? company.HotelName
                : propertyName ?? $"Property #{propertyId}",
            BusinessDate = businessDate,
            LastUpdatedAt = now,
            ActivePeriod = periodKey,
            Currency = "INR",
            TotalRooms = totalRooms,
            RoomsOccupied = occupiedRooms,
            RoomsAvailable = availableRooms,
            RoomsDirty = dirtyRooms,
            RoomsCleanReady = cleanRooms,
            RoomsCleaning = cleaningRooms,
            RoomsAwaitingInspection = awaitingInspectionRooms,
            RoomsMaintenance = maintenanceRooms,
            OccupancyPercent = occupancyPercent,
            ArrivalsToday = arrivalsToday,
            DeparturesToday = departuresToday,
            StayOvers = stayOvers,
            CancellationsToday = cancellationsToday,
            NoShowsToday = noShowsToday,
            VIPArrivals = vipArrivals,
            RevenueToday = revenueToday,
            RevenueThisMonth = revenueThisMonth,
            RoomRevenue = roomRevenue,
            FoodRevenue = foodRevenue,
            OtherRevenue = otherRevenue,
            OutstandingBalance = totalOutstanding,
            PaymentsCollected = revenueToday,
            CashCollected = cashCollected,
            CardCollected = cardCollected,
            UpiCollected = upiCollected,
            OtherTenderCollected = otherTenderCollected,
            ADR = adr,
            RevPAR = revPar,
            OpenGuestRequests = activeRequests.Count,
            OverdueGuestRequests = activeRequests.Count(r => r.DueAt < now),
            HighPriorityGuestRequests = activeRequests.Count(r => r.Priority == "High" || r.EscalationLevel > 0),
            RecentlyResolvedGuestRequests = recentlyResolvedRequests,
            OpenComplaints = openComplaints,
            OpenMaintenance = maintenanceRooms,
            ActiveHousekeepingTasks = activeHkTasks.Count,
            OpenDiningOrders = openDiningOrders,
            CompletedDiningOrdersToday = completedDiningOrdersToday,
            PendingKitchenOrders = pendingKitchenOrders,
            ActiveDiningOutlets = activeDiningOutlets,
            CorporateAROverdue = corporateArOverdue,
            CorporateCreditExposure = corporateCreditExposure,
            UpcomingEvents = upcomingEvents,
            EventDepositsHeld = eventDepositsHeld,
            NightAuditExceptions = nightAuditExceptions,
            SpaUtilization = spaUtilization,
            EventSpaceUtilization = eventSpaceUtilization,
            AttentionItems = attention.Take(7).ToList(),
            Arrivals = arrivingStays.Take(6).Select(b =>
            {
                profiles.TryGetValue(b.MobileNo, out var profile);
                return new OwnerMovementItem
                {
                    GuestName = b.GuestName,
                    RoomName = $"Room {b.RoomId}",
                    Status = "Checked In",
                    IsVip = profile != null && profile.VipTier != GuestVipTier.Standard,
                    VipTier = profile?.VipTier ?? string.Empty,
                    MovementDate = b.CheckInDate
                };
            }).ToList(),
            Departures = departures.Take(6).Select(d => new OwnerMovementItem
            {
                GuestName = d.GuestName,
                RoomName = $"Room {d.RoomId}",
                Status = departedIds.Contains(d.Id) ? "Departed" : "Pending",
                MovementDate = d.CheckOutDate
            }).ToList(),
            OutletPerformance = outletPerformance,
            MetricSources =
            [
                new() { Metric = "Occupancy / room inventory", Source = "Room, RoomOperations, active CheckIns, StayDepartures" },
                new() { Metric = "Arrivals / VIP arrivals", Source = "GuestBookings joined to GuestProfiles by MobileNo" },
                new() { Metric = "Departures", Source = "CheckIns and StayDepartures" },
                new() { Metric = "Revenue / payments", Source = "StayPayments and non-void FolioItems scoped to selected period" },
                new() { Metric = "Housekeeping readiness", Source = "RoomOperations and HousekeepingTasks" },
                new() { Metric = "Dining operations", Source = "FoodOrders, FoodOrderItems and DiningVenues" },
                new() { Metric = "Guest requests", Source = "GuestServiceRequests active/resolved SLA fields" }
            ]
        };
    }
}
