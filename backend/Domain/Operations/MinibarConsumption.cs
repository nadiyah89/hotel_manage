using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing minibar consumption posted to a stay.
/// </summary>
public class MinibarConsumption
{
    public int Id { get; set; }

    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string ItemName { get; set; } = string.Empty;

    [Range(1, 100)]
    public int Quantity { get; set; } = 1;

    public decimal UnitPrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public string RecordedBy { get; set; } = "Attendant";
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;

    public int? FolioItemId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
}
