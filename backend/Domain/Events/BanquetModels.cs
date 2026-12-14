using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Events;

public class BanquetEventOrder
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string BeoNumber { get; set; } = string.Empty; // e.g. BEO-yyMMdd-XXXX
    [Required] public string EventName { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;
    public string ClientContact { get; set; } = string.Empty;

    public int VenueSpaceId { get; set; }
    public string VenueSpaceName { get; set; } = string.Empty;

    public DateTime EventDate { get; set; }
    public string StartTime { get; set; } = "18:00";
    public string EndTime { get; set; } = "23:00";

    public int ExpectedGuests { get; set; } = 100;
    public int GuaranteedGuests { get; set; } = 90;

    // Versioning
    public int VersionNumber { get; set; } = 1;
    public bool IsCurrentApproved { get; set; } = true;
    public string ChangeSummary { get; set; } = "Initial Approved Version";

    public string MenuDetails { get; set; } = string.Empty;
    public string BarServiceDetails { get; set; } = string.Empty;
    public string SetupInstructions { get; set; } = string.Empty;
    public string AvInstructions { get; set; } = string.Empty;
    public string DecorNotes { get; set; } = string.Empty;
    public string SpecialRequests { get; set; } = string.Empty;

    public string CreatedBy { get; set; } = "BanquetManager";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTime? ApprovedAt { get; set; }
}

public class BanquetDepartmentTask
{
    public int Id { get; set; }
    public int BeoId { get; set; }
    public string BeoNumber { get; set; } = string.Empty;

    public string Department { get; set; } = "BanquetOperations"; 
    // Kitchen, FoodAndBeverage, BanquetOperations, Engineering, Housekeeping, AudioVisual

    public string Title { get; set; } = string.Empty;
    public string Instructions { get; set; } = string.Empty;
    public DateTime TargetCompletionTime { get; set; }

    public string Status { get; set; } = "Pending"; // Pending, Acknowledged, Completed
    public DateTime? CompletedAt { get; set; }
    public string CompletedBy { get; set; } = string.Empty;
}

public class WeddingPlan
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string CoupleNames { get; set; } = string.Empty; // e.g. "Aarav & Ananya"
    public string PrimaryContactName { get; set; } = string.Empty;
    public string PrimaryContactPhone { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    public decimal EstimatedBudget { get; set; }
    public decimal TotalDepositsReceived { get; set; }

    public string Status { get; set; } = "Planning"; // Planning, Confirmed, Completed, Cancelled
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class WeddingEventSegment
{
    public int Id { get; set; }
    public int WeddingPlanId { get; set; }
    [Required] public string SegmentName { get; set; } = "WeddingCeremony"; 
    // Mehendi, Sangeet, Haldi, WeddingCeremony, ReceptionDinner

    public string VenueName { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int GuestCount { get; set; } = 200;
    public string SpecialRequirements { get; set; } = string.Empty;
}

public class EventRoomBlock
{
    public int Id { get; set; }
    public int? PropertyId { get; set; }
    public int? RoomCategoryId { get; set; }
    public int? EventMasterAccountId { get; set; }
    public int? WeddingPlanId { get; set; }

    [Required] public string GroupName { get; set; } = string.Empty;
    public string RoomType { get; set; } = "Deluxe";
    public int BlockedRoomsCount { get; set; } = 10;

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal AgreedNightlyRate { get; set; }

    public DateTime CutoffDate { get; set; } // Deadline after which unbooked blocked rooms are released back to public
    public bool IsReleased { get; set; } = false;
    public DateTime? ReleasedAt { get; set; }
    public string Notes { get; set; } = string.Empty;
}
