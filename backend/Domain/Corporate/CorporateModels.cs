using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Corporate;

public class CorporateAccount
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string CompanyName { get; set; } = string.Empty;
    public string RegistrationOrTaxId { get; set; } = string.Empty; // GSTIN / Tax ID

    public decimal CreditLimit { get; set; } = 500000m;
    public decimal CurrentOutstandingArBalance { get; set; } = 0m;

    public int PaymentTermDays { get; set; } = 30; // Configurable per account (not hardcoded)
    public string DueDatePolicy { get; set; } = "FromInvoiceDate"; // FromInvoiceDate, EndOfMonth

    public string AccountStatus { get; set; } = "Active"; // Active, Suspended, Review
    public string BillingAddress { get; set; } = string.Empty;

    public string PrimaryContactName { get; set; } = string.Empty;
    public string PrimaryContactEmail { get; set; } = string.Empty;
    public string PrimaryContactPhone { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CorporateContact
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int CorporateAccountId { get; set; }
    [Required] public string ContactName { get; set; } = string.Empty;
    public string Designation { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public bool IsPrimary { get; set; } = true;
}

public class CorporateContractedRate
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int CorporateAccountId { get; set; }
    [Required] public string RoomType { get; set; } = "Deluxe";
    public decimal ContractedNightlyRate { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string BlackoutDatesSummary { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Authoritative record linking a guest folio settlement to a corporate Accounts Receivable debit.
/// Ensures 100% two-sided traceability between the guest ledger and city ledger.
/// </summary>
public class CityLedgerTransferRecord
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    public int SourceFolioId { get; set; }
    public int StayId { get; set; }
    public string GuestName { get; set; } = string.Empty;

    public int CorporateAccountId { get; set; }
    public string CompanyName { get; set; } = string.Empty;

    public decimal TransferredAmount { get; set; }
    public DateTime TransferDate { get; set; } = DateTime.UtcNow;

    public string AuthorizedBy { get; set; } = string.Empty;
    public string AuthorizationReason { get; set; } = string.Empty;

    public bool WasCreditLimitOverridden { get; set; } = false;
    public string OverrideApprover { get; set; } = string.Empty;
    public string OverrideReason { get; set; } = string.Empty;

    public string ArInvoiceNumber { get; set; } = string.Empty;
    public string Status { get; set; } = "Transferred"; // Transferred, Reversed
    public string ReversalReason { get; set; } = string.Empty;
    public DateTime? ReversalTimestamp { get; set; }
    public string ReversalActor { get; set; } = string.Empty;

    public string IdempotencyKey { get; set; } = string.Empty;
}

public class CityLedgerInvoice
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int CorporateAccountId { get; set; }
    public string CompanyName { get; set; } = string.Empty;

    [Required] public string InvoiceNumber { get; set; } = string.Empty; // e.g. AR-yyMMdd-XXXX
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;
    public DateTime DueDate { get; set; }

    public decimal TotalAmount { get; set; }
    public decimal AmountPaid { get; set; } = 0m;
    public decimal OutstandingBalance => Math.Max(0, TotalAmount - AmountPaid);

    public string Status { get; set; } = "Unpaid"; // Unpaid, PartiallyPaid, Paid, Overdue
    public int? SourceFolioId { get; set; }
    public int? SourceTransferRecordId { get; set; }

    public DateTime? PaidAt { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public string GeneratedBy { get; set; } = "System";
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}
