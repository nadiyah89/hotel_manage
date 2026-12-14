using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.Application.Billing;

/// <summary>
/// Single source of truth for a guest stay folio.
/// Contains all line items and computed totals for a stay.
/// The UI consumes this ViewModel — no financial arithmetic in views or controllers.
/// </summary>
public sealed class FolioViewModel
{
    // --- Stay ---
    public int CheckInId { get; init; }
    public string GuestName { get; init; } = string.Empty;
    public string MobileNo { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string RoomName { get; init; } = string.Empty;
    public DateTime ArrivalDate { get; init; }
    public DateTime DepartureDate { get; init; }
    public int Nights => Math.Max(1, (DepartureDate.Date - ArrivalDate.Date).Days);
    public bool IsCheckedOut { get; init; }
    public DateTime? CheckedOutAt { get; init; }

    // --- Charges ---
    /// <summary>Base room charge as agreed at check-in.</summary>
    public decimal RoomCharge { get; init; }

    /// <summary>Additional manually posted charges (future: mini-bar, laundry, etc.).</summary>
    public decimal AdditionalCharges { get; init; }

    /// <summary>Extra guest / extra adult charges.</summary>
    public decimal ExtraGuestCharges { get; init; }

    /// <summary>Food and beverage charges posted from room service orders.</summary>
    public decimal FoodCharges { get; init; }

    /// <summary>Tax rate applied (e.g. 0.18 for 18% GST). 0 if no tax configured.</summary>
    public decimal TaxRate { get; init; }

    // --- Payments ---
    /// <summary>Advance collected at check-in.</summary>
    public decimal AdvancePaid { get; init; }

    /// <summary>All payments recorded against this stay after check-in.</summary>
    public List<StayPayment> Payments { get; init; } = new();

    // --- Food orders associated with this stay ---
    public List<FoodOrder> FoodOrders { get; init; } = new();

    // --- Computed totals (deterministic — no rounding ambiguity) ---

    /// <summary>Sum of room + extra guest + additional + food charges, before tax.</summary>
    public decimal SubTotal => RoomCharge + ExtraGuestCharges + AdditionalCharges + FoodCharges;

    /// <summary>Tax computed on SubTotal, rounded to 2dp using MidpointRounding.AwayFromZero.</summary>
    public decimal TaxAmount => decimal.Round(SubTotal * TaxRate, 2, MidpointRounding.AwayFromZero);

    /// <summary>Grand total = SubTotal + Tax.</summary>
    public decimal GrandTotal => SubTotal + TaxAmount;

    /// <summary>Total cash collected = advance + all stay payments.</summary>
    public decimal TotalPaid => AdvancePaid + Payments.Sum(p => p.Amount);

    /// <summary>Outstanding balance. Positive = guest owes money. Zero or negative = settled or overpaid.</summary>
    public decimal OutstandingBalance => GrandTotal - TotalPaid;

    /// <summary>True if the folio is fully settled (balance <= 0).</summary>
    public bool IsSettled => OutstandingBalance <= 0;
}
