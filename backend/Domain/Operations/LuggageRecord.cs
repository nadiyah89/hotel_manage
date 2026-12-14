using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a Bell Desk luggage operation
/// (Arrival delivery, departure pickup, short-term storage, tag tracking).
/// </summary>
public class LuggageRecord
{
    public int Id { get; set; }
    public int? GuestServiceRequestId { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    public string OperationType { get; set; } = "ArrivalDelivery";
    // ArrivalDelivery, DeparturePickup, TemporaryStorage, RoomTransfer

    [Range(1, 100)]
    public int BagCount { get; set; } = 1;

    public string TagReference { get; set; } = string.Empty;
    public string StorageLocation { get; set; } = "BellDeskCloset";
    public string Status { get; set; } = "CheckedIn"; // CheckedIn, InTransit, DeliveredToRoom, Stored, ReleasedToGuest
    public string AssignedStaff { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string CreatedBy { get; set; } = "Staff";
}
