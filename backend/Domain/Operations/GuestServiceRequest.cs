using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a unified guest service request.
/// Covers all categories (amenities, housekeeping, bell desk, concierge, engineering)
/// with full timestamp auditing and SLA compliance tracking.
/// </summary>
public class GuestServiceRequest
{
    public int Id { get; set; }

    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    public int? CheckInId { get; set; }
    public int? GuestProfileId { get; set; }

    [Required]
    public string GuestName { get; set; } = string.Empty;

    [Required]
    public string Category { get; set; } = GuestRequestCategory.Water;

    public string Department { get; set; } = "Housekeeping"; // Housekeeping, FrontDesk, Concierge, Engineering, InRoomDining

    [Required]
    public string Description { get; set; } = string.Empty;

    public string Priority { get; set; } = "Normal"; // Low, Normal, High, Urgent
    public string Status { get; set; } = GuestRequestStatus.New;

    public string AssignedTo { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ResolutionDetails { get; set; } = string.Empty;
    public string LinkedEntityType { get; set; } = string.Empty;
    public int? LinkedEntityId { get; set; }

    // SLA & Timing
    public int TargetResolutionMinutes { get; set; } = 15;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime DueAt { get; set; } = DateTime.UtcNow.AddMinutes(15);
    public DateTime? AcknowledgedAt { get; set; }
    public DateTime? AssignedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    public int EscalationLevel { get; set; } = 0; // 0 = Normal, 1 = Escalated to Supervisor, 2 = Escalated to Duty Manager
    public string CreatedBy { get; set; } = "Guest"; // Guest, FrontDesk, Housekeeper, Operator
}
