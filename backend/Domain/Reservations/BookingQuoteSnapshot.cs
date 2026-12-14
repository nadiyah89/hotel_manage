using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.Domain.Reservations;

public sealed class BookingQuoteSnapshot
{
    public int PropertyId { get; set; }
    public int RoomCategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }
    public string Currency { get; set; } = "INR";
    public decimal NightlyRoomTariff { get; set; }
    public decimal RoomSubTotal { get; set; }
    public decimal RoomTaxAmount { get; set; }
    public decimal EnhancementsSubTotal { get; set; }
    public decimal EnhancementsTaxAmount { get; set; }
    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public string CancellationTerms { get; set; } = string.Empty;
    public List<BookingQuoteEnhancement> Enhancements { get; set; } = [];
}

public sealed class BookingQuoteEnhancement
{
    public int PropertyBookingEnhancementId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string PricingType { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public int NightsCount { get; set; }
    public int GuestsCount { get; set; }
    public decimal BasePrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public bool IsGuaranteed { get; set; }
    public string OperationalHandoffType { get; set; } = string.Empty;
    public string? GuestNotes { get; set; }

    public BookingEnhancementSnapshot ToBookingSnapshot(int bookingId) => new()
    {
        GuestBookingId = bookingId,
        PropertyBookingEnhancementId = PropertyBookingEnhancementId,
        Code = Code,
        DisplayName = DisplayName,
        Category = Category,
        PricingType = PricingType,
        UnitPrice = UnitPrice,
        Quantity = Quantity,
        NightsCount = NightsCount,
        GuestsCount = GuestsCount,
        TotalBasePrice = BasePrice,
        TaxRate = TaxRate,
        TaxAmount = TaxAmount,
        GrandTotal = GrandTotal,
        IsGuaranteed = IsGuaranteed,
        OperationalHandoffType = OperationalHandoffType,
        HandoffStatus = OperationalHandoffType == "None" ? "NotApplicable" : "Pending",
        HandoffIdempotencyKey = $"BK{bookingId}_ENH{PropertyBookingEnhancementId}_{OperationalHandoffType}",
        GuestNotes = GuestNotes,
        CreatedAt = DateTime.UtcNow
    };
}
