using System;
using System.Collections.Generic;

namespace Dotnetdashboard.ViewModels.Finance;

public class FinanceWorkspaceViewModel
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = "Sharann Luxury Palace & Resorts";
    public DateTime BusinessDate { get; set; } = DateTime.UtcNow.Date;
    public bool IsBusinessDateOpen { get; set; } = true;
    public string CurrentUserName { get; set; } = string.Empty;
    public string CurrentUserRole { get; set; } = string.Empty;
    public DateTime AsOf { get; set; } = DateTime.UtcNow;
    public string ActiveTab { get; set; } = "ledger";
    public string SearchQuery { get; set; } = string.Empty;
    public DateTime? FilterDate { get; set; }

    // Role Permissions
    public bool CanManageAdminFinance { get; set; } // Admin, Manager
    public bool CanRecordPayments { get; set; } // Admin, Manager, FrontDesk
    public bool CanVoidOrDiscount { get; set; } // Admin, Manager only
    public List<PaymentReviewItemViewModel> PaymentReviews { get; set; } = new();
    public List<ReservationPaymentReviewItemViewModel> ReservationPaymentReviews { get; set; } = new();
    public List<ReservationRefundHistoryItemViewModel> RecentReservationRefunds { get; set; } = new();
    public bool ReservationRefundsAvailable { get; set; }

    // Financial Pulse Strip (Strict Semantic Separation)
    // Accrual / Operational Revenue Posted Today (Non-voided FolioItems posted today)
    public decimal TodayRevenuePosted { get; set; }
    public decimal TodayRoomRevenue { get; set; }
    public decimal TodayFoodRevenue { get; set; }
    public decimal TodayOtherRevenue { get; set; }

    // Cash-Basis Collections / Settlements Today (Settled StayPayments today)
    public decimal TodayPaymentsCollected { get; set; }
    public decimal GatewayCapturedToday { get; set; }
    public decimal GatewayRefundedToday { get; set; }
    public decimal CashSettledToday { get; set; }
    public decimal CardSettledToday { get; set; }
    public decimal UpiSettledToday { get; set; }
    public decimal BankSettledToday { get; set; }

    // In-House Receivables (Authoritative sum of all active open folios)
    public decimal InHouseReceivables { get; set; }
    public int OpenFoliosCount { get; set; }
    public int TotalInHouseStaysCount { get; set; }

    // Supplier Procurement Summary (Accurately labeled, NOT outstanding payables!)
    public int RecordedSupplierInvoicesCount { get; set; }
    public decimal RecordedSupplierInvoicesTotal { get; set; }

    // Tab 1: In-House Guest Ledger
    public List<GuestLedgerItemViewModel> GuestLedger { get; set; } = new();

    // Tab 2: Cashiering & Tender Journal
    public List<CashieringJournalItemViewModel> CashieringJournal { get; set; } = new();
    public decimal JournalCashTotal { get; set; }
    public decimal JournalCardTotal { get; set; }
    public decimal JournalUpiTotal { get; set; }
    public decimal JournalBankTotal { get; set; }
    public decimal JournalGrandTotal { get; set; }

    // Tab 3: Corporate / City Ledger
    public List<CityLedgerAccountItemViewModel> CorporateAccounts { get; set; } = new();
    public List<CityLedgerInvoiceItemViewModel> CorporateInvoices { get; set; } = new();

    // Tab 4: Supplier Procurement Overview
    public List<SupplierInvoiceOverviewItemViewModel> RecentPurchases { get; set; } = new();

    // Tab 5: Night Audit Historical Snapshots (Safe Read-Only)
    public List<NightAuditSnapshotItemViewModel> NightAuditSnapshots { get; set; } = new();
    public int PreCloseDeparturesExceptionCount { get; set; }
    public int PreCloseBilledOrdersExceptionCount { get; set; }
}

public class PaymentReviewItemViewModel
{
    public int FoodOrderId { get; set; }
    public string ProviderOrderId { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
    public DateTime ReceivedAtUtc { get; set; }
}

public class ReservationPaymentReviewItemViewModel
{
    public int CaptureId { get; set; }
    public string ProviderOrderId { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CapturedAtUtc { get; set; }
    public decimal RefundedAmount { get; set; }
    public string? RefundId { get; set; }
    public string? RefundStatus { get; set; }
    public string? RefundReviewReason { get; set; }
}

public class ReservationRefundHistoryItemViewModel
{
    public string ProviderOrderId { get; set; } = string.Empty;
    public string ProviderRefundId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string RequestedBy { get; set; } = string.Empty;
    public DateTime RequestedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string RefundArn { get; set; } = string.Empty;
    public string ReviewReason { get; set; } = string.Empty;
}

public class GuestLedgerItemViewModel
{
    public int FolioId { get; set; }
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Nights => Math.Max(1, (CheckOutDate.Date - CheckInDate.Date).Days);
    public string Status { get; set; } = "Open";
    public decimal SubTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AdvancePaid { get; set; }
    public decimal PaymentsSum { get; set; }
    public decimal TotalPaid => AdvancePaid + PaymentsSum;
    public decimal OutstandingBalance { get; set; }
    public bool IsSettled => OutstandingBalance <= 0.01m;
    public bool HasInvoice { get; set; }
    public string? InvoiceNumber { get; set; }
}

public class CashieringJournalItemViewModel
{
    public int PaymentId { get; set; }
    public DateTime Timestamp { get; set; }
    public int CheckInId { get; set; }
    public int? FolioId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
}

public class CityLedgerAccountItemViewModel
{
    public int Id { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string RegistrationOrTaxId { get; set; } = string.Empty;
    public decimal CreditLimit { get; set; }
    public decimal CurrentOutstandingArBalance { get; set; }
    public decimal AvailableCredit => Math.Max(0m, CreditLimit - CurrentOutstandingArBalance);
    public int PaymentTermDays { get; set; }
    public string DueDatePolicy { get; set; } = "FromInvoiceDate";
    public string PrimaryContactName { get; set; } = string.Empty;
}

public class CityLedgerInvoiceItemViewModel
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public int? SourceFolioId { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal OutstandingBalance => TotalAmount - AmountPaid;
    public DateTime DueDate { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class SupplierInvoiceOverviewItemViewModel
{
    public int Id { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public string Supplier { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public decimal Total { get; set; }
    public int ItemCount { get; set; }
}

public class NightAuditSnapshotItemViewModel
{
    public int Id { get; set; }
    public DateTime BusinessDate { get; set; }
    public decimal TotalRoomRevenue { get; set; }
    public decimal TotalFoodRevenue { get; set; }
    public decimal TotalPaymentsCollected { get; set; }
    public decimal OccupancyPercent { get; set; }
    public decimal ADR { get; set; }
    public decimal RevPAR { get; set; }
    public DateTime ClosedAtUtc { get; set; }
    public string ClosedBy { get; set; } = string.Empty;
}

public class FolioDrawerViewModel
{
    public int FolioId { get; set; }
    public int CheckInId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Nights => Math.Max(1, (CheckOutDate.Date - CheckInDate.Date).Days);
    public string Status { get; set; } = "Open";
    public DateTime OpenedAt { get; set; }

    public decimal SubTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AdvancePaid { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal OutstandingBalance { get; set; }
    public bool IsSettled { get; set; }

    public bool HasInvoice { get; set; }
    public int? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }

    public bool CanRecordPayment { get; set; }
    public bool CanVoidOrDiscount { get; set; }

    public List<FolioDrawerItemViewModel> Items { get; set; } = new();
    public List<FolioDrawerPaymentViewModel> Payments { get; set; } = new();
}

public class FolioDrawerItemViewModel
{
    public int Id { get; set; }
    public DateTime PostedAt { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string PostedBy { get; set; } = string.Empty;
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }
    public DateTime? VoidedAt { get; set; }
    public string? VoidedBy { get; set; }
}

public class FolioDrawerPaymentViewModel
{
    public int Id { get; set; }
    public DateTime Timestamp { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
}

public class RecordPaymentRequest
{
    public int StayId { get; set; }
    public int FolioId { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "Cash";
    public string? Reference { get; set; }
    public string? IdempotencyKey { get; set; }
}

public class VoidChargeRequest
{
    public int FolioItemId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class ApplyDiscountRequest
{
    public int FolioId { get; set; }
    public decimal DiscountAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
}
