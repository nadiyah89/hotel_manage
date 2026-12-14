using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Events;

public class EventMasterAccount
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string AccountName { get; set; } = string.Empty;
    public string OrganizerName { get; set; } = string.Empty;
    public string OrganizerEmail { get; set; } = string.Empty;
    public string OrganizerPhone { get; set; } = string.Empty;
    public string Status { get; set; } = "Active"; // Active, Settled, Closed
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class EventFolio
{
    public int Id { get; set; }
    public int EventMasterAccountId { get; set; }
    [Required] public string EventName { get; set; } = string.Empty;
    public string Status { get; set; } = "Open"; // Open, Closed, Settled
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
    public string Currency { get; set; } = "INR";

    public List<EventFolioItem> Items { get; set; } = new();
    public List<EventDeposit> Deposits { get; set; } = new();

    public decimal TotalCharges => Items.Where(i => !i.IsVoided && i.ChargeCategory != "Tax" && i.ChargeCategory != "Discount").Sum(i => i.NetAmount);
    public decimal TotalTax => Items.Where(i => !i.IsVoided && i.ChargeCategory == "Tax").Sum(i => i.NetAmount) +
                               Items.Where(i => !i.IsVoided && i.ChargeCategory != "Tax").Sum(i => i.TaxAmount);
    public decimal TotalAdjustments => Items.Where(i => !i.IsVoided && i.ChargeCategory == "Adjustment").Sum(i => i.NetAmount);
    public decimal GrandTotal => Items.Where(i => !i.IsVoided).Sum(i => i.NetAmount);
    public decimal TotalDepositsApplied => Deposits.Where(d => d.Status == "AppliedToFinalSettlement").Sum(d => d.Amount);
    public decimal BalanceDue => Math.Max(0, GrandTotal - TotalDepositsApplied);
}

public class EventFolioItem
{
    public int Id { get; set; }
    public int EventFolioId { get; set; }

    [Required] public string ChargeCategory { get; set; } = "VenueHire";
    // VenueHire, FoodAndBeverage, AudioVisual, Decor, AccommodationAllocation, MinimumGuarantee, ServiceCharge, Tax, Discount, Adjustment

    [Required] public string Description { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetAmount { get; set; }

    public bool IsVoided { get; set; } = false;
    public string VoidReason { get; set; } = string.Empty;
    public string VoidedBy { get; set; } = string.Empty;
    public DateTime? VoidedAt { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    public string PostedBy { get; set; } = "System";
}

public class EventDeposit
{
    public int Id { get; set; }
    public int EventMasterAccountId { get; set; }
    public int? EventFolioId { get; set; }

    public decimal Amount { get; set; }
    public string PaymentMethod { get; set; } = "BankTransfer"; // Cash, Card, UPI, BankTransfer
    public string TransactionReference { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    public string ReceivedBy { get; set; } = "Accounts";

    public string Status { get; set; } = "DepositReceived";
    // DepositReceived, AppliedToFinalSettlement, Refunded, Forfeited

    public string StatusReason { get; set; } = string.Empty;
    public DateTime? StatusChangedAt { get; set; }
    public string StatusChangedBy { get; set; } = string.Empty;

    public string IdempotencyKey { get; set; } = string.Empty;
}
