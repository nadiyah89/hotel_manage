using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Authoritative, persistent financial ledger for a guest stay in SharannOS.
/// Tracks all line items, payments, credits, taxes, and balance history.
/// </summary>
public class Folio
{
    [Key]
    public int Id { get; set; }

    /// <summary>Linked CheckIn stay record ID.</summary>
    public int CheckInId { get; set; }

    /// <summary>Optional linked GuestBooking reservation ID.</summary>
    public int? BookingId { get; set; }

    [Required]
    [MaxLength(150)]
    public string GuestName { get; set; } = string.Empty;

    [MaxLength(100)]
    public string RoomName { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = FolioStatus.Open;

    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedAt { get; set; }

    [Required]
    [MaxLength(100)]
    public string CreatedBy { get; set; } = "System";

    [Required]
    [MaxLength(10)]
    public string Currency { get; set; } = "INR";

    /// <summary>Advance collected at check-in.</summary>
    public decimal AdvancePaid { get; set; }

    /// <summary>
    /// Concurrency token for optimistic locking on financial operations.
    /// Prevents lost updates during concurrent postings or payments.
    /// </summary>
    [ConcurrencyCheck]
    [MaxLength(64)]
    public string ConcurrencyToken { get; set; } = Guid.NewGuid().ToString("N");

    // Line items ledger
    public List<FolioItem> Items { get; set; } = new();

    // Payments recorded against this stay / folio
    public List<StayPayment> Payments { get; set; } = new();

    // ================= Deterministic Financial Calculations =================

    /// <summary>
    /// Subtotal before tax: sum of all non-voided charges (excluding explicit Tax/Discount items).
    /// </summary>
    public decimal SubTotal =>
        Items.Where(i => !i.IsVoided && i.Type != FolioItemType.Tax && i.Type != FolioItemType.Discount)
             .Sum(i => i.Quantity * i.UnitPrice);

    /// <summary>
    /// Total tax: sum of explicit Tax line items + item-level TaxAmounts for non-voided items.
    /// </summary>
    public decimal TaxTotal =>
        Items.Where(i => !i.IsVoided && i.Type == FolioItemType.Tax).Sum(i => i.NetAmount)
        + Items.Where(i => !i.IsVoided && i.Type != FolioItemType.Tax).Sum(i => i.TaxAmount);

    /// <summary>
    /// Total discount: sum of explicit Discount line items + item-level DiscountAmounts for non-voided items.
    /// </summary>
    public decimal DiscountTotal =>
        Math.Abs(Items.Where(i => !i.IsVoided && i.Type == FolioItemType.Discount).Sum(i => i.NetAmount))
        + Items.Where(i => !i.IsVoided && i.Type != FolioItemType.Discount).Sum(i => i.DiscountAmount);

    /// <summary>
    /// Net grand total charges across all valid (non-voided) ledger line items.
    /// </summary>
    public decimal GrandTotal =>
        Items.Where(i => !i.IsVoided).Sum(i => i.NetAmount);

    /// <summary>
    /// Total settled payments posted to this stay/folio (including advance collected at check-in).
    /// </summary>
    public decimal TotalPaid =>
        AdvancePaid +
        Payments.Where(p => p.Status != PaymentStatus.Voided && p.Status != PaymentStatus.Refunded)
                .Sum(p => p.Amount);

    /// <summary>
    /// Outstanding balance. Positive means guest owes money. <= 0 means settled or overpaid.
    /// </summary>
    public decimal OutstandingBalance => GrandTotal - TotalPaid;

    /// <summary>
    /// True if folio is settled within a standard rounding tolerance (0.01).
    /// </summary>
    public bool IsSettled => OutstandingBalance <= 0.01m;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal TotalCharges => GrandTotal;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal CurrentBalance => OutstandingBalance;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal TotalTaxes => TaxTotal;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal TotalPayments => TotalPaid;
}
