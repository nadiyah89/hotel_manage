using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a guest special occasion celebration
/// (Birthday, Anniversary, Honeymoon, VIP Milestone).
/// Generates cross-departmental coordination tasks without leaking confidential private information.
/// </summary>
public class SpecialOccasion
{
    public int Id { get; set; }
    public int? PropertyId { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    [Required]
    public string OccasionType { get; set; } = "Birthday"; 
    // Birthday, Anniversary, Honeymoon, Wedding, Milestone, Custom

    public DateTime OccasionDate { get; set; } = DateTime.UtcNow.Date;
    public string Notes { get; set; } = string.Empty;

    public bool HousekeepingAmenityRequested { get; set; } = true;
    public bool PastryAmenityRequested { get; set; } = true;
    public bool FrontDeskGreetingRequested { get; set; } = true;

    public string Status { get; set; } = "Planned"; // Planned, InProgress, Fulfilled, Cancelled
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FulfilledAt { get; set; }
    public string FulfilledBy { get; set; } = string.Empty;
}
