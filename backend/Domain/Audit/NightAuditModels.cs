using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Audit;

public class HotelBusinessDate
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public DateTime CurrentBusinessDate { get; set; } = DateTime.UtcNow.Date;
    public bool IsOpen { get; set; } = true;
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastClosedAt { get; set; }
    public string LastClosedBy { get; set; } = string.Empty;
}

public class NightAuditExceptionItem
{
    public string Category { get; set; } = string.Empty; 
    // OpenDepartures, UnsettledFolios, CashierImbalance, UnpostedRoomCharges, PaymentMismatch, ArTransferFailure, EventFolioException

    public string Description { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Severity { get; set; } = "Blocker"; // Warning, Blocker
}

public class NightAuditValidationResult
{
    public bool CanCloseWithoutOverride => Exceptions.All(e => e.Severity != "Blocker");
    public List<NightAuditExceptionItem> Exceptions { get; set; } = new();
    public int BlockerCount => Exceptions.Count(e => e.Severity == "Blocker");
    public int WarningCount => Exceptions.Count(e => e.Severity == "Warning");
}

public class BusinessDateCloseSnapshot
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public DateTime BusinessDate { get; set; }
    public DateTime ClosedAtUtc { get; set; } = DateTime.UtcNow;
    [Required] public string ClosedByStaff { get; set; } = string.Empty;

    public bool WasOverridden { get; set; } = false;
    public string OverrideApprover { get; set; } = string.Empty;
    public string OverrideReason { get; set; } = string.Empty;

    // Revenue Snapshot (Audited, Immutable)
    public decimal TotalRoomRevenue { get; set; }
    public decimal TotalFoodRevenue { get; set; }
    public decimal TotalSpaRevenue { get; set; }
    public decimal TotalOtherRevenue { get; set; }
    public decimal TotalGrossRevenue { get; set; }
    public decimal TotalTaxes { get; set; }

    // Settlement Snapshot
    public decimal TotalPaymentsCollected { get; set; }
    public decimal CashCollected { get; set; }
    public decimal CardCollected { get; set; }
    public decimal UpiCollected { get; set; }
    public decimal CityLedgerTransferred { get; set; }

    // Ledger Snapshot
    public decimal TotalLedgerBalanceOutstanding { get; set; }
    public decimal TotalArOutstanding { get; set; }

    // Statistical Snapshot
    public int TotalRoomsCount { get; set; }
    public int OccupiedRoomsCount { get; set; }
    public decimal OccupancyPercent { get; set; }
    public decimal ADR { get; set; }
    public decimal RevPAR { get; set; }

    public string ExceptionsSummaryJson { get; set; } = "[]";
    public bool IsImmutable { get; set; } = true;
}
