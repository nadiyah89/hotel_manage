using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a high-touch Concierge service request.
/// </summary>
public class ConciergeRequest
{
    public int Id { get; set; }
    public int? GuestServiceRequestId { get; set; }

    public int? StayId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    [Required]
    public string Category { get; set; } = "Restaurant"; 
    // Restaurant, LocalRecommendations, Tickets, Experiences, Transport, SpecialArrangements, Celebrations, General

    [Required]
    public string Description { get; set; } = string.Empty;

    public string ConciergeOwner { get; set; } = string.Empty;
    public string Status { get; set; } = "Open"; // Open, InProgress, Confirmed, Completed, Cancelled
    public string PartnerReference { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ConfirmationDetails { get; set; } = string.Empty;

    public DateTime? TargetDateTime { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string CreatedBy { get; set; } = "Guest";
}
