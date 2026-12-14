using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Dotnetdashboard.Models;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Immutable historical snapshot of an enhancement purchased or requested for a booking.
/// Retains exact pricing, tax, guarantee mode, and operational handoff details at booking time.
/// </summary>
public class BookingEnhancementSnapshot
{
    public int Id { get; set; }

    [Required]
    public int GuestBookingId { get; set; }

    [ForeignKey(nameof(GuestBookingId))]
    public GuestBooking? GuestBooking { get; set; }

    public int? PropertyBookingEnhancementId { get; set; }

    [Required]
    [MaxLength(64)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(64)]
    public string Category { get; set; } = "General";

    [Required]
    [MaxLength(64)]
    public string PricingType { get; set; } = "FixedPerBooking";

    public decimal UnitPrice { get; set; }

    public int Quantity { get; set; } = 1;

    public int NightsCount { get; set; } = 1;

    public int GuestsCount { get; set; } = 1;

    public decimal TotalBasePrice { get; set; }

    public decimal TaxRate { get; set; } = 0.18m;

    public decimal TaxAmount { get; set; }

    public decimal GrandTotal { get; set; }

    /// <summary>
    /// True if confirmed & paid/guaranteed; False if guest request subject to hotel availability.
    /// </summary>
    public bool IsGuaranteed { get; set; } = true;

    [MaxLength(64)]
    public string OperationalHandoffType { get; set; } = "None";

    [MaxLength(32)]
    public string HandoffStatus { get; set; } = "Pending"; // Pending, Dispatched, Completed, Cancelled, ReviewRequired, NotApplicable

    [MaxLength(80)]
    public string? HandoffEntityId { get; set; }

    [MaxLength(120)]
    public string? HandoffIdempotencyKey { get; set; }

    [MaxLength(500)]
    public string? GuestNotes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
