namespace Dotnetdashboard.Domain.Reservations;

public sealed class InventoryHold
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int PropertyId { get; set; }
    public int RoomCategoryId { get; set; }
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public decimal QuotedTotal { get; set; }
    public string QuoteSnapshotJson { get; set; } = string.Empty;
    public string Status { get; set; } = Active;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public int? GuestBookingId { get; set; }

    public const string Active = "Active";
    public const string Consumed = "Consumed";
    public const string Released = "Released";
    public const string Expired = "Expired";
}
