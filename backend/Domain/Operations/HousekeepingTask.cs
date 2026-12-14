using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Operational housekeeping task tracking room cleaning, turnaround, and inspection workflows.
/// </summary>
public class HousekeepingTask
{
    [Key]
    public int Id { get; set; }

    public int RoomId { get; set; }
    public Room? Room { get; set; }

    [MaxLength(100)]
    public string RoomName { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string TaskType { get; set; } = HousekeepingTaskType.CheckOutCleaning;

    [Required]
    [MaxLength(30)]
    public string Priority { get; set; } = HousekeepingPriority.Normal;

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = HousekeepingTaskStatus.Pending;

    [MaxLength(120)]
    public string AssignedTo { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? InspectedAt { get; set; }

    [MaxLength(120)]
    public string? InspectedBy { get; set; }

    public bool? InspectionPassed { get; set; }

    [MaxLength(100)]
    public string CreatedBy { get; set; } = "System";
}

public static class HousekeepingTaskType
{
    public const string CheckOutCleaning = "CheckOutCleaning";
    public const string StayoverCleaning = "StayoverCleaning";
    public const string DailyCleaning = "DailyCleaning";
    public const string DeepClean = "DeepClean";
    public const string Inspection = "Inspection";
    public const string Maintenance = "Maintenance";
    public const string Turndown = "Turndown";

    public static readonly string[] All = [CheckOutCleaning, StayoverCleaning, DailyCleaning, DeepClean, Inspection, Maintenance, Turndown];
}

public static class HousekeepingPriority
{
    public const string High = "High";
    public const string Normal = "Normal";
    public const string Low = "Low";

    public static readonly string[] All = [High, Normal, Low];
}

public static class HousekeepingTaskStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Inspected = "Inspected";
    public const string Cancelled = "Cancelled";
    public const string Declined = "Declined";
    public const string Dnd = "DND";

    public static readonly string[] All = [Pending, Approved, InProgress, Completed, Inspected, Cancelled, Declined, Dnd];
}
