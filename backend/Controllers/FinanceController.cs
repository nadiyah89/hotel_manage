using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Domain.Security;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Corporate;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FrontDesk,Accounts,Finance,OrganizationAdmin,HotelManager")]
    public class FinanceController : Controller
    {
        private readonly ApplicationDbContext _db;
        private readonly BillingService _billingService;
        private readonly FolioLedgerService _folioLedgerService;
        private readonly InvoiceService _invoiceService;
        private readonly INightAuditService _nightAuditService;
        private readonly ICorporateAccountService _corporateAccountService;
        private readonly ICityLedgerService _cityLedgerService;
        private readonly HotelAuditService _auditService;
        private readonly ILogger<FinanceController> _logger;
        private readonly ITenantContext? _tenantContext;
        private readonly ReservationRefundService? _reservationRefunds;
        private readonly IDemoBookingLifecycle? _demo;

        public FinanceController(ApplicationDbContext? db = null, BillingService? billingService = null, FolioLedgerService? folioLedgerService = null, InvoiceService? invoiceService = null, INightAuditService? nightAuditService = null, ICorporateAccountService? corporateAccountService = null, ICityLedgerService? cityLedgerService = null, HotelAuditService? auditService = null, ILogger<FinanceController>? logger = null, ITenantContext? tenantContext = null, ReservationRefundService? reservationRefunds = null, IDemoBookingLifecycle? demo = null) { _db = db!; _billingService = billingService!; _folioLedgerService = folioLedgerService!; _invoiceService = invoiceService!; _nightAuditService = nightAuditService!; _corporateAccountService = corporateAccountService!; _cityLedgerService = cityLedgerService!; _auditService = auditService!; _logger = logger!; _tenantContext = tenantContext; _reservationRefunds = reservationRefunds; _demo = demo; }

        [HotelScopedEndpoint(HotelPermissions.FinanceRead, HotelEndpointTarget.CurrentProperty)]
        public async Task<IActionResult> Index(string tab = "ledger", DateTime? date = null, string? search = null)
        {
            if (_demo != null && await GetCurrentPropertyIdAsync() != 1) return NotFound();
            if (_demo != null) return View(DemoMvcMapper.ToFinanceWorkspace(_demo, User, tab, search));
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var isAdmin = User.IsInRole("Admin");
            var isManager = User.IsInRole("Manager");

            var canManageAdmin = isAdmin || isManager;
            var canRecordPayments = await HasPropertyPermissionAsync(HotelPermissions.PaymentRecord, currentPropertyId);
            var canVoidOrDiscount = isAdmin || isManager;

            // Restrict administrative tabs for FrontDesk staff
            if (!canManageAdmin && (tab == "corporate" || tab == "nightaudit" || tab == "supplier"))
            {
                tab = "ledger";
            }

            var bizDateEntity = await _nightAuditService.GetCurrentBusinessDateAsync();
            var currentBizDate = bizDateEntity.CurrentBusinessDate.Date;
            var selectedDate = date?.Date ?? currentBizDate;

            var startOfDate = currentBizDate;
            var endOfDate = currentBizDate.AddDays(1);

            // 1. Authoritative Accrual Revenue Posted Today (Non-voided FolioItems posted today)
            var todayFolioItems = await _db.FolioItems
                .AsNoTracking()
                .Where(i => !i.IsVoided &&
                            i.PostedAt >= startOfDate &&
                            i.PostedAt < endOfDate &&
                            _db.Folios.Any(f => f.Id == i.FolioId &&
                                                _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == currentPropertyId)))
                .ToListAsync();

            var todayRoomRevenue = todayFolioItems
                .Where(i => i.Type == FolioItemType.RoomCharge || i.Type == FolioItemType.ExtraGuest)
                .Sum(i => i.NetAmount);

            var todayFoodRevenue = todayFolioItems
                .Where(i => i.Type == FolioItemType.Food || i.Type == FolioItemType.RoomService)
                .Sum(i => i.NetAmount);

            var todayOtherRevenue = todayFolioItems
                .Where(i => i.Type != FolioItemType.RoomCharge &&
                            i.Type != FolioItemType.ExtraGuest &&
                            i.Type != FolioItemType.Food &&
                            i.Type != FolioItemType.RoomService &&
                            i.Type != FolioItemType.Tax)
                .Sum(i => i.NetAmount);

            var todayRevenuePosted = todayRoomRevenue + todayFoodRevenue + todayOtherRevenue;

            // 2. Authoritative Cash-Basis Collections / Settlements Today (Settled StayPayments today)
            var todayPayments = await _db.StayPayments
                .AsNoTracking()
                .Where(p => p.Status == PaymentStatus.Settled &&
                           _db.CheckIns.Any(s => s.Id == p.CheckInId && s.PropertyId == currentPropertyId) &&
                           (p.SettledAt.HasValue ? (p.SettledAt.Value >= startOfDate && p.SettledAt.Value < endOfDate) : (p.CreatedAt >= startOfDate && p.CreatedAt < endOfDate)))
                .ToListAsync();

            var cashSettledToday = todayPayments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);
            var cardSettledToday = todayPayments.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.Amount);
            var upiSettledToday = todayPayments.Where(p => p.Method == PaymentMethod.UPI).Sum(p => p.Amount);
            var bankSettledToday = todayPayments.Where(p => p.Method == PaymentMethod.BankTransfer).Sum(p => p.Amount);
            var reservationCapturesToday = await (
                from capture in _db.ReservationPaymentCaptures.AsNoTracking()
                join intent in _db.ReservationPaymentIntents.AsNoTracking()
                    on capture.PaymentIntentId equals intent.Id
                where intent.PropertyId == currentPropertyId &&
                      capture.CapturedAtUtc >= startOfDate && capture.CapturedAtUtc < endOfDate
                select capture.Amount).ToListAsync();
            var gatewayCapturedToday = reservationCapturesToday.Sum();
            var refundedToday = await _db.ReservationRefunds.AsNoTracking()
                .Where(r => r.PropertyId == currentPropertyId &&
                    r.Status == Dotnetdashboard.Domain.Reservations.ReservationRefund.Success &&
                    r.CompletedAtUtc >= startOfDate && r.CompletedAtUtc < endOfDate)
                .Select(r => r.Amount).ToListAsync();
            var gatewayRefundedToday = refundedToday.Sum();
            var todayPaymentsCollected = todayPayments.Sum(p => p.Amount) +
                gatewayCapturedToday - gatewayRefundedToday;

            // 3. Active In-House Stays and Authoritative Open Folios
            var departedCheckInIds = await _db.StayDepartures
                .AsNoTracking()
                .Select(d => d.CheckInId)
                .ToListAsync();

            var activeStays = await _db.CheckIns
                .AsNoTracking()
                .Where(s => s.PropertyId == currentPropertyId && !departedCheckInIds.Contains(s.Id))
                .ToListAsync();

            var openFolios = await _db.Folios
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .AsNoTracking()
                .Where(f => f.Status == FolioStatus.Open && _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == currentPropertyId))
                .ToListAsync();

            var folioByStayId = openFolios.ToDictionary(f => f.CheckInId);
            var rooms = await _db.Room.AsNoTracking().Where(r => r.PropertyId == currentPropertyId).ToDictionaryAsync(r => r.ID, r => r.Name);
            var activeInvoices = await _db.Invoices.AsNoTracking()
                .Where(i => _db.CheckIns.Any(s => s.Id == i.CheckInId && s.PropertyId == currentPropertyId))
                .ToDictionaryAsync(i => i.FolioId, i => i.InvoiceNumber);

            // Compute In-House Receivables across all active resident stays
            decimal inHouseReceivables = 0m;
            var ledgerItems = new List<GuestLedgerItemViewModel>();

            foreach (var stay in activeStays)
            {
                var roomName = rooms.TryGetValue(stay.RoomId, out var rName) ? rName : $"Room #{stay.RoomId}";
                folioByStayId.TryGetValue(stay.Id, out var folio);

                var folioId = folio?.Id ?? 0;
                var subTotal = folio?.SubTotal ?? stay.TotalAmount;
                var taxTotal = folio?.TaxTotal ?? 0m;
                var discountTotal = folio?.DiscountTotal ?? 0m;
                var grandTotal = folio?.GrandTotal ?? (stay.TotalAmount > 0 ? stay.TotalAmount : 0m);
                var advancePaid = folio?.AdvancePaid ?? stay.AdvancePaid;
                var paymentsSum = folio?.Payments
                    .Where(p => p.Status != PaymentStatus.Voided && p.Status != PaymentStatus.Refunded)
                    .Sum(p => p.Amount) ?? 0m;

                var outstanding = folio != null
                    ? folio.OutstandingBalance
                    : (grandTotal - advancePaid - paymentsSum);

                if (outstanding > 0m)
                {
                    inHouseReceivables += outstanding;
                }

                var hasInvoice = folio != null && activeInvoices.ContainsKey(folio.Id);
                var invoiceNum = hasInvoice ? activeInvoices[folio!.Id] : null;

                ledgerItems.Add(new GuestLedgerItemViewModel
                {
                    FolioId = folioId,
                    CheckInId = stay.Id,
                    RoomId = stay.RoomId,
                    RoomName = roomName,
                    GuestName = stay.GuestName,
                    MobileNo = stay.MobileNo,
                    CheckInDate = stay.CheckInDate,
                    CheckOutDate = stay.CheckOutDate,
                    Status = folio?.Status ?? "Open",
                    SubTotal = subTotal,
                    TaxTotal = taxTotal,
                    DiscountTotal = discountTotal,
                    GrandTotal = grandTotal,
                    AdvancePaid = advancePaid,
                    PaymentsSum = paymentsSum,
                    OutstandingBalance = outstanding,
                    HasInvoice = hasInvoice,
                    InvoiceNumber = invoiceNum
                });
            }

            // Apply search filtering on Guest Ledger
            if (!string.IsNullOrWhiteSpace(search))
            {
                var cleanSearch = search.Trim();
                ledgerItems = ledgerItems.Where(l =>
                    l.GuestName.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    l.RoomName.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    l.MobileNo.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase) ||
                    l.FolioId.ToString() == cleanSearch ||
                    (l.InvoiceNumber != null && l.InvoiceNumber.Contains(cleanSearch, StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }

            // 4. Cashiering & Tender Journal for Selected Date
            var journalStart = selectedDate;
            var journalEnd = selectedDate.AddDays(1);
            var journalQuery = await _db.StayPayments
                .AsNoTracking()
                .Where(p => _db.CheckIns.Any(s => s.Id == p.CheckInId && s.PropertyId == currentPropertyId) &&
                            (p.SettledAt.HasValue ? (p.SettledAt.Value >= journalStart && p.SettledAt.Value < journalEnd) : (p.CreatedAt >= journalStart && p.CreatedAt < journalEnd)))
                .OrderByDescending(p => p.SettledAt ?? p.CreatedAt)
                .ToListAsync();

            var checkInIdsInJournal = journalQuery.Select(p => p.CheckInId).Distinct().ToList();
            var staysInJournal = await _db.CheckIns
                .AsNoTracking()
                .Where(s => s.PropertyId == currentPropertyId && checkInIdsInJournal.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id);

            var journalItems = journalQuery.Select(p =>
            {
                var stay = staysInJournal.TryGetValue(p.CheckInId, out var s) ? s : null;
                var roomName = stay != null && rooms.TryGetValue(stay.RoomId, out var rn) ? rn : (stay != null ? $"Room #{stay.RoomId}" : "N/A");
                return new CashieringJournalItemViewModel
                {
                    PaymentId = p.Id,
                    Timestamp = p.SettledAt ?? p.CreatedAt,
                    CheckInId = p.CheckInId,
                    FolioId = p.FolioId,
                    GuestName = stay?.GuestName ?? "Guest",
                    RoomName = roomName,
                    Amount = p.Amount,
                    Method = p.Method,
                    Reference = p.Reference,
                    Status = p.Status,
                    RecordedBy = p.RecordedBy
                };
            }).ToList();

            var journalSettled = journalQuery.Where(p => p.Status == PaymentStatus.Settled).ToList();
            var journalCash = journalSettled.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);
            var journalCard = journalSettled.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.Amount);
            var journalUpi = journalSettled.Where(p => p.Method == PaymentMethod.UPI).Sum(p => p.Amount);
            var journalBank = journalSettled.Where(p => p.Method == PaymentMethod.BankTransfer).Sum(p => p.Amount);
            var journalGrand = journalSettled.Sum(p => p.Amount);

            // 5. Recorded Supplier Invoices Summary (Accurately labeled)
            var purchases = await _db.Purchases
                .Where(p => p.PropertyId == currentPropertyId)
                .Include(p => p.Items)
                .AsNoTracking()
                .OrderByDescending(p => p.InvoiceDate)
                .ToListAsync();

            var recordedSupplierCount = purchases.Count;
            var recordedSupplierTotal = purchases.Sum(p => p.Total);
            var recentPurchases = purchases.Take(8).Select(p => new SupplierInvoiceOverviewItemViewModel
            {
                Id = p.Id,
                InvoiceNo = p.InvoiceNo,
                Supplier = p.Supplier,
                InvoiceDate = p.InvoiceDate,
                Total = p.Total,
                ItemCount = p.Items.Count
            }).ToList();

            // 6. Corporate / City Ledger (Admin/Manager only)
            var corpAccounts = new List<CityLedgerAccountItemViewModel>();
            var corpInvoices = new List<CityLedgerInvoiceItemViewModel>();
            if (canManageAdmin)
            {
                var accounts = await _corporateAccountService.GetAllAccountsAsync(currentPropertyId);
                corpAccounts = accounts.Select(a => new CityLedgerAccountItemViewModel
                {
                    Id = a.Id,
                    CompanyName = a.CompanyName,
                    RegistrationOrTaxId = a.RegistrationOrTaxId,
                    CreditLimit = a.CreditLimit,
                    CurrentOutstandingArBalance = a.CurrentOutstandingArBalance,
                    PaymentTermDays = a.PaymentTermDays,
                    DueDatePolicy = a.DueDatePolicy,
                    PrimaryContactName = a.PrimaryContactName
                }).ToList();

                var invoices = await _cityLedgerService.GetOutstandingInvoicesAsync(propertyId: currentPropertyId);
                corpInvoices = invoices.Select(i => new CityLedgerInvoiceItemViewModel
                {
                    Id = i.Id,
                    InvoiceNumber = i.InvoiceNumber,
                    CompanyName = !string.IsNullOrWhiteSpace(i.CompanyName) ? i.CompanyName : "Corporate",
                    SourceFolioId = i.SourceFolioId,
                    TotalAmount = i.TotalAmount,
                    AmountPaid = i.AmountPaid,
                    DueDate = i.DueDate,
                    Status = i.Status
                }).ToList();
            }

            // 7. Night Audit Historical Snapshots (Safe Read-Only)
            var nightAuditSnapshots = new List<NightAuditSnapshotItemViewModel>();
            int preCloseDepartures = 0;
            if (canManageAdmin)
            {
                var snapshots = await _nightAuditService.GetHistoricalCloseSnapshotsAsync(20, currentPropertyId);
                nightAuditSnapshots = snapshots.Select(s => new NightAuditSnapshotItemViewModel
                {
                    Id = s.Id,
                    BusinessDate = s.BusinessDate,
                    TotalRoomRevenue = s.TotalRoomRevenue,
                    TotalFoodRevenue = s.TotalFoodRevenue,
                    TotalPaymentsCollected = s.TotalPaymentsCollected,
                    OccupancyPercent = s.OccupancyPercent,
                    ADR = s.ADR,
                    RevPAR = s.RevPAR,
                    ClosedAtUtc = s.ClosedAtUtc,
                    ClosedBy = s.ClosedByStaff
                }).ToList();

                var preCloseValidation = await _nightAuditService.ValidatePreCloseAuditAsync(currentPropertyId);
                preCloseDepartures = preCloseValidation.Exceptions.Count(e => e.Category == "OpenDepartures");
            }

            var paymentReviews = await (
                from inbox in _db.PaymentWebhookInbox.AsNoTracking()
                join order in _db.FoodOrders.AsNoTracking()
                    on inbox.OrderId equals order.CashfreeOrderId
                where inbox.ProcessingStatus == "ReviewRequired" && order.PropertyId == currentPropertyId
                orderby inbox.ReceivedAtUtc descending
                select new PaymentReviewItemViewModel
                {
                    FoodOrderId = order.Id,
                    ProviderOrderId = inbox.OrderId,
                    PaymentReference = inbox.PaymentReference,
                    ReceivedAtUtc = inbox.ReceivedAtUtc
                }).Take(10).ToListAsync();

            var reservationPaymentReviews = await (
                from capture in _db.ReservationPaymentCaptures.AsNoTracking()
                join intent in _db.ReservationPaymentIntents.AsNoTracking()
                    on capture.PaymentIntentId equals intent.Id
                where (capture.Status == Dotnetdashboard.Domain.Reservations.ReservationPaymentCapture.NeedsReview ||
                       capture.ReviewReason != "") &&
                      intent.PropertyId == currentPropertyId
                orderby capture.CapturedAtUtc descending
                select new ReservationPaymentReviewItemViewModel
                {
                    CaptureId = capture.Id,
                    ProviderOrderId = intent.ProviderOrderId,
                    PaymentReference = capture.ProviderPaymentId,
                    Amount = capture.Amount,
                    Reason = capture.ReviewReason,
                    CapturedAtUtc = capture.CapturedAtUtc
                }).Take(10).ToListAsync();

            var unresolvedReservationWebhooks = await (
                from inbox in _db.PaymentWebhookInbox.AsNoTracking()
                join intent in _db.ReservationPaymentIntents.AsNoTracking()
                    on inbox.OrderId equals intent.ProviderOrderId
                where inbox.ProcessingStatus == "ReviewRequired" && intent.PropertyId == currentPropertyId
                orderby inbox.ReceivedAtUtc descending
                select new ReservationPaymentReviewItemViewModel
                {
                    ProviderOrderId = inbox.OrderId,
                    PaymentReference = inbox.PaymentReference,
                    Amount = intent.Amount,
                    Reason = "Webhook details require verification before this payment can be applied.",
                    CapturedAtUtc = inbox.ReceivedAtUtc
                }).Take(10).ToListAsync();
            foreach (var webhook in unresolvedReservationWebhooks)
            {
                if (!reservationPaymentReviews.Any(item =>
                    item.ProviderOrderId == webhook.ProviderOrderId &&
                    item.PaymentReference == webhook.PaymentReference))
                    reservationPaymentReviews.Add(webhook);
            }
            var reviewCaptureIds = reservationPaymentReviews
                .Where(item => item.CaptureId > 0).Select(item => item.CaptureId).ToList();
            var reviewRefunds = await _db.ReservationRefunds.AsNoTracking()
                .Where(refund => refund.PropertyId == currentPropertyId &&
                    reviewCaptureIds.Contains(refund.CaptureId))
                .OrderByDescending(refund => refund.RequestedAtUtc)
                .ToListAsync();
            foreach (var item in reservationPaymentReviews.Where(item => item.CaptureId > 0))
            {
                var refunds = reviewRefunds.Where(refund => refund.CaptureId == item.CaptureId).ToList();
                item.RefundedAmount = refunds
                    .Where(refund => refund.Status == Dotnetdashboard.Domain.Reservations.ReservationRefund.Success)
                    .Sum(refund => refund.Amount);
                var currentRefund = refunds.FirstOrDefault(refund =>
                    refund.Status != Dotnetdashboard.Domain.Reservations.ReservationRefund.Success);
                item.RefundId = currentRefund?.Id;
                item.RefundStatus = currentRefund?.Status;
                item.RefundReviewReason = currentRefund?.ReviewReason;
            }
            var recentReservationRefunds = await _db.ReservationRefunds.AsNoTracking()
                .Where(refund => refund.PropertyId == currentPropertyId)
                .OrderByDescending(refund => refund.RequestedAtUtc)
                .Take(20)
                .Select(refund => new ReservationRefundHistoryItemViewModel
                {
                    ProviderOrderId = refund.ProviderOrderId,
                    ProviderRefundId = refund.ProviderRefundId,
                    Status = refund.Status,
                    Amount = refund.Amount,
                    RequestedBy = refund.RequestedBy,
                    RequestedAtUtc = refund.RequestedAtUtc,
                    CompletedAtUtc = refund.CompletedAtUtc,
                    RefundArn = refund.RefundArn,
                    ReviewReason = refund.ReviewReason
                })
                .ToListAsync();

            var vm = new FinanceWorkspaceViewModel
            {
                PropertyId = currentPropertyId,
                PropertyName = "Sharann Luxury Palace & Resorts",
                BusinessDate = currentBizDate,
                IsBusinessDateOpen = bizDateEntity.IsOpen,
                CurrentUserName = User.Identity?.Name ?? "Staff",
                CurrentUserRole = isAdmin ? "Administrator" : (isManager ? "Manager" : "Front Desk Cashier"),
                AsOf = DateTime.UtcNow,
                ActiveTab = tab,
                SearchQuery = search ?? "",
                FilterDate = selectedDate,

                CanManageAdminFinance = canManageAdmin,
                CanRecordPayments = canRecordPayments,
                CanVoidOrDiscount = canVoidOrDiscount,
                PaymentReviews = paymentReviews,
                ReservationPaymentReviews = reservationPaymentReviews,
                RecentReservationRefunds = recentReservationRefunds,
                ReservationRefundsAvailable = _reservationRefunds?.IsAvailable == true,

                TodayRevenuePosted = todayRevenuePosted,
                TodayRoomRevenue = todayRoomRevenue,
                TodayFoodRevenue = todayFoodRevenue,
                TodayOtherRevenue = todayOtherRevenue,

                TodayPaymentsCollected = todayPaymentsCollected,
                CashSettledToday = cashSettledToday,
                CardSettledToday = cardSettledToday,
                UpiSettledToday = upiSettledToday,
                BankSettledToday = bankSettledToday,
                GatewayCapturedToday = gatewayCapturedToday,
                GatewayRefundedToday = gatewayRefundedToday,

                InHouseReceivables = inHouseReceivables,
                OpenFoliosCount = openFolios.Count,
                TotalInHouseStaysCount = activeStays.Count,

                RecordedSupplierInvoicesCount = recordedSupplierCount,
                RecordedSupplierInvoicesTotal = recordedSupplierTotal,

                GuestLedger = ledgerItems,

                CashieringJournal = journalItems,
                JournalCashTotal = journalCash,
                JournalCardTotal = journalCard,
                JournalUpiTotal = journalUpi,
                JournalBankTotal = journalBank,
                JournalGrandTotal = journalGrand,

                CorporateAccounts = corpAccounts,
                CorporateInvoices = corpInvoices,
                RecentPurchases = recentPurchases,

                NightAuditSnapshots = nightAuditSnapshots,
                PreCloseDeparturesExceptionCount = preCloseDepartures
            };

            return View(vm);
        }

        [HttpGet]
        [HotelScopedEndpoint(HotelPermissions.FinanceRead, HotelEndpointTarget.Folio, "folioId", RequireCurrentProperty = true)]
        public async Task<IActionResult> FolioDrawer(int folioId)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            if (_demo != null)
            {
                if (currentPropertyId != 1) return NotFound();
                var record = FindDemoFolio(folioId);
                if (record == null) return NotFound("Demo folio not found.");
                ViewData["CanReprintInvoice"] = await HasPropertyPermissionAsync(HotelPermissions.InvoiceReprint, 1);
                ViewData["CanIssueInvoice"] = false;
                return PartialView("_FolioDrawer", DemoMvcMapper.ToFolioDrawer(_demo, record, await HasPropertyPermissionAsync(HotelPermissions.PaymentRecord, 1)));
            }
            var folio = await _db.Folios
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .FirstOrDefaultAsync(f => f.Id == folioId &&
                    _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == currentPropertyId));

            if (folio == null)
            {
                return NotFound("Folio not found.");
            }

            return await BuildFolioDrawerResultAsync(folio);
        }

        [HttpGet]
        [HotelScopedEndpoint(HotelPermissions.FinanceRead, HotelEndpointTarget.Stay, "stayId", RequireCurrentProperty = true)]
        public async Task<IActionResult> FolioDrawerByStay(int stayId)
        {
            if (_demo != null) return await FolioDrawer(stayId);
            var actor = User.Identity?.Name ?? "Staff";
            if (!await CanAccessStayAsync(stayId))
            {
                return NotFound();
            }
            var folio = await _folioLedgerService.GetOrCreateFolioForStayAsync(stayId, actor);
            return await BuildFolioDrawerResultAsync(folio);
        }

        private async Task<IActionResult> BuildFolioDrawerResultAsync(Folio folio)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var stay = await _db.CheckIns.FirstOrDefaultAsync(s => s.Id == folio.CheckInId && s.PropertyId == currentPropertyId);
            if (stay == null)
            {
                return NotFound();
            }
            var room = await _db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == currentPropertyId);
            var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.FolioId == folio.Id && i.CheckInId == stay.Id);

            var isAdmin = User.IsInRole("Admin");
            var isManager = User.IsInRole("Manager");

            var items = folio.Items
                .OrderBy(i => i.PostedAt)
                .Select(i => new FolioDrawerItemViewModel
                {
                    Id = i.Id,
                    PostedAt = i.PostedAt,
                    Type = i.Type,
                    Description = i.Description,
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                    TaxAmount = i.TaxAmount,
                    DiscountAmount = i.DiscountAmount,
                    NetAmount = i.NetAmount,
                    PostedBy = i.PostedBy,
                    IsVoided = i.IsVoided,
                    VoidReason = i.VoidReason,
                    VoidedAt = i.VoidedAt,
                    VoidedBy = i.VoidedBy
                }).ToList();

            var payments = folio.Payments
                .OrderByDescending(p => p.SettledAt ?? p.CreatedAt)
                .Select(p => new FolioDrawerPaymentViewModel
                {
                    Id = p.Id,
                    Timestamp = p.SettledAt ?? p.CreatedAt,
                    Amount = p.Amount,
                    Method = p.Method,
                    Reference = p.Reference,
                    Status = p.Status,
                    RecordedBy = p.RecordedBy
                }).ToList();

            var vm = new FolioDrawerViewModel
            {
                FolioId = folio.Id,
                CheckInId = folio.CheckInId,
                GuestName = folio.GuestName,
                RoomName = room?.Name ?? folio.RoomName,
                MobileNo = stay?.MobileNo ?? "",
                Email = stay?.Email ?? "",
                CheckInDate = stay?.CheckInDate ?? folio.OpenedAt,
                CheckOutDate = stay?.CheckOutDate ?? DateTime.UtcNow.AddDays(1),
                Status = folio.Status,
                OpenedAt = folio.OpenedAt,

                SubTotal = folio.SubTotal,
                TaxTotal = folio.TaxTotal,
                DiscountTotal = folio.DiscountTotal,
                GrandTotal = folio.GrandTotal,
                AdvancePaid = folio.AdvancePaid,
                TotalPaid = folio.TotalPaid,
                OutstandingBalance = folio.OutstandingBalance,
                IsSettled = folio.IsSettled,

                HasInvoice = invoice != null,
                InvoiceId = invoice?.Id,
                InvoiceNumber = invoice?.InvoiceNumber,

                CanRecordPayment = await HasPropertyPermissionAsync(HotelPermissions.PaymentRecord, currentPropertyId),
                CanVoidOrDiscount = isAdmin || isManager,

                Items = items,
                Payments = payments
            };

            ViewData["CanIssueInvoice"] = await HasPropertyPermissionAsync(HotelPermissions.InvoiceIssue, currentPropertyId);
            ViewData["CanReprintInvoice"] = await HasPropertyPermissionAsync(HotelPermissions.InvoiceReprint, currentPropertyId);
            return PartialView("_FolioDrawer", vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.RefundRequest, HotelEndpointTarget.ReservationCapture, "captureId", RequireCurrentProperty = true)]
        public async Task<IActionResult> RequestReservationRefund(
            int captureId, decimal amount, string reason)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_reservationRefunds == null) return StatusCode(503);
            var result = await _reservationRefunds.RequestAsync(
                captureId, await GetCurrentPropertyIdAsync(), amount, reason,
                User.Identity?.Name ?? "Staff");
            TempData[result.Error == null ? "SuccessMessage" : "ErrorMessage"] =
                result.Error ?? $"Refund request {result.Refund!.ProviderRefundId} is {result.Refund.Status}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.RefundRequest, HotelEndpointTarget.ReservationRefund, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> RetryReservationRefund(string id)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_reservationRefunds == null) return StatusCode(503);
            var result = await _reservationRefunds.SubmitAsync(id, await GetCurrentPropertyIdAsync());
            TempData[result.Error == null ? "SuccessMessage" : "ErrorMessage"] =
                result.Error ?? $"Refund status: {result.Refund!.Status}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,Finance,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.RefundReview, HotelEndpointTarget.ReservationRefund, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> RefreshReservationRefund(string id)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_reservationRefunds == null) return StatusCode(503);
            var result = await _reservationRefunds.RefreshAsync(id, await GetCurrentPropertyIdAsync());
            TempData[result.Error == null ? "SuccessMessage" : "ErrorMessage"] =
                result.Error ?? $"Refund status: {result.Refund!.Status}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> RecordPayment([FromForm] RecordPaymentRequest request)
        {
            if (_demo != null)
            {
                if (await GetCurrentPropertyIdAsync() != 1) return NotFound();
                if (request.FolioId > 0 && request.StayId > 0 && request.FolioId != request.StayId)
                    return BadRequest(new { success = false, message = "Stay and folio must identify the same demo record." });
                var record = FindDemoFolio(request.FolioId > 0 ? request.FolioId : request.StayId);
                if (record == null) return NotFound("Demo folio not found.");
                if (!PaymentMethod.IsValid(request.Method) || request.Amount <= 0 || request.Amount > 1000000m || decimal.Round(request.Amount, 2) != request.Amount ||
                    !DemoPaymentRequestKey.IsValid(request.IdempotencyKey) || (request.Method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(request.Reference)))
                    return BadRequest(new { success = false, message = "Use a valid tender, positive two-decimal demo amount and stable demo idempotency key. Non-cash simulations require a fictional reference." });
                try
                {
                    var updated = _demo.StaffOperation(DemoSessions.StaffProperty, record.Id, "payment", [], request.IdempotencyKey!, (long)(request.Amount * 100m), $"DEMO {request.Method} {request.Reference}".Trim());
                    return Json(new { success = true, message = "SIMULATED payment recorded — no money received.", newBalance = updated.Balance / 100m,
                        totalPaid = updated.Payments.Sum(p => p.Amount) / 100m, isSettled = updated.Balance == 0 });
                }
                catch (DemoFault ex) { return Conflict(new { success = false, message = ex.Message }); }
            }
            if (request.Amount <= 0)
            {
                return Json(new { success = false, message = "Payment amount must be greater than zero." });
            }

            if (!PaymentMethod.IsValid(request.Method))
            {
                return Json(new { success = false, message = "Invalid payment tender method." });
            }

            if (request.Method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(request.Reference))
            {
                return Json(new { success = false, message = "A transaction reference is strictly required for non-cash tenders." });
            }

            var actor = User.Identity?.Name ?? "Staff";
            if (!await CanAccessStayAsync(request.StayId))
            {
                return NotFound();
            }
            var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                ? Guid.NewGuid().ToString("N")
                : request.IdempotencyKey;

            var error = await _billingService.RecordPaymentAsync(
                request.StayId,
                request.Amount,
                request.Method,
                request.Reference,
                actor,
                idempotencyKey);

            if (error != null)
            {
                return Json(new { success = false, message = error });
            }

            var folio = await _db.Folios
                .Include(f => f.Payments)
                .Include(f => f.Items)
                .FirstOrDefaultAsync(f => f.CheckInId == request.StayId && f.Status == FolioStatus.Open);

            return Json(new
            {
                success = true,
                message = $"Payment of ₹{request.Amount:N2} via {request.Method} recorded successfully.",
                newBalance = folio?.OutstandingBalance ?? 0m,
                totalPaid = folio?.TotalPaid ?? 0m,
                isSettled = folio?.IsSettled ?? false
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> VoidCharge([FromForm] VoidChargeRequest request)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Json(new { success = false, message = "A reason is strictly mandatory to void a financial charge." });
            }

            var actor = User.Identity?.Name ?? "Staff";
            if (!await CanAccessFolioItemAsync(request.FolioItemId))
            {
                return NotFound();
            }
            var error = await _folioLedgerService.VoidChargeAsync(request.FolioItemId, request.Reason, actor);

            if (error != null)
            {
                return Json(new { success = false, message = error });
            }

            return Json(new { success = true, message = "Charge voided successfully." });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ApplyDiscount([FromForm] ApplyDiscountRequest request)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (request.DiscountAmount <= 0)
            {
                return Json(new { success = false, message = "Discount amount must be greater than zero." });
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Json(new { success = false, message = "A justification is mandatory to apply a discount." });
            }

            var actor = User.Identity?.Name ?? "Staff";
            try
            {
                if (!await CanAccessFolioAsync(request.FolioId))
                {
                    return NotFound();
                }
                await _folioLedgerService.ApplyDiscountAsync(request.FolioId, request.DiscountAmount, request.Reason, actor);
                return Json(new { success = true, message = $"Discount of ₹{request.DiscountAmount:N2} applied successfully." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [AcceptVerbs("GET", "POST")]
        [AutoValidateAntiforgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> PrintInvoice(int folioId)
        {
            if (_demo != null)
            {
                if (await GetCurrentPropertyIdAsync() != 1) return NotFound();
                var record = FindDemoFolio(folioId); if (record == null) return NotFound("Demo folio not found.");
                if (!HttpMethods.IsGet(Request.Method)) return DemoMvcSafety.Unavailable();
                return View(DemoMvcMapper.ToInvoice(_demo, record));
            }
            var actor = User.Identity?.Name ?? "Staff";
            try
            {
                if (!await CanAccessFolioAsync(folioId))
                {
                    return NotFound();
                }
                var invoice = await Dotnetdashboard.Application.Billing.InvoiceHttpWorkflow.ResolveAsync(Request.Method,
                    () => _invoiceService.GetIssuedInvoiceForFolioAsync(folioId),
                    () => _invoiceService.GenerateInvoiceForFolioAsync(folioId, actor));
                if (invoice == null) return NotFound("No invoice has been issued. Use Print GST Tax Invoice from the folio to issue it.");
                return View("PrintInvoice", invoice);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating tax invoice for Folio {FolioId}", folioId);
                TempData["ErrorMessage"] = $"Unable to generate tax invoice: {ex.Message}";
                return RedirectToAction(nameof(Index));
            }
        }

        private DemoBookingRecord? FindDemoFolio(int key)
        {
            var id = _demo!.ResolveBookingId(key);
            return id == null ? null : _demo.Reservations(DemoSessions.StaffProperty).SingleOrDefault(b => b.Id == id && b.Status is "Checked in" or "Checked out");
        }

        private async Task<bool> HasPropertyPermissionAsync(string permission, int propertyId)
        {
            if (_tenantContext == null) return false;
            var current = await _tenantContext.GetCurrentAsync(HttpContext.RequestAborted);
            if (current.PropertyId != propertyId) return false;
            return await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>().HasAsync(User, permission,
                HotelAuthorizationScope.Property(current.TenantId, propertyId), HttpContext.RequestAborted);
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            return _tenantContext == null ? throw new HotelScopeUnavailableException() : (await _tenantContext.GetCurrentAsync()).PropertyId;
        }

        private async Task<bool> CanAccessStayAsync(int stayId)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            return await _db.CheckIns.AsNoTracking().AnyAsync(s => s.Id == stayId && s.PropertyId == propertyId);
        }

        private async Task<bool> CanAccessFolioAsync(int folioId)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            return await _db.Folios.AsNoTracking().AnyAsync(f => f.Id == folioId &&
                _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId));
        }

        private async Task<bool> CanAccessFolioItemAsync(int folioItemId)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            return await _db.FolioItems.AsNoTracking().AnyAsync(i => i.Id == folioItemId &&
                _db.Folios.Any(f => f.Id == i.FolioId &&
                    _db.CheckIns.Any(s => s.Id == f.CheckInId && s.PropertyId == propertyId)));
        }
    }
}
