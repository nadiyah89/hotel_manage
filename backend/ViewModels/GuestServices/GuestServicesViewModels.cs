using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.ViewModels.GuestServices;

public class GuestServicesDashboardViewModel
{
    public PropertyFeatureSettings Settings { get; set; } = new();
    public string ActiveTab { get; set; } = "requests";

    // Operational Pulse Counts (Authoritative)
    public int ActiveRequestsCount { get; set; }
    public int SlaAtRiskOrOverdueCount { get; set; }
    public int LuggageInTransitCount { get; set; }
    public int StoredLuggageCount { get; set; }
    public int WakeUpCallsTodayCount { get; set; }
    public int OpenConciergeRequestsCount { get; set; }
    public int VipInHouseCount { get; set; }

    // Tab 1: Requests
    public List<GuestServiceRequestItemViewModel> Requests { get; set; } = [];
    public string? FilterDepartment { get; set; }
    public string? FilterStatus { get; set; }
    public string? FilterPriority { get; set; }

    // Tab 2: Luggage
    public List<LuggageRecord> ActiveDeliveries { get; set; } = [];
    public List<LuggageRecord> StoredLuggage { get; set; } = [];
    public List<LuggageRecord> RecentLuggage { get; set; } = [];

    // Tab 3: Wake-Up Calls
    public List<WakeUpCall> TodayWakeUpCalls { get; set; } = [];
    public List<WakeUpCall> TomorrowWakeUpCalls { get; set; } = [];
    public List<WakeUpCall> FutureWakeUpCalls { get; set; } = [];
    public List<WakeUpCall> CompletedWakeUpCalls { get; set; } = [];
    public Dictionary<int, List<WakeUpCallAttempt>> WakeUpAttemptsByCallId { get; set; } = [];

    // Tab 4: Concierge Itineraries
    public List<ConciergeRequest> ActiveConciergeRequests { get; set; } = [];

    // Tab 5: Ancillaries (Occasions, Lost & Found, Complaints)
    public List<SpecialOccasion> UpcomingOccasions { get; set; } = [];
    public List<LostAndFoundItem> UnclaimedLostAndFound { get; set; } = [];
    public List<GuestComplaint> ActiveComplaints { get; set; } = [];

    // Role & Permissions
    public bool CanManageCompensation { get; set; }
    public bool IsAdminOrManager { get; set; }
    public string CurrentUserRole { get; set; } = "Staff";

    // Stay selection lookup for intake modals
    public List<ActiveStayOptionViewModel> ActiveStays { get; set; } = [];
    public List<PropertyServiceCatalogItem> RequestServices { get; set; } = [];
}

public class ActiveStayOptionViewModel
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string VipTier { get; set; } = "Standard";
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
}

public class GuestServiceRequestItemViewModel
{
    public int Id { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public int? CheckInId { get; set; }
    public int? GuestProfileId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Priority { get; set; } = "Normal";
    public string Status { get; set; } = "New";
    public string AssignedTo { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ResolutionDetails { get; set; } = string.Empty;
    public int TargetResolutionMinutes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public DateTime? AssignedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int EscalationLevel { get; set; }
    public string CreatedBy { get; set; } = string.Empty;

    public int MinutesRemaining { get; set; }
    public bool IsOverdue { get; set; }
    public bool IsAtRisk { get; set; }

    public string SlaBadgeClass =>
        IsOverdue ? "sh-sla-breached" :
        IsAtRisk ? "sh-sla-risk" :
        "sh-sla-normal";
}

/// <summary>
/// Strictly sanitized guest stay projection for Concierge & Front Desk operational desks.
/// Strictly excludes government ID numbers, advance payments, folio balances, and card tokens.
/// TotalLifetimeSpend is strictly masked/null for non-manager roles.
/// </summary>
public class SanitizedStayContextViewModel
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public string VipTier { get; set; } = "Standard";
    public int TotalStaysCount { get; set; }

    // Privacy-guarded lifetime spend (null/masked for FrontDesk/Concierge)
    public decimal? TotalLifetimeSpend { get; set; }
    public bool CanViewFinancialProfile { get; set; }

    // Operational preferences (minimal necessary)
    public string RoomPreferences { get; set; } = string.Empty;
    public string AccessibilityNeeds { get; set; } = string.Empty;
    public string DietaryRequirements { get; set; } = string.Empty;

    // Active operational requests
    public List<GuestServiceRequestItemViewModel> ActiveRequests { get; set; } = [];
    public List<LuggageRecord> ActiveLuggage { get; set; } = [];
    public List<WakeUpCall> ScheduledWakeUpCalls { get; set; } = [];
    public List<ConciergeRequest> ActiveConciergeRequests { get; set; } = [];
    public List<TransportBooking> ActiveTransportBookings { get; set; } = [];
    public List<ValetParkingRecord> ActiveValetRecords { get; set; } = [];
}

// Action DTOs

public class CreateGuestRequestInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    [Required]
    public string Category { get; set; } = GuestRequestCategory.Water;
    public string? Department { get; set; }
    public string Priority { get; set; } = "Normal";
    [Required]
    public string Description { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

public class ReassignDepartmentInput
{
    public int RequestId { get; set; }
    [Required]
    public string TargetDepartment { get; set; } = string.Empty;
    [Required]
    public string Reason { get; set; } = string.Empty;
}

public class LuggageIntakeInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    public string OperationType { get; set; } = "ArrivalDelivery"; // ArrivalDelivery, DeparturePickup, TemporaryStorage, RoomTransfer
    [Range(1, 100)]
    public int BagCount { get; set; } = 1;
    public string StorageLocation { get; set; } = "BellDeskCloset";
    public string? AssignedStaff { get; set; }
    public string? Notes { get; set; }
}

public class ScheduleWakeUpInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    [Required]
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    public DateTime ScheduledTime { get; set; } = DateTime.UtcNow.Date.AddDays(1).AddHours(7);
    /// <summary>
    /// Neutral label: Call Instructions. Special operational guidance for wake-up call (NOT F&B orders).
    /// </summary>
    public string? CallInstructions { get; set; }
}

public class SnoozeWakeUpInput
{
    public int CallId { get; set; }
    public int Minutes { get; set; } = 10;
}

public class RecordWakeUpAttemptInput
{
    public int CallId { get; set; }
    [Required]
    public string Outcome { get; set; } = WakeUpCallOutcome.NoAnswer;
    public string? Notes { get; set; }
}

public class RescheduleWakeUpInput
{
    public int CallId { get; set; }
    public DateTime ScheduledTime { get; set; }
    public string? CallInstructions { get; set; }
}

public class ConciergeRequestInput
{
    public int? StayId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    [Required]
    public string Category { get; set; } = "Restaurant";
    [Required]
    public string Description { get; set; } = string.Empty;
    public DateTime? TargetDateTime { get; set; }
    public string? PartnerReference { get; set; }
    public string? Notes { get; set; }
}

public class RegisterOccasionInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    public string OccasionType { get; set; } = "Birthday"; // Birthday, Anniversary, Honeymoon, Celebration
    public DateTime OccasionDate { get; set; } = DateTime.UtcNow.Date;
    public string? PreferredAmenity { get; set; }
    public string? Notes { get; set; }
}

public class RegisterLostItemInput
{
    [Required]
    public string ItemName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    [Required]
    public string LocationFound { get; set; } = string.Empty;
    public string StorageLocation { get; set; } = "HousekeepingSecuritySafe";
}

public class ClaimLostItemInput
{
    public int ItemId { get; set; }
    [Required]
    public string ReturnedTo { get; set; } = string.Empty;
    [Required]
    public string ProofOfIdentityOrNotes { get; set; } = string.Empty;
}

public class LogComplaintInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required]
    public string GuestName { get; set; } = string.Empty;
    public string Department { get; set; } = "FrontDesk";
    public string Severity { get; set; } = "Medium";
    [Required]
    public string IssueDescription { get; set; } = string.Empty;
}

public class ServiceRecoveryCompensationInput
{
    public int ComplaintId { get; set; }
    [Range(0.01, 1000000)]
    public decimal Amount { get; set; }
    [Required]
    public string Reason { get; set; } = string.Empty;
}
