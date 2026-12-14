using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Events;

public class EventSpace
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string Name { get; set; } = string.Empty;
    public string LocationFloor { get; set; } = "Ground Floor";
    public decimal AreaSquareMeters { get; set; } = 150m;

    public int TheaterCapacity { get; set; } = 100;
    public int ClassroomCapacity { get; set; } = 60;
    public int BoardroomCapacity { get; set; } = 30;
    public int BanquetCapacity { get; set; } = 80;
    public int CocktailCapacity { get; set; } = 120;

    public decimal BaseHalfDayRate { get; set; } = 25000m;
    public decimal BaseFullDayRate { get; set; } = 45000m;
    public string Status { get; set; } = "Active"; // Active, Maintenance
}

public static class MiceBookingStatus
{
    public const string Inquiry = "Inquiry";
    public const string Tentative = "Tentative";
    public const string Confirmed = "Confirmed";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public class MeetingBooking
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string EventName { get; set; } = string.Empty;

    public int EventSpaceId { get; set; }
    public string EventSpaceName { get; set; } = string.Empty;

    [Required] public string ClientName { get; set; } = string.Empty;
    public string ClientEmail { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;

    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }

    public int AttendeeCount { get; set; } = 20;
    public string SetupStyle { get; set; } = "Boardroom"; // Theater, Classroom, Boardroom, Banquet, UShape, Cocktail
    public string Status { get; set; } = MiceBookingStatus.Inquiry;

    public DateTime? TentativeHoldExpiresAt { get; set; }

    public decimal BaseRent { get; set; }
    public decimal PackageAmount { get; set; }
    public decimal AvAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public decimal DepositRequired { get; set; }
    public decimal DepositPaid { get; set; }

    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "MiceSales";
}

public class MeetingPackage
{
    public int Id { get; set; }
    [Required] public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal PerDelegateRate { get; set; }
    public int MinimumAttendees { get; set; } = 10;
    public string Inclusions { get; set; } = "Morning Coffee Break, Working Lunch, Afternoon Tea, Standard AV";
    public bool IsActive { get; set; } = true;
}

public class MeetingAvRequirement
{
    public int Id { get; set; }
    public int MeetingBookingId { get; set; }

    public string VideoConferencingPlatform { get; set; } = "TeamsRooms"; // TeamsRooms, ZoomRooms, Webex, GoogleMeet, Standalone
    public int DedicatedBandwidthMbps { get; set; } = 100;
    public int CamerasCount { get; set; } = 2;
    public int MicrophonesCount { get; set; } = 4;
    public int DisplaysCount { get; set; } = 2;
    public bool AudioSystemRequired { get; set; } = true;
    public bool DedicatedTechnicianRequired { get; set; } = true;
    public bool SessionRecordingRequired { get; set; } = false;

    public string Status { get; set; } = "Configured"; // Requested, Configured, Tested, Active, Completed
    public decimal EquipmentCharge { get; set; } = 0m;
    public string Notes { get; set; } = string.Empty;
}
