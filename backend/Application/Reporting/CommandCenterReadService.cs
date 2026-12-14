using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting
{
    public interface ICommandCenterReadService
    {
        Task<CommandCenterViewModel> GetCommandCenterModelAsync(
            int propertyId,
            string mode,
            string dept,
            ClaimsPrincipal user);

        Task<List<OmniSearchItem>> OmniSearchAsync(
            string query,
            int propertyId,
            ClaimsPrincipal user);
    }

    public class CommandCenterReadService : ICommandCenterReadService
    {
        private readonly ApplicationDbContext _db;
        private readonly ManagerCommandCenterService _managerService;
        private readonly PropertyConfigurationService _configService;
        private readonly INightAuditService _nightAuditService;

        public CommandCenterReadService(
            ApplicationDbContext db,
            ManagerCommandCenterService managerService,
            PropertyConfigurationService configService,
            INightAuditService nightAuditService)
        {
            _db = db;
            _managerService = managerService;
            _configService = configService;
            _nightAuditService = nightAuditService;
        }

        public async Task<CommandCenterViewModel> GetCommandCenterModelAsync(
            int propertyId,
            string mode,
            string dept,
            ClaimsPrincipal user)
        {
            var isAdmin = user.IsInRole("Admin");
            var isManager = user.IsInRole("Manager");
            var canViewFinancials = isAdmin || isManager;
            var canManageRooms = isAdmin || isManager;

            // 1. Authoritative Business Date
            var bizDateEntity = await _nightAuditService.GetCurrentBusinessDateAsync();
            var currentBizDate = bizDateEntity.CurrentBusinessDate.Date;
            var now = DateTime.UtcNow;

            // 2. Feature Toggles & Settings
            var featureSettings = await _configService.GetSettingsAsync(propertyId);

            // 3. Operational Telemetry via ManagerCommandCenterService
            var ops = await _managerService.GetCommandCenterAsync(propertyId, currentBizDate);

            // 4. Authoritative Rooms Projection
            var activeRooms = await _db.Room
                .AsNoTracking()
                .Where(r => r.Status == 1 && r.PropertyId == propertyId)
                .OrderBy(r => r.Floor)
                .ThenBy(r => r.Name)
                .ToListAsync();

            var roomOps = await _db.RoomOperations
                .AsNoTracking()
                .Where(o => _db.Room.Any(r => r.ID == o.RoomId && r.PropertyId == propertyId))
                .ToDictionaryAsync(o => o.RoomId);

            // Active in-house stays
            var activeStayRows = await _db.CheckIns
                .AsNoTracking()
                .Where(s => s.PropertyId == propertyId && !_db.StayDepartures.Any(d => d.CheckInId == s.Id))
                .OrderByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

            var activeStays = activeStayRows
                .GroupBy(s => s.RoomId)
                .ToDictionary(g => g.Key, g => g.First());

            // Profiles for VIP detection
            var guestMobiles = activeStays.Values.Select(s => s.MobileNo).Distinct().ToList();
            var profileRows = await _db.GuestProfiles
                .AsNoTracking()
                .Where(p => guestMobiles.Contains(p.MobileNo))
                .OrderByDescending(p => p.UpdatedAt)
                .ToListAsync();

            var profiles = profileRows
                .GroupBy(p => p.MobileNo)
                .ToDictionary(g => g.Key, g => g.First());

            // Active requests per room
            var activeRequests = await _db.GuestServiceRequests
                .AsNoTracking()
                .Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) &&
                            ((r.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                             (r.RoomId.HasValue && _db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId == propertyId)) ||
                             (propertyId == 1 &&
                              (!r.CheckInId.HasValue || !_db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId != 1)) &&
                              (!r.RoomId.HasValue || !_db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId != 1)))))
                .ToListAsync();

            // Active food orders
            var activeFoodOrders = await _db.FoodOrders
                .AsNoTracking()
                .Where(o => o.PropertyId == propertyId && (o.Status == "New" || o.Status == "Preparing"))
                .ToListAsync();

            // Active housekeeping tasks
            var hkTasks = await _db.HousekeepingTasks
                .AsNoTracking()
                .Where(t => (t.Status == "Pending" || t.Status == "InProgress") && _db.Room.Any(rm => rm.ID == t.RoomId && rm.PropertyId == propertyId))
                .ToListAsync();

            // Active folios (role-governed)
            var activeFolios = canViewFinancials
                ? await _db.Folios
                    .Include(f => f.Items)
                    .Include(f => f.Payments)
                    .AsNoTracking()
                    .Where(f => f.Status == "Open" && _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId))
                    .ToDictionaryAsync(f => f.CheckInId)
                : new Dictionary<int, Domain.Finance.Folio>();

            var floorGroups = new List<CommandCenterFloorSection>();

            foreach (var room in activeRooms)
            {
                var floorNum = (room.Floor ?? 1) > 0 ? (room.Floor ?? 1) : 1;
                var floorSec = floorGroups.FirstOrDefault(f => f.FloorNumber == floorNum);
                if (floorSec == null)
                {
                    floorSec = new CommandCenterFloorSection
                    {
                        FloorNumber = floorNum,
                        WingName = floorNum <= 2 ? "East Garden Wing" : "West Royal Wing",
                        Rooms = new List<CommandCenterRoomStateCard>()
                    };
                    floorGroups.Add(floorSec);
                }

                roomOps.TryGetValue(room.ID, out var roomOp);
                activeStays.TryGetValue(room.ID, out var stay);

                var cleaningStatus = roomOp?.CleaningStatus ?? CleaningStatus.Clean;
                var isMaintenance = CleaningStatus.OutOfInventory.Contains(cleaningStatus, StringComparer.OrdinalIgnoreCase);

                GuestProfile? guestProfile = null;
                if (stay != null && profiles.TryGetValue(stay.MobileNo, out var prof))
                {
                    guestProfile = prof;
                }

                var isVip = guestProfile != null && guestProfile.VipTier != GuestVipTier.Standard;
                var vipTier = guestProfile?.VipTier ?? (isVip ? "VIP Gold" : "Standard");

                // Determine Authoritative Operational State
                string opState;
                if (isMaintenance)
                {
                    opState = "Maintenance";
                }
                else if (stay != null)
                {
                    opState = isVip ? "VIP" : "Occupied";
                }
                else if (cleaningStatus == CleaningStatus.Cleaning)
                {
                    opState = "Cleaning";
                }
                else if (cleaningStatus == CleaningStatus.Dirty)
                {
                    opState = "Dirty";
                }
                else
                {
                    opState = "Available";
                }

                var roomReqCount = activeRequests.Count(r => r.RoomId == room.ID);
                var roomDiningCount = activeFoodOrders.Count(o => o.RoomId == room.ID);
                var roomHkTask = hkTasks.FirstOrDefault(t => t.RoomId == room.ID);

                decimal? folioBalance = null;
                if (canViewFinancials && stay != null && activeFolios.TryGetValue(stay.Id, out var folio))
                {
                    folioBalance = folio.OutstandingBalance;
                }

                var card = new CommandCenterRoomStateCard
                {
                    RoomId = room.ID,
                    RoomNumber = room.Name,
                    RoomType = room.RoomType,
                    Floor = floorNum,
                    NightlyRate = (decimal)(room.Price ?? 0),
                    OperationalState = opState,
                    CleaningStatus = cleaningStatus,
                    IsMaintenanceLocked = isMaintenance,
                    HasResidentGuest = stay != null,
                    GuestName = stay != null ? (canManageRooms ? stay.GuestName : "Resident Guest") : null,
                    IsVip = isVip,
                    VipTier = vipTier,
                    CheckInDate = stay?.CheckInDate,
                    CheckOutDate = stay?.CheckOutDate,
                    ActiveRequestCount = roomReqCount,
                    PendingDiningCount = roomDiningCount,
                    AssignedHousekeeper = roomHkTask?.AssignedTo,
                    FolioBalance = folioBalance
                };

                floorSec.Rooms.Add(card);
            }

            // 5. Compose Operational Feeds
            // A. Arrivals Timeline
            var expectedArrivals = await _db.GuestBookings
                .AsNoTracking()
                .Where(b => b.PropertyId == propertyId && b.CheckInDate.Date == currentBizDate && (b.Status == "Confirmed" || b.Status == "Pending"))
                .ToListAsync();

            var arrivalsTimeline = expectedArrivals.Select(arr =>
            {
                var isArrVip = profiles.TryGetValue(arr.MobileNo, out var p) && p.VipTier != GuestVipTier.Standard;
                return new CommandCenterArrivalItem
                {
                    BookingId = arr.Id,
                    GuestName = arr.GuestName,
                    RoomType = arr.RoomName,
                    MobileNo = arr.MobileNo,
                    ExpectedTime = "14:00",
                    Status = arr.Status,
                    IsVip = isArrVip,
                    VipTier = isArrVip ? profiles[arr.MobileNo].VipTier : "Standard",
                    Adults = arr.Adults,
                    CheckInDate = arr.CheckInDate
                };
            }).ToList();

            // B. Departures Timeline
            var departingStays = await _db.CheckIns
                .AsNoTracking()
                .Where(s => s.PropertyId == propertyId && s.CheckOutDate.Date == currentBizDate)
                .ToListAsync();

            var departedIds = await _db.StayDepartures
                .AsNoTracking()
                .Where(d => _db.CheckIns.Any(s => s.Id == d.CheckInId && s.PropertyId == propertyId))
                .Select(d => d.CheckInId)
                .ToListAsync();

            var departuresTimeline = departingStays.Select(s =>
            {
                var isDeparted = departedIds.Contains(s.Id);
                decimal balanceDue = 0m;
                if (activeFolios.TryGetValue(s.Id, out var f))
                {
                    balanceDue = f.OutstandingBalance;
                }
                var rName = activeRooms.FirstOrDefault(r => r.ID == s.RoomId)?.Name ?? $"Room {s.RoomId}";
                return new CommandCenterDepartureItem
                {
                    CheckInId = s.Id,
                    GuestName = s.GuestName,
                    RoomName = rName,
                    CheckOutDate = s.CheckOutDate,
                    BalanceDue = balanceDue,
                    IsSettled = balanceDue <= 0,
                    DepartureStatus = isDeparted ? "Departed" : "Pending"
                };
            }).ToList();

            // C. Housekeeping Exceptions (Dirty / Turnover / Cleaning / Inspected)
            var hkExceptions = new List<CommandCenterHousekeepingItem>();
            foreach (var room in activeRooms)
            {
                roomOps.TryGetValue(room.ID, out var ro);
                var cStatus = ro?.CleaningStatus ?? CleaningStatus.Clean;
                if (cStatus == CleaningStatus.Dirty || cStatus == CleaningStatus.Cleaning || cStatus == CleaningStatus.Inspected)
                {
                    var task = hkTasks.FirstOrDefault(t => t.RoomId == room.ID);
                    hkExceptions.Add(new CommandCenterHousekeepingItem
                    {
                        RoomId = room.ID,
                        RoomNumber = room.Name,
                        RoomType = room.RoomType,
                        Floor = room.Floor ?? 1,
                        CleaningStatus = cStatus,
                        AssignedTo = task?.AssignedTo ?? ro?.AssignedTo,
                        IsTurnover = cStatus == CleaningStatus.Dirty,
                        TaskId = task?.Id
                    });
                }
            }

            // D. Active Dining Alerts
            var diningAlerts = activeFoodOrders.Select(fo =>
            {
                var elapsed = (int)(now - fo.CreatedAt).TotalMinutes;
                return new CommandCenterDiningAlert
                {
                    OrderId = fo.Id,
                    RoomNumber = !string.IsNullOrEmpty(fo.RoomName) ? fo.RoomName : (fo.RoomId.HasValue ? $"Room {fo.RoomId}" : "In-Room Dining"),
                    GuestName = !string.IsNullOrEmpty(fo.GuestName) ? fo.GuestName : "Resident Guest",
                    TotalAmount = fo.TotalAmount,
                    Status = fo.Status,
                    OrderedAt = fo.CreatedAt,
                    ElapsedMinutes = Math.Max(0, elapsed),
                    ItemsCount = 1
                };
            }).ToList();

            // E. VIP & Special Occasions Roster
            var vipRoster = new List<CommandCenterVipItem>();
            foreach (var arr in expectedArrivals)
            {
                if (profiles.TryGetValue(arr.MobileNo, out var prof) && prof.VipTier != GuestVipTier.Standard)
                {
                    vipRoster.Add(new CommandCenterVipItem
                    {
                        GuestName = arr.GuestName,
                        RoomNumber = arr.RoomName,
                        VipTier = prof.VipTier,
                        Status = "Arriving",
                        MobileNo = arr.MobileNo
                    });
                }
            }
            foreach (var stay in activeStays.Values)
            {
                if (profiles.TryGetValue(stay.MobileNo, out var prof) && prof.VipTier != GuestVipTier.Standard)
                {
                    var rName = activeRooms.FirstOrDefault(r => r.ID == stay.RoomId)?.Name ?? $"Room {stay.RoomId}";
                    vipRoster.Add(new CommandCenterVipItem
                    {
                        GuestName = stay.GuestName,
                        RoomNumber = rName,
                        VipTier = prof.VipTier,
                        Status = "In-House",
                        MobileNo = stay.MobileNo
                    });
                }
            }

            // F. Maintenance / Out-of-Order Rooms List
            var maintenanceList = new List<CommandCenterMaintenanceItem>();
            foreach (var room in activeRooms)
            {
                roomOps.TryGetValue(room.ID, out var ro);
                if (ro != null && CleaningStatus.OutOfInventory.Contains(ro.CleaningStatus))
                {
                    maintenanceList.Add(new CommandCenterMaintenanceItem
                    {
                        RoomId = room.ID,
                        RoomNumber = room.Name,
                        RoomType = room.RoomType,
                        Floor = room.Floor ?? 1,
                        Status = ro.CleaningStatus,
                        Notes = ro.Notes,
                        UpdatedAt = ro.UpdatedAt
                    });
                }
            }

            // G. Authoritative Financial Revenue Telemetry
            decimal revToday = 0m;
            decimal mtdRev = 0m;
            decimal adr = 0m;
            decimal revPar = 0m;
            decimal totalOutstanding = ops.OutstandingPayments;

            if (canViewFinancials)
            {
                var monthStart = new DateTime(currentBizDate.Year, currentBizDate.Month, 1);
                var payments = await _db.StayPayments
                    .AsNoTracking()
                    .Where(p => p.Status != "Voided" && p.Status != "Refunded" && _db.CheckIns.Any(s => s.Id == p.CheckInId && s.PropertyId == propertyId))
                    .ToListAsync();

                revToday = payments
                    .Where(p => p.CreatedAt.Date == currentBizDate)
                    .Sum(p => p.Amount);

                mtdRev = payments
                    .Where(p => p.CreatedAt.Date >= monthStart && p.CreatedAt.Date <= currentBizDate)
                    .Sum(p => p.Amount);

                var occupiedCount = ops.TotalRooms - ops.AvailableRooms - ops.MaintenanceRooms;
                var folioItems = await _db.FolioItems
                    .AsNoTracking()
                    .Where(i => !i.IsVoided && (i.Type == "RoomCharge" || i.Type == "ExtraGuest") && _db.Folios.Any(f => f.Id == i.FolioId && _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId)))
                    .ToListAsync();

                var roomRevenue = folioItems
                    .Where(i => i.PostedAt.Date == currentBizDate)
                    .Sum(i => i.NetAmount);

                adr = occupiedCount > 0 ? Math.Round(roomRevenue / Math.Max(1, occupiedCount), 2) : 0m;
                revPar = ops.TotalRooms > 0 ? Math.Round(roomRevenue / ops.TotalRooms, 2) : 0m;
            }

            var revSnapshot = new CommandCenterRevenueSnapshot
            {
                RevenueToday = revToday,
                MonthToDateRevenue = mtdRev,
                Adr = adr,
                RevPar = revPar,
                TotalOutstandingLedger = totalOutstanding,
                CanViewFinancials = canViewFinancials,
                HasReliableData = true
            };

            // 6. Compose Urgent Actions Queue
            var urgentActions = new List<CommandCenterUrgentAction>();

            // Overdue & Active SLA Breaches
            foreach (var req in activeRequests.Where(r => r.Priority == "Urgent" || r.DueAt < now.AddMinutes(15)))
            {
                var isOverdue = req.DueAt < now;
                var mins = (int)(req.DueAt - now).TotalMinutes;
                urgentActions.Add(new CommandCenterUrgentAction
                {
                    Type = "SLA",
                    Department = "Operations",
                    Severity = isOverdue ? "Critical" : "Warning",
                    Title = isOverdue ? $"SLA Overdue: {req.Category}" : $"SLA Alert: {req.Category}",
                    Description = $"{req.Description} (Target: Room {req.RoomId})",
                    Timestamp = req.CreatedAt,
                    DueAt = req.DueAt,
                    MinutesRemaining = isOverdue ? 0 : Math.Max(0, mins),
                    IsOverdue = isOverdue,
                    EntityId = req.Id,
                    EntityType = "GuestServiceRequest",
                    TargetRoute = ResolveGuestServiceRoute(req.Category, req.Id),
                    TargetActionLabel = ResolveGuestServiceActionLabel(req.Category),
                    CanAct = true
                });
            }

            // Expected Arrivals & Unassigned / Not Ready checks
            var roomDict = activeRooms.ToDictionary(r => r.ID);
            foreach (var arr in expectedArrivals)
            {
                var isArrivalVip = profiles.TryGetValue(arr.MobileNo, out var prof) && prof.VipTier != GuestVipTier.Standard;
                var assignedId = arr.AssignedRoomId ?? arr.RoomId;
                var hasAssignedRoom = assignedId.HasValue && roomDict.ContainsKey(assignedId.Value);

                if (!hasAssignedRoom)
                {
                    urgentActions.Add(new CommandCenterUrgentAction
                    {
                        Type = "UNASSIGNED_ARRIVAL",
                        Department = "FrontDesk",
                        Severity = "Warning",
                        Title = $"Unassigned Arrival: {arr.GuestName}",
                        Description = $"Arriving today with no room assigned. Category: {arr.RoomName}",
                        Timestamp = arr.CreatedAt,
                        EntityId = arr.Id,
                        EntityType = "GuestBooking",
                        TargetRoute = $"/RoomService/CheckIn?bookingId={arr.Id}",
                        TargetActionLabel = "Assign Room & Check In",
                        CanAct = true
                    });
                }
                else
                {
                    var r = roomDict[assignedId!.Value];
                    roomOps.TryGetValue(r.ID, out var rop);
                    var cleanStatus = rop?.CleaningStatus ?? CleaningStatus.Uninspected;
                    if (cleanStatus == CleaningStatus.Dirty || cleanStatus == CleaningStatus.Cleaning)
                    {
                        urgentActions.Add(new CommandCenterUrgentAction
                        {
                            Type = "ROOM_NOT_READY",
                            Department = "Housekeeping",
                            Severity = "Warning",
                            Title = $"Arrival Room #{r.Name} Not Ready",
                            Description = $"Room for {arr.GuestName} is currently {cleanStatus}.",
                            Timestamp = rop?.UpdatedAt ?? arr.CreatedAt,
                            EntityId = arr.Id,
                            EntityType = "GuestBooking",
                            TargetRoute = "/Housekeeping/Index",
                            TargetActionLabel = "Housekeeping Board",
                            CanAct = true
                        });
                    }
                    else
                    {
                        urgentActions.Add(new CommandCenterUrgentAction
                        {
                            Type = isArrivalVip ? "VIP" : "ARRIVALS",
                            Department = "FrontDesk",
                            Severity = isArrivalVip ? "Critical" : "Info",
                            Title = isArrivalVip ? $"VIP Arrival Ready: {arr.GuestName}" : $"Arrival Ready: {arr.GuestName}",
                            Description = $"Room #{r.Name} ({cleanStatus}) | Ph: {arr.MobileNo}",
                            Timestamp = arr.CreatedAt,
                            EntityId = arr.Id,
                            EntityType = "GuestBooking",
                            TargetRoute = $"/RoomService/CheckIn?bookingId={arr.Id}",
                            TargetActionLabel = "Process Check In",
                            CanAct = true
                        });
                    }
                }
            }

            // Departing Stays with Outstanding Folio Balance
            foreach (var stay in activeStays.Values.Where(s => s.CheckOutDate.Date <= currentBizDate))
            {
                var bal = stay.TotalAmount - stay.AdvancePaid;
                if (bal > 0)
                {
                    urgentActions.Add(new CommandCenterUrgentAction
                    {
                        Type = "DEPARTURE_FOLIO",
                        Department = "FrontDesk",
                        Severity = "Warning",
                        Title = $"Departure Unsettled: Room #{stay.RoomId}",
                        Description = $"{stay.GuestName} departing today with open balance of ₹{bal:N2}",
                        Timestamp = stay.CheckInDate,
                        EntityId = stay.Id,
                        EntityType = "CheckIn",
                        TargetRoute = "/RoomService/Departures",
                        TargetActionLabel = "Review Departure",
                        CanAct = true
                    });
                }
            }

            // Scheduled Transports Requiring Dispatch
            var todayTransports = await _db.TransportBookings
                .AsNoTracking()
                .Where(t => t.ScheduledDateTime.Date == currentBizDate && t.Status == "Scheduled" &&
                            (t.PropertyId == propertyId || (!t.PropertyId.HasValue &&
                            ((t.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == t.CheckInId.Value && s.PropertyId == propertyId)) ||
                             (t.RoomId.HasValue && _db.Room.Any(rm => rm.ID == t.RoomId.Value && rm.PropertyId == propertyId))))))
                .ToListAsync();

            foreach (var tr in todayTransports)
            {
                urgentActions.Add(new CommandCenterUrgentAction
                {
                    Type = "TRANSPORT",
                    Department = "Concierge",
                    Severity = "Info",
                    Title = $"Transfer Dispatch: {tr.GuestName}",
                    Description = $"Pickup at {tr.ScheduledDateTime:HH:mm} ({tr.PickupLocation}) awaiting driver assignment",
                    Timestamp = tr.CreatedAt,
                    EntityId = tr.Id,
                    EntityType = "TransportBooking",
                    TargetRoute = "/Transport/Index",
                    TargetActionLabel = "Dispatch Driver",
                    CanAct = true
                });
            }

            // Active Kitchen & In-Room Dining Orders
            foreach (var food in activeFoodOrders)
            {
                urgentActions.Add(new CommandCenterUrgentAction
                {
                    Type = "DINING",
                    Department = "Dining",
                    Severity = "Warning",
                    Title = $"Dining Order #{food.Id} — {food.Status}",
                    Description = $"Amount: ₹{food.TotalAmount:N2} | Ordered at {food.CreatedAt:HH:mm}",
                    Timestamp = food.CreatedAt,
                    EntityId = food.Id,
                    EntityType = "FoodOrder",
                    TargetRoute = "/FoodOrders/Index",
                    TargetActionLabel = "Kitchen Dispatch",
                    CanAct = true
                });
            }

            // Maintenance Blocks
            foreach (var op in roomOps.Values.Where(o => CleaningStatus.OutOfInventory.Contains(o.CleaningStatus)))
            {
                urgentActions.Add(new CommandCenterUrgentAction
                {
                    Type = "MAINTENANCE",
                    Department = "Operations",
                    Severity = "Critical",
                    Title = $"Room {op.RoomId} Maintenance Lock",
                    Description = $"Status: {op.CleaningStatus} — Requires Engineering Clearance",
                    Timestamp = op.UpdatedAt,
                    EntityId = op.RoomId,
                    EntityType = "RoomOperation",
                    TargetRoute = "/ManageRoom/Index",
                    TargetActionLabel = "Inspect Room",
                    CanAct = canManageRooms
                });
            }

            // Order Urgent Actions: Critical first, then Warning, then Info, then by Timestamp
            var sortedActions = urgentActions
                .OrderBy(a => a.Severity == "Critical" ? 0 : (a.Severity == "Warning" ? 1 : 2))
                .ThenByDescending(a => a.IsOverdue)
                .ThenBy(a => a.Timestamp)
                .ToList();
            if (!Dotnetdashboard.Domain.Security.HotelRoleAccess.CanManageHotel(user))
                sortedActions = sortedActions.Where(a => Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(user, a.Department, a.Type)).ToList();

            // Filter by department if specified
            if (!string.IsNullOrEmpty(dept) && !dept.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                sortedActions = sortedActions.Where(a => 
                    a.Department.Equals(dept, StringComparison.OrdinalIgnoreCase) ||
                    a.Type.Equals(dept, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return new CommandCenterViewModel
            {
                PropertyId = propertyId,
                PropertyName = featureSettings.PropertyName,
                BusinessDate = currentBizDate,
                IsBusinessDateOpen = bizDateEntity.IsOpen,
                ActiveMode = string.IsNullOrEmpty(mode) ? "immersive" : mode.ToLowerInvariant(),
                ActiveDepartment = string.IsNullOrEmpty(dept) ? "all" : dept.ToLowerInvariant(),
                UserRole = isAdmin ? "Admin" : (isManager ? "Manager" : "Staff"),
                CanViewFinancials = canViewFinancials,
                CanManageRooms = canManageRooms,
                CanPerformCheckIn = true,
                Telemetry = new CommandCenterTelemetryModel
                {
                    TotalRooms = ops.TotalRooms,
                    AvailableRooms = ops.AvailableRooms,
                    OccupiedRooms = ops.TotalRooms - ops.AvailableRooms - ops.MaintenanceRooms,
                    CleaningRooms = ops.CleaningRooms,
                    DirtyRooms = ops.DirtyRooms,
                    InspectedRooms = ops.InspectedRooms,
                    MaintenanceRooms = ops.MaintenanceRooms,
                    OccupancyPercent = ops.TotalRooms > 0 
                        ? Math.Round((decimal)(ops.TotalRooms - ops.AvailableRooms - ops.MaintenanceRooms) / ops.TotalRooms * 100, 1) 
                        : 0,
                    ArrivalsExpected = ops.ArrivalsExpected,
                    DeparturesExpected = ops.DeparturesExpected,
                    InHouseGuests = ops.InHouseGuests,
                    VipArrivals = ops.VIPArrivals,
                    OpenGuestRequests = ops.OpenGuestRequests,
                    OverdueSlas = ops.OverdueSLAs,
                    OpenFoodOrders = ops.OpenFoodOrders,
                    OpenMaintenance = ops.OpenMaintenance,
                    HighBalanceFolios = ops.CorporateCreditExceptions,
                    NightAuditExceptions = ops.NightAuditExceptions,
                    RevenueToday = revToday,
                    MonthToDateRevenue = mtdRev,
                    Adr = adr,
                    RevPar = revPar,
                    TotalOutstandingLedger = totalOutstanding,
                    HasReliableFinancialData = true
                },
                Floors = floorGroups,
                UrgentActions = sortedActions,
                TodayArrivals = arrivalsTimeline,
                TodayDepartures = departuresTimeline,
                HousekeepingExceptions = hkExceptions,
                ActiveDiningAlerts = diningAlerts,
                VipRoster = vipRoster,
                MaintenanceRoomsList = maintenanceList,
                RevenueSnapshot = revSnapshot,
                FeatureSettings = featureSettings
            };
        }

        public async Task<List<OmniSearchItem>> OmniSearchAsync(
            string query,
            int propertyId,
            ClaimsPrincipal user)
        {
            if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            {
                return new List<OmniSearchItem>();
            }

            var q = query.Trim().ToLowerInvariant();
            var isAdmin = user.IsInRole("Admin");
            var isManager = user.IsInRole("Manager");
            var canViewFinancials = isAdmin || isManager;
            var results = new List<OmniSearchItem>();

            // 1. Search Rooms
            var matchingRooms = await _db.Room
                .AsNoTracking()
                .Where(r => r.Status == 1 && r.PropertyId == propertyId && (r.Name.ToLower().Contains(q) || (r.RoomType != null && r.RoomType.ToLower().Contains(q))))
                .Take(4)
                .ToListAsync();

            foreach (var room in matchingRooms)
            {
                results.Add(new OmniSearchItem
                {
                    Category = "Room",
                    Id = room.ID,
                    Title = $"Room #{room.Name}",
                    Subtitle = $"Floor {room.Floor ?? 1} • {room.RoomType} • ₹{room.Price:N0}/night",
                    BadgeText = "Room",
                    BadgeClass = "room",
                    Route = $"/ManageRoom/Index?search={Uri.EscapeDataString(room.Name)}"
                });
            }

            // 2. Search Reservations (GuestBookings)
            var matchingBookings = await _db.GuestBookings
                .AsNoTracking()
                .Where(b => b.PropertyId == propertyId && (b.GuestName.ToLower().Contains(q) || b.MobileNo.Contains(q) || b.Id.ToString().Contains(q)))
                .Take(4)
                .ToListAsync();

            foreach (var b in matchingBookings)
            {
                results.Add(new OmniSearchItem
                {
                    Category = "Reservation",
                    Id = b.Id,
                    Title = $"Res #{b.Id} — {b.GuestName}",
                    Subtitle = $"Stay: {b.CheckInDate:dd-MMM} to {b.CheckOutDate:dd-MMM} • {b.RoomName}",
                    BadgeText = b.Status,
                    BadgeClass = b.Status == "Confirmed" ? "confirmed" : "pending",
                    Route = $"/GuestBookings/Index?search={Uri.EscapeDataString(b.GuestName)}"
                });
            }

            // 3. Search In-House Guests / Stays
            var matchingStays = await _db.CheckIns
                .AsNoTracking()
                .Where(s => s.PropertyId == propertyId && (s.GuestName.ToLower().Contains(q) || s.MobileNo.Contains(q)))
                .Take(4)
                .ToListAsync();

            foreach (var stay in matchingStays)
            {
                results.Add(new OmniSearchItem
                {
                    Category = "Guest",
                    Id = stay.Id,
                    Title = stay.GuestName,
                    Subtitle = $"Room #{stay.RoomId} • Ph: {stay.MobileNo} • In: {stay.CheckInDate:dd-MMM}",
                    BadgeText = "In-House",
                    BadgeClass = "guest",
                    Route = $"/RoomService/CheckIn?search={Uri.EscapeDataString(stay.GuestName)}"
                });
            }

            // 4. Search Service Requests
            var matchingReqs = await _db.GuestServiceRequests
                .AsNoTracking()
                .Where(r => ((r.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                             (r.RoomId.HasValue && _db.Room.Any(rm => rm.ID == r.RoomId.Value && rm.PropertyId == propertyId))) &&
                            (r.Category.ToLower().Contains(q) || r.Description.ToLower().Contains(q)))
                .Take(4)
                .ToListAsync();

            foreach (var req in matchingReqs)
            {
                results.Add(new OmniSearchItem
                {
                    Category = "Request",
                    Id = req.Id,
                    Title = req.Category,
                    Subtitle = $"Room #{req.RoomId} • Status: {req.Status} • {req.Description}",
                    BadgeText = req.Priority,
                    BadgeClass = req.Priority == "Urgent" ? "danger" : "warning",
                    Route = "/GuestServices/Index"
                });
            }

            // 4. Search Folios (Role Authorized Only)
            if (canViewFinancials)
            {
                var matchingFolios = await _db.Folios
                    .Include(f => f.Items)
                    .Include(f => f.Payments)
                    .AsNoTracking()
                    .Where(f => _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId) && (f.Id.ToString().Contains(q) || f.GuestName.ToLower().Contains(q)))
                    .Take(4)
                    .ToListAsync();

                foreach (var fol in matchingFolios)
                {
                    results.Add(new OmniSearchItem
                    {
                        Category = "Folio",
                        Id = fol.Id,
                        Title = $"Folio #{fol.Id} — {fol.GuestName}",
                        Subtitle = $"Status: {fol.Status} • Balance: ₹{fol.OutstandingBalance:N2}",
                        BadgeText = $"₹{fol.OutstandingBalance:N0}",
                        BadgeClass = "folio",
                        Route = "/Finance/Index?tab=ledger"
                    });
                }
            }

            return results.Take(12).ToList();
        }

        private static string ResolveGuestServiceRoute(string? category, int requestId)
        {
            var key = NormalizeGuestServiceCategory(category);

            return key switch
            {
                "housekeeping" or "extratowels" or "linen" or "toiletries" or "roomcleaning" or "cleaning" =>
                    $"/Housekeeping/Index?requestId={requestId}",
                "maintenance" or "engineering" or "repair" =>
                    $"/Housekeeping/Index?filterTaskType=Maintenance&requestId={requestId}",
                "laundry" or "laundryservice" or "pressing" =>
                    $"/Laundry/Index?requestId={requestId}",
                "transport" or "airporttransfer" or "airportpickup" or "airportdrop" =>
                    $"/Transport/Index?requestId={requestId}",
                "valet" or "valetparking" or "parking" =>
                    $"/Transport/Index?tab=valet&requestId={requestId}",
                "luggage" or "belldesk" or "bell" =>
                    $"/GuestServices/Index?service=Luggage&requestId={requestId}",
                "wakeup" or "wakeupcall" or "morningcall" =>
                    $"/GuestServices/Index?service=WakeUpCall&requestId={requestId}",
                "dining" or "roomservice" or "inroomdining" or "food" =>
                    $"/FoodOrders/Ird?requestId={requestId}",
                "spa" or "wellness" =>
                    $"/Spa/Index?requestId={requestId}",
                "concierge" or "guestservices" or "assistance" =>
                    $"/GuestServices/Index?service=Concierge&requestId={requestId}",
                _ =>
                    $"/GuestServices/Index?requestId={requestId}"
            };
        }

        private static string ResolveGuestServiceActionLabel(string? category)
        {
            var key = NormalizeGuestServiceCategory(category);

            return key switch
            {
                "housekeeping" or "extratowels" or "linen" or "toiletries" or "roomcleaning" or "cleaning" => "Open Housekeeping",
                "maintenance" or "engineering" or "repair" => "Open Maintenance",
                "laundry" or "laundryservice" or "pressing" => "Open Laundry",
                "transport" or "airporttransfer" or "airportpickup" or "airportdrop" => "Open Transport",
                "valet" or "valetparking" or "parking" => "Open Valet",
                "luggage" or "belldesk" or "bell" => "Open Luggage",
                "wakeup" or "wakeupcall" or "morningcall" => "Open Wake-Up",
                "dining" or "roomservice" or "inroomdining" or "food" => "Open IRD",
                "spa" or "wellness" => "Open Spa",
                _ => "Open Guest Services"
            };
        }

        private static string NormalizeGuestServiceCategory(string? category)
        {
            return new string((category ?? string.Empty)
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
        }
    }
}
