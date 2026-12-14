using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Authoritative guest tax invoice domain entity generated from a finalized folio.
/// Once issued, an invoice is immutable.
/// </summary>
public class Invoice
{
    [Key]
    public int Id { get; set; }

    /// <summary>
    /// Unique deterministic invoice number, e.g. "INV-2026-00001".
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string InvoiceNumber { get; set; } = string.Empty;

    public int FolioId { get; set; }
    public Folio? Folio { get; set; }

    public int CheckInId { get; set; }

    [Required]
    [MaxLength(150)]
    public string GuestName { get; set; } = string.Empty;

    [MaxLength(50)]
    public string GuestTaxId { get; set; } = string.Empty; // e.g. GSTIN

    [MaxLength(300)]
    public string BillingAddress { get; set; } = string.Empty;

    public DateTime StayArrivalDate { get; set; }
    public DateTime StayDepartureDate { get; set; }

    [MaxLength(100)]
    public string RoomName { get; set; } = string.Empty;

    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal BalanceDue { get; set; }

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = "Issued"; // Draft, Issued, Paid, Cancelled

    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;

    [Required]
    [MaxLength(100)]
    public string IssuedBy { get; set; } = "Staff";

    public List<InvoiceItem> Items { get; set; } = new();
}

/// <summary>
/// Immutable itemized line on an issued guest tax invoice.
/// </summary>
public class InvoiceItem
{
    [Key]
    public int Id { get; set; }

    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }

    [Required]
    [MaxLength(50)]
    public string Type { get; set; } = FolioItemType.RoomCharge;

    [Required]
    [MaxLength(300)]
    public string Description { get; set; } = string.Empty;

    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetAmount { get; set; }
}
