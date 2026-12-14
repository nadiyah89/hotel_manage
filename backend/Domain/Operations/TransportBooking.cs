using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing guest transport (Airport transfer, chauffeur, excursion).
/// </summary>
public class TransportBooking
{
    public int Id { get; set; }
    public int? PropertyId { get; set; }
    public int? GuestServiceRequestId { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    public string ContactNumber { get; set; } = string.Empty;

    public string BookingType { get; set; } = "AirportPickup"; 
    // AirportPickup, AirportDrop, LocalTransfer, HourlyChauffeur

    public string PickupLocation { get; set; } = string.Empty;
    public string DropLocation { get; set; } = string.Empty;
    public DateTime ScheduledDateTime { get; set; } = DateTime.UtcNow.AddHours(2);

    public int PassengerCount { get; set; } = 1;
    public string FlightOrTrainNumber { get; set; } = string.Empty;

    public string VehicleType { get; set; } = "LuxurySedan"; // LuxurySedan, PremiumSUV, Van
    public string VehicleNumber { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string DriverContact { get; set; } = string.Empty;

    public decimal EstimatedAmount { get; set; }
    public string Status { get; set; } = "Scheduled"; // Scheduled, Dispatched, InProgress, Completed, Cancelled
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string CreatedBy { get; set; } = "FrontDesk";
}
