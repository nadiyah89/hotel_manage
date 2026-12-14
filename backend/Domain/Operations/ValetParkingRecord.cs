using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a valet parking operation and key custody.
/// </summary>
public class ValetParkingRecord
{
    public int Id { get; set; }
    public int? GuestServiceRequestId { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required] public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;

    [Required] public string VehicleNumber { get; set; } = string.Empty;
    public string VehicleMakeModel { get; set; } = string.Empty;

    public string TicketNumber { get; set; } = string.Empty; // e.g. VAL-yyMMdd-XXXX
    public string ParkingBay { get; set; } = string.Empty;

    public DateTime ReceivedTime { get; set; } = DateTime.UtcNow;
    public DateTime? RequestedRetrievalTime { get; set; }
    public DateTime? DeliveredTime { get; set; }
    public DateTime? ReturnedToGuestAt { get; set; }

    public string AssignedValet { get; set; } = string.Empty;
    public string KeyStatus { get; set; } = "AtKiosk"; // AtKiosk, WithDriver, InVehicle, Delivered
    public string Status { get; set; } = "Parked"; // Parked, RetrievalRequested, InTransit, DeliveredToPorch, ReturnedToGuest

    public decimal FeeAmount { get; set; } = 0m;
    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
