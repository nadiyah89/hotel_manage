using System.Collections.Generic;
using System.Linq;
using System.Collections.Frozen;

namespace Dotnetdashboard.Domain.Security
{
    /// <summary>
    /// Authoritative server-side permissions for luxury commercial hotel operations in SharannOS.
    /// Guardrail 19: Server-side enforced authorization policies.
    /// </summary>
    public static class HotelPermissions
    {
        public const string PlatformManage = "Platform.Manage";
        public const string OrganizationManage = "Organization.Manage";
        public const string StaffRead = "Staff.Read";
        public const string StaffManage = "Staff.Manage";
        public const string PropertyRead = "Property.Read";
        public const string PropertyConfigure = "Property.Configure";
        public const string RoomsRead = "Rooms.Read";
        public const string RoomsConfigure = "Rooms.Configure";
        public const string InventoryRead = "Inventory.Read";
        public const string ReservationsRead = "Reservations.Read";
        public const string ReservationsManage = "Reservations.Manage";
        public const string StaysManage = "Stays.Manage";
        public const string FinanceRead = "Finance.Read";
        public const string PaymentRecord = "Finance.Payment.Record";
        public const string ChargeVoid = "Finance.Charge.Void";
        public const string DiscountApply = "Finance.Discount.Apply";
        public const string InvoiceIssue = "Finance.Invoice.Issue";
        public const string InvoiceReprint = "Finance.Invoice.Reprint";
        public const string AmendmentRefundStart = "Reservations.Amendment.Refund.Start";
        public const string AmendmentRefundReview = "Reservations.Amendment.Refund.Review";
        public const string AmendmentApply = "Reservations.Amendment.Apply";
        public const string AmendmentDecline = "Reservations.Amendment.Decline";
        public const string BreakfastSeat = "Dining.Breakfast.SeatIncluded";
        public const string BreakfastComplimentary = "Dining.Breakfast.Complimentary";
        public const string BreakfastConfigure = "Dining.Breakfast.Configure";
        public const string MinibarPost = "Minibar.Charge.Post";
        public const string AttentionAcknowledge = "Attention.Acknowledge";
        public const string AttentionEscalate = "Attention.Escalate";
        public const string AttentionResolve = "Attention.Resolve";
        public const string SpaFolioPost = "Spa.Folio.Post";
        public const string TransportFolioPost = "Transport.Folio.Post";
        public const string ValetFolioPost = "Valet.Folio.Post";
        public const string DocumentReissue = "Documents.Capability.Reissue";
        public const string DocumentRevoke = "Documents.Capability.Revoke";
        public const string PurchasesManage = "Purchases.Manage";
        public const string RefundRequest = "Refund.Request";
        public const string RefundReview = "Refund.Review";
        public const string HousekeepingWork = "Housekeeping.Work";
        public const string HousekeepingInspect = "Housekeeping.Inspect";
        public const string MaintenanceWork = "Maintenance.Work";
        public const string MaintenanceApprove = "Maintenance.Approve";
        public const string LaundryWork = "Laundry.Work";
        public const string LaundryCatalogManage = "Laundry.Catalog.Manage";
        public const string SpaBook = "Spa.Book";
        public const string SpaWork = "Spa.Work";
        public const string SpaCancel = "Spa.Cancel";
        public const string SpaCatalogManage = "Spa.Catalog.Manage";
        public const string TransportWork = "Transport.Work";
        public const string ValetWork = "Valet.Work";
        public const string GuestServicesWork = "GuestServices.Work";
        public const string RecoveryAuthorize = "Recovery.Authorize";
        public const string ReportsOwnerRead = "Reports.Owner.Read";
        public const string ReportsPortfolioExport = "Reports.Portfolio.Export";
        public const string AutomationManage = "Automation.Manage";
        public const string DocumentsStaffRead = "Documents.Staff.Read";
        public const string NotificationsRead = "Notifications.Read";
        public const string AttentionRead = "Attention.Read";
        public const string DiningVenueManage = "Dining.Venue.Manage";
        public const string DiningMenuManage = "Dining.Menu.Manage";
        public const string DiningItemEdit = "Dining.Item.Edit";
        public const string DiningPriceEdit = "Dining.Price.Edit";
        public const string DiningItem86 = "Dining.Item.86";
        public const string DiningKdsUpdate = "Dining.Kds.Update";
        public const string DiningOrderCreate = "Dining.Order.Create";
        public const string DiningOrderDeliver = "Dining.Order.Deliver";
        public const string DiningBreakfastView = "Dining.Breakfast.View";
        public const string DiningBreakfastCharge = "Dining.Breakfast.Charge";

        // Wellness
        public const string SpaManage = "Spa.Manage";
        public const string SalonManage = "Salon.Manage";

        // Operations
        public const string ValetManage = "Valet.Manage";

        // Events & Banquets
        public const string EventsManage = "Events.Manage";
        public const string BanquetsManage = "Banquets.Manage";

        // Corporate & Accounts Receivable
        public const string CorporateAccountsManage = "CorporateAccounts.Manage";
        public const string CityLedgerView = "CityLedger.View";
        public const string CityLedgerTransfer = "CityLedger.Transfer";
        public const string CityLedgerPostPayment = "CityLedger.PostPayment";
        public const string CorporateCreditOverride = "CorporateCredit.Override";

        // Audit & Night Operations
        public const string NightAuditRun = "NightAudit.Run";
        public const string NightAuditOverride = "NightAudit.Override";

        public static readonly IReadOnlyList<string> All = Array.AsReadOnly(new[]
        {
            PlatformManage,
            OrganizationManage,
            StaffRead,
            StaffManage,
            PropertyRead,
            PropertyConfigure,
            RoomsRead,
            RoomsConfigure,
            InventoryRead,
            ReservationsRead,
            ReservationsManage,
            StaysManage,
            FinanceRead,
            PaymentRecord,
            ChargeVoid,
            DiscountApply,
            InvoiceIssue,
            InvoiceReprint,
            AmendmentRefundStart,
            AmendmentRefundReview,
            AmendmentApply,
            AmendmentDecline,
            BreakfastSeat,
            BreakfastComplimentary,
            BreakfastConfigure,
            MinibarPost,
            AttentionAcknowledge,
            AttentionEscalate,
            AttentionResolve,
            SpaFolioPost,
            TransportFolioPost,
            ValetFolioPost,
            DocumentReissue,
            DocumentRevoke,
            PurchasesManage,
            RefundRequest,
            RefundReview,
            HousekeepingWork,
            HousekeepingInspect,
            MaintenanceWork,
            MaintenanceApprove,
            LaundryWork,
            LaundryCatalogManage,
            SpaBook,
            SpaWork,
            SpaCancel,
            SpaCatalogManage,
            TransportWork,
            ValetWork,
            GuestServicesWork,
            RecoveryAuthorize,
            ReportsOwnerRead,
            ReportsPortfolioExport,
            AutomationManage,
            DocumentsStaffRead,
            NotificationsRead,
            AttentionRead,
            DiningVenueManage,
            DiningMenuManage,
            DiningItemEdit,
            DiningPriceEdit,
            DiningItem86,
            DiningKdsUpdate,
            DiningOrderCreate,
            DiningOrderDeliver,
            DiningBreakfastView,
            DiningBreakfastCharge,
            SpaManage,
            SalonManage,
            ValetManage,
            EventsManage,
            BanquetsManage,
            CorporateAccountsManage,
            CityLedgerView,
            CityLedgerTransfer,
            CityLedgerPostPayment,
            CorporateCreditOverride,
            NightAuditRun,
            NightAuditOverride
        });

        private static readonly IReadOnlySet<string> Known = All.ToFrozenSet(StringComparer.Ordinal);
        // New approved defaults cannot be broadened by pre-existing/dormant Identity claims.
        public static bool RequiresApprovedRole(string permission) => permission is
            PaymentRecord or ChargeVoid or DiscountApply or InvoiceIssue or InvoiceReprint or
            AmendmentRefundStart or AmendmentRefundReview or AmendmentApply or AmendmentDecline or
            BreakfastSeat or BreakfastComplimentary or BreakfastConfigure or MinibarPost or
            AttentionAcknowledge or AttentionEscalate or AttentionResolve or SpaFolioPost or
            TransportFolioPost or ValetFolioPost or DocumentReissue or DocumentRevoke;

        // Preserve tenant/property setup configuration without enabling operational actions there.
        public static bool AllowsSetup(string permission) => permission is OrganizationManage or PropertyRead or PropertyConfigure or StaffRead or StaffManage or RoomsRead or RoomsConfigure;

        public static bool IsOrganizationPermission(string permission) =>
            permission is OrganizationManage or ReportsPortfolioExport;

        public static bool AllowsOrganizationOrProperty(string permission) => permission is StaffRead or StaffManage;

        public static bool IsValid(string permission) =>
            permission is not null && Known.Contains(permission);
    }
}
