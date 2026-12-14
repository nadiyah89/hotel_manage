using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Immutable, persistent line item representing a financial charge, credit, tax, or adjustment on a guest folio.
/// Once posted, charges cannot be silently updated or deleted.
/// Corrections occur via voiding (retaining the record) or posting an offsetting adjustment.
/// </summary>
public class FolioItem
{
    [Key]
    public int Id { get; set; }

    public int FolioId { get; set; }
    public Folio? Folio { get; set; }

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

    /// <summary>
    /// Net amount = (Quantity * UnitPrice) + TaxAmount - DiscountAmount.
    /// Explicitly persisted for deterministic accounting without runtime re-calculation variance.
    /// </summary>
    public decimal NetAmount { get; set; }

    [MaxLength(50)]
    public string SourceType { get; set; } = "Manual";

    [MaxLength(100)]
    public string SourceId { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }

    public DateTime PostedAt { get; set; } = DateTime.UtcNow;

    [Required]
    [MaxLength(100)]
    public string PostedBy { get; set; } = "System";

    // Auditable voiding mechanism (replaces destructive deletion)
    public bool IsVoided { get; set; } = false;

    [MaxLength(500)]
    public string? VoidReason { get; set; }

    public DateTime? VoidedAt { get; set; }

    [MaxLength(100)]
    public string? VoidedBy { get; set; }
}
