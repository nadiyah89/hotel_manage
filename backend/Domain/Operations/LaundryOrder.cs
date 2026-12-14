using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a guest laundry order.
/// </summary>
public class LaundryOrder
{
    public int Id { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    public string ServiceType { get; set; } = "Regular"; // Regular, Express, DryCleaning, PressingOnly
    public int ItemCount { get; set; } = 1;
    public string ItemDetails { get; set; } = string.Empty; // e.g. "2x Shirts, 1x Trousers, 1x Suit"

    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public string Status { get; set; } = "PickupRequested"; 
    // PickupRequested, Collected, Processing, Ready, Delivered, Cancelled

    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CollectedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string ProcessedBy { get; set; } = string.Empty;
}

public static class LaundryOrderStatus
{
    public const string PickupRequested = "PickupRequested";
    public const string Collected = "Collected";
    public const string Processing = "Processing";
    public const string Ready = "Ready";
    public const string DeliveryRequired = "DeliveryRequired";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";

    public static readonly string[] OrderedFlow =
    [
        PickupRequested,
        Collected,
        Processing,
        Ready,
        DeliveryRequired,
        Delivered
    ];
}
