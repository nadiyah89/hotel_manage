using System;
using System.Collections.Generic;
using Dotnetdashboard.Domain.Configuration;

namespace Dotnetdashboard.Application.Reporting
{
    public class CommandCenterViewModel
    {
        public int PropertyId { get; set; } = 1;
        public string PropertyName { get; set; } = "Sharann Luxury Palace";
        public DateTime BusinessDate { get; set; } = DateTime.UtcNow.Date;
        public bool IsBusinessDateOpen { get; set; } = true;
        
        public string ActiveMode { get; set; } = "immersive"; // "immersive" or "quickops"
        public string ActiveDepartment { get; set; } = "all";
        
        // Authorization & Capabilities
        public string UserRole { get; set; } = "Staff";
        public bool CanViewFinancials { get; set; } = false;
        public bool CanManageRooms { get; set; } = false;
        public bool CanPerformCheckIn { get; set; } = true;

        // Telemetry Ribbons
        public CommandCenterTelemetryModel Telemetry { get; set; } = new();

        // Architectural Floor/Wing Representation
        public List<CommandCenterFloorSection> Floors { get; set; } = new();

        // High-Velocity Urgent Operations Queue
        public List<CommandCenterUrgentAction> UrgentActions { get; set; } = new();

        // Authoritative Operational Feeds
        public List<CommandCenterArrivalItem> TodayArrivals { get; set; } = new();
        public List<CommandCenterDepartureItem> TodayDepartures { get; set; } = new();
        public List<CommandCenterHousekeepingItem> HousekeepingExceptions { get; set; } = new();
        public List<CommandCenterDiningAlert> ActiveDiningAlerts { get; set; } = new();
        public List<CommandCenterVipItem> VipRoster { get; set; } = new();
        public List<CommandCenterMaintenanceItem> MaintenanceRoomsList { get; set; } = new();
        public CommandCenterRevenueSnapshot RevenueSnapshot { get; set; } = new();
        public OwnerDashboardViewModel? OwnerDashboard { get; set; }
        public OwnerPortfolioViewModel? OwnerPortfolio { get; set; }

        // Property-Level Feature Toggles
        public PropertyFeatureSettings FeatureSettings { get; set; } = new();
    }

    public class CommandCenterTelemetryModel
    {
        public int TotalRooms { get; set; }
        public int AvailableRooms { get; set; }
        public int OccupiedRooms { get; set; }
        public int CleaningRooms { get; set; }
        public int DirtyRooms { get; set; }
        public int InspectedRooms { get; set; }
        public int MaintenanceRooms { get; set; }
        public decimal OccupancyPercent { get; set; }

        public int ArrivalsExpected { get; set; }
        public int DeparturesExpected { get; set; }
        public int InHouseGuests { get; set; }
        public int VipArrivals { get; set; }

        public int OpenGuestRequests { get; set; }
        public int OverdueSlas { get; set; }
        public int OpenFoodOrders { get; set; }
        public int OpenMaintenance { get; set; }
        public int HighBalanceFolios { get; set; }
        public int NightAuditExceptions { get; set; }

        // Authoritative Financial Telemetry (Role-Guarded)
        public decimal RevenueToday { get; set; }
        public decimal MonthToDateRevenue { get; set; }
        public decimal Adr { get; set; }
        public decimal RevPar { get; set; }
        public decimal TotalOutstandingLedger { get; set; }
        public bool HasReliableFinancialData { get; set; } = true;
    }

    public class CommandCenterFloorSection
    {
        public int FloorNumber { get; set; }
        public string WingName { get; set; } = "Palace Wing";
        public List<CommandCenterRoomStateCard> Rooms { get; set; } = new();
    }

    public class CommandCenterRoomStateCard
    {
        public int RoomId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public string RoomType { get; set; } = "Deluxe";
        public int Floor { get; set; } = 1;
        public decimal NightlyRate { get; set; }

        // Authoritative Operational State: Available, Occupied, VIP, Cleaning, Dirty, Maintenance
        public string OperationalState { get; set; } = "Available";
        public string CleaningStatus { get; set; } = "Clean";
        public bool IsMaintenanceLocked { get; set; }

        // Guest details (role-governed)
        public bool HasResidentGuest { get; set; }
        public string? GuestName { get; set; }
        public bool IsVip { get; set; }
        public string VipTier { get; set; } = "Standard";
        public DateTime? CheckInDate { get; set; }
        public DateTime? CheckOutDate { get; set; }

        // Operations
        public int ActiveRequestCount { get; set; }
        public int PendingDiningCount { get; set; }
        public string? AssignedHousekeeper { get; set; }

        // Financial (null if user not authorized)
        public decimal? FolioBalance { get; set; }
    }

    public class CommandCenterUrgentAction
    {
        public string ActionId { get; set; } = Guid.NewGuid().ToString();
        public string Type { get; set; } = "GENERAL"; // SLA, VIP, DINING, MAINTENANCE, TURNOVER, COMPLAINT, AUDIT
        public string Department { get; set; } = "FrontDesk"; // FrontDesk, Housekeeping, Dining, Maintenance, Finance
        public string Severity { get; set; } = "Warning"; // Critical, Warning, Info
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
        public DateTime? DueAt { get; set; }
        public int? MinutesRemaining { get; set; }
        public bool IsOverdue { get; set; }
        public int EntityId { get; set; }
        public string EntityType { get; set; } = string.Empty;
        public string TargetRoute { get; set; } = "#";
        public string TargetActionLabel { get; set; } = "View Details";
        public bool CanAct { get; set; } = true;
    }

    public class OmniSearchItem
    {
        public string Category { get; set; } = "Room"; // Room, Guest, Reservation, Folio, Request
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string BadgeText { get; set; } = string.Empty;
        public string BadgeClass { get; set; } = "info";
        public string Route { get; set; } = "#";
    }

    public class CommandCenterArrivalItem
    {
        public int BookingId { get; set; }
        public string GuestName { get; set; } = string.Empty;
        public string RoomType { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string ExpectedTime { get; set; } = "14:00";
        public string Status { get; set; } = "Confirmed";
        public bool IsVip { get; set; }
        public string VipTier { get; set; } = "Standard";
        public int Adults { get; set; } = 1;
        public DateTime CheckInDate { get; set; }
    }

    public class CommandCenterDepartureItem
    {
        public int CheckInId { get; set; }
        public string GuestName { get; set; } = string.Empty;
        public string RoomName { get; set; } = string.Empty;
        public DateTime CheckOutDate { get; set; }
        public decimal BalanceDue { get; set; }
        public bool IsSettled { get; set; }
        public string DepartureStatus { get; set; } = "Pending"; // "Pending" or "Departed"
    }

    public class CommandCenterHousekeepingItem
    {
        public int RoomId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public string RoomType { get; set; } = string.Empty;
        public int Floor { get; set; }
        public string CleaningStatus { get; set; } = "Dirty";
        public string? AssignedTo { get; set; }
        public bool IsTurnover { get; set; }
        public int? TaskId { get; set; }
    }

    public class CommandCenterDiningAlert
    {
        public int OrderId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public string GuestName { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = "New";
        public DateTime OrderedAt { get; set; }
        public int ElapsedMinutes { get; set; }
        public int ItemsCount { get; set; }
    }

    public class CommandCenterVipItem
    {
        public string GuestName { get; set; } = string.Empty;
        public string RoomNumber { get; set; } = string.Empty;
        public string VipTier { get; set; } = "VIP";
        public string Status { get; set; } = "In-House"; // "Arriving" or "In-House"
        public string MobileNo { get; set; } = string.Empty;
    }

    public class CommandCenterMaintenanceItem
    {
        public int RoomId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;
        public string RoomType { get; set; } = string.Empty;
        public int Floor { get; set; }
        public string Status { get; set; } = "OutOfOrder";
        public string? Notes { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class CommandCenterRevenueSnapshot
    {
        public decimal RevenueToday { get; set; }
        public decimal MonthToDateRevenue { get; set; }
        public decimal Adr { get; set; }
        public decimal RevPar { get; set; }
        public decimal TotalOutstandingLedger { get; set; }
        public bool CanViewFinancials { get; set; }
        public bool HasReliableData { get; set; } = true;
    }
}
