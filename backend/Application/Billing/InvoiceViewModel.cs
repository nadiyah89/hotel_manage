namespace Dotnetdashboard.Application.Billing;

/// <summary>
/// Data contract for presentation or rendering of an authoritative hotel invoice.
/// Generated from finalized Folio state; views and PDF renderers do not recalculate arithmetic.
/// </summary>
public sealed class InvoiceViewModel
{
    public int InvoiceId { get; init; }
    public string InvoiceNumber { get; init; } = string.Empty;
    public int FolioId { get; init; }
    public int CheckInId { get; init; }

    // Hotel / Property Metadata
    public string HotelName { get; init; } = "SharannOS Luxury Hotels";
    public string HotelAddress { get; init; } = string.Empty;
    public string HotelGstin { get; init; } = string.Empty;
    public string HotelPhone { get; init; } = string.Empty;
    public string HotelEmail { get; init; } = string.Empty;

    // Guest Metadata
    public string GuestName { get; init; } = string.Empty;
    public string GuestTaxId { get; init; } = string.Empty;
    public string BillingAddress { get; init; } = string.Empty;

    // Stay Details
    public string RoomName { get; init; } = string.Empty;
    public DateTime StayArrivalDate { get; init; }
    public DateTime StayDepartureDate { get; init; }
    public int Nights => Math.Max(1, (StayDepartureDate.Date - StayArrivalDate.Date).Days);

    // Financial Totals (Immutable snapshot from Folio)
    public decimal SubTotal { get; init; }
    public decimal TaxAmount { get; init; }
    public decimal DiscountAmount { get; init; }
    public decimal GrandTotal { get; init; }
    public decimal PaidAmount { get; init; }
    public decimal BalanceDue { get; init; }

    public string Status { get; init; } = "Issued";
    public DateTime IssuedAt { get; init; }
    public string IssuedBy { get; init; } = "Staff";

    // Itemized lines
    public List<InvoiceItemViewModel> Items { get; init; } = new();

    // Payment transactions recorded against this invoice
    public List<InvoicePaymentViewModel> Payments { get; init; } = new();
}

public sealed class InvoiceItemViewModel
{
    public int Id { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal TaxAmount { get; init; }
    public decimal DiscountAmount { get; init; }
    public decimal NetAmount { get; init; }
}

public sealed class InvoicePaymentViewModel
{
    public int Id { get; init; }
    public decimal Amount { get; init; }
    public string Method { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
    public DateTime Date { get; init; }
}
