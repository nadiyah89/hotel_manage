using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,Accounts,OrganizationAdmin,HotelManager")]
    public class AccountsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly HotelAuditService? _auditService;
        private readonly INightAuditService? _nightAuditService;
        private readonly ITenantContext? _tenantContext;

        public AccountsController(
            ApplicationDbContext context,
            HotelAuditService? auditService = null,
            INightAuditService? nightAuditService = null,
            ITenantContext? tenantContext = null)
        {
            _context = context;
            _auditService = auditService;
            _nightAuditService = nightAuditService;
            _tenantContext = tenantContext;
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext == null) throw new HotelScopeUnavailableException();
            var current = await _tenantContext.GetCurrentAsync();
            return current.PropertyId;
        }

        private async Task<bool> CanAccessPropertyAsync(int propertyId)
        {
            if (_tenantContext == null) return true;
            return await _tenantContext.CanAccessPropertyAsync(propertyId);
        }

        [HotelRemainingAuthorization]
        public async Task<IActionResult> Purchase(DateTime? fromDate, DateTime? toDate, string? invoiceNo, string? purchaseInvoiceNo)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var query = _context.Purchases
                .Where(p => p.PropertyId == currentPropertyId)
                .Include(p => p.Items)
                .AsNoTracking()
                .AsQueryable();

            if (fromDate.HasValue)
            {
                query = query.Where(purchase => purchase.InvoiceDate >= fromDate.Value.Date);
            }

            if (toDate.HasValue)
            {
                var nextDate = toDate.Value.Date.AddDays(1);
                query = query.Where(purchase => purchase.InvoiceDate < nextDate);
            }

            if (!string.IsNullOrWhiteSpace(invoiceNo))
            {
                query = query.Where(purchase => purchase.InvoiceNo.Contains(invoiceNo.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(purchaseInvoiceNo))
            {
                query = query.Where(purchase => purchase.PurchaseInvoiceNo.Contains(purchaseInvoiceNo.Trim()));
            }

            DateTime defaultDate = DateTime.Today;
            if (_nightAuditService != null)
            {
                var bd = await _nightAuditService.GetCurrentBusinessDateAsync();
                defaultDate = bd.CurrentBusinessDate.Date;
            }

            ViewBag.FromDate = fromDate?.ToString("yyyy-MM-dd") ?? defaultDate.ToString("yyyy-MM-dd");
            ViewBag.ToDate = toDate?.ToString("yyyy-MM-dd") ?? defaultDate.ToString("yyyy-MM-dd");
            ViewBag.InvoiceNo = invoiceNo ?? string.Empty;
            ViewBag.PurchaseInvoiceNo = purchaseInvoiceNo ?? string.Empty;

            var purchases = await query
                .OrderByDescending(purchase => purchase.InvoiceDate)
                .ThenByDescending(purchase => purchase.Id)
                .ToListAsync();

            return View(purchases);
        }

        [HotelRemainingAuthorization]
        public async Task<IActionResult> Create()
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            DateTime bizDate = DateTime.Today;
            if (_nightAuditService != null)
            {
                var bd = await _nightAuditService.GetCurrentBusinessDateAsync();
                bizDate = bd.CurrentBusinessDate.Date;
            }

            return View(new Purchase
            {
                PropertyId = currentPropertyId,
                InvoiceNo = GenerateInvoiceNo(bizDate, currentPropertyId),
                InvoiceDate = bizDate,
                Items = new List<PurchaseItem> { new() }
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> Create(Purchase model)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            model.PropertyId = currentPropertyId;
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.PropertyId));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.PaymentStatus));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.AmountPaid));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.PaidAt));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.PaidBy));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.LastPaymentReference));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.CreatedBy));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.CreatedAt));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.SubTotal));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.TaxTotal));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.DiscountTotal));
            ModelState.Remove(nameof(Dotnetdashboard.Models.Purchase.Total));

            model.Items = model.Items
                .Where(item => !string.IsNullOrWhiteSpace(item.ItemName) && item.Quantity > 0)
                .ToList();

            for (var i = 0; i < model.Items.Count; i++)
            {
                ModelState.Remove($"Items[{i}].Id");
                ModelState.Remove($"Items[{i}].PurchaseId");
                ModelState.Remove($"Items[{i}].Purchase");
                ModelState.Remove($"Items[{i}].Amount");
            }

            if (!model.Items.Any())
            {
                ModelState.AddModelError(string.Empty, "Please add at least one purchase item.");
            }

            // Duplicate vendor invoice prevention per supplier within this property
            if (!string.IsNullOrWhiteSpace(model.PurchaseInvoiceNo) && !string.IsNullOrWhiteSpace(model.Supplier))
            {
                var cleanVendorInv = model.PurchaseInvoiceNo.Trim();
                var cleanSupplier = model.Supplier.Trim();
                var exists = await _context.Purchases.AnyAsync(p =>
                    p.PropertyId == currentPropertyId &&
                    p.Supplier.ToLower() == cleanSupplier.ToLower() &&
                    p.PurchaseInvoiceNo.ToLower() == cleanVendorInv.ToLower());

                if (exists)
                {
                    ModelState.AddModelError("PurchaseInvoiceNo", $"Vendor invoice #{cleanVendorInv} has already been registered for supplier '{cleanSupplier}'.");
                }
            }

            if (!ModelState.IsValid)
            {
                if (string.IsNullOrWhiteSpace(model.InvoiceNo))
                {
                    model.InvoiceNo = GenerateInvoiceNo(model.InvoiceDate, currentPropertyId);
                }

                if (!model.Items.Any())
                {
                    model.Items.Add(new PurchaseItem());
                }

                return View(model);
            }

            model.InvoiceNo = string.IsNullOrWhiteSpace(model.InvoiceNo) ? GenerateInvoiceNo(model.InvoiceDate, currentPropertyId) : model.InvoiceNo.Trim();
            model.Supplier = model.Supplier.Trim();
            model.PurchaseAccount = model.PurchaseAccount.Trim();
            var actor = User?.Identity?.Name ?? "System";
            model.CreatedBy = actor;
            model.CreatedAt = DateTime.UtcNow;

            foreach (var item in model.Items)
            {
                item.ItemName = item.ItemName.Trim();
                item.Amount = CalculateItemAmount(item);
            }

            model.SubTotal = model.Items.Sum(item => item.Quantity * item.Rate);
            model.DiscountTotal = model.Items.Sum(item => item.Discount);
            model.TaxTotal = model.Items.Sum(item => item.Tax);
            model.Total = model.Items.Sum(item => item.Amount) + model.OtherCharges;

            _context.Purchases.Add(model);
            await _context.SaveChangesAsync();

            if (_auditService != null)
            {
                await _auditService.LogAsync(
                    nameof(Purchase),
                    model.Id.ToString(),
                    HotelAuditActions.SupplierInvoiceCreated,
                    actor,
                    new
                    {
                        PropertyId = model.PropertyId,
                        InvoiceNo = model.InvoiceNo,
                        Supplier = model.Supplier,
                        Total = model.Total,
                        ItemCount = model.Items.Count
                    });
            }

            if (TempData != null)
            {
                TempData["SuccessMessage"] = "Purchase saved successfully.";
            }
            return RedirectToAction(nameof(Purchase));
        }

        [HttpGet]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> GetPurchaseItems(int id)
        {
            var purchase = await _context.Purchases
                .Include(p => p.Items)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id);

            if (purchase == null || !await CanAccessPropertyAsync(purchase.PropertyId))
            {
                return NotFound(new { message = "Purchase invoice not found." });
            }

            return Json(new
            {
                id = purchase.Id,
                propertyId = purchase.PropertyId,
                invoiceNo = purchase.InvoiceNo,
                supplier = purchase.Supplier,
                invoiceDate = purchase.InvoiceDate.ToString("yyyy-MM-dd"),
                subTotal = purchase.SubTotal,
                taxTotal = purchase.TaxTotal,
                discountTotal = purchase.DiscountTotal,
                otherCharges = purchase.OtherCharges,
                total = purchase.Total,
                items = purchase.Items.Select(i => new
                {
                    itemName = i.ItemName,
                    quantity = i.Quantity,
                    unit = i.Unit,
                    rate = i.Rate,
                    discount = i.Discount,
                    tax = i.Tax,
                    amount = i.Amount
                })
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> RecordSupplierPayment(int purchaseId, decimal amount, string paymentReference)
        {
            if (amount <= 0 || decimal.Round(amount, 2) != amount)
            {
                return Json(new { success = false, message = "Enter a positive supplier payment amount with up to two decimal places." });
            }

            if (string.IsNullOrWhiteSpace(paymentReference))
            {
                return Json(new { success = false, message = "Supplier payment reference is required." });
            }

            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var purchase = await _context.Purchases.FirstOrDefaultAsync(p =>
                p.Id == purchaseId && p.PropertyId == currentPropertyId);

            if (purchase == null)
            {
                return NotFound(new { message = "Purchase invoice not found." });
            }

            var cleanRef = paymentReference.Trim();
            if (string.Equals(purchase.LastPaymentReference, cleanRef, StringComparison.OrdinalIgnoreCase))
            {
                return Json(new
                {
                    success = true,
                    message = "Supplier payment was already recorded for this reference.",
                    amountPaid = purchase.AmountPaid,
                    outstanding = purchase.OutstandingBalance,
                    status = purchase.PaymentStatus
                });
            }

            if (amount > purchase.OutstandingBalance)
            {
                return Json(new { success = false, message = "Supplier payment exceeds outstanding payable balance." });
            }

            purchase.AmountPaid = decimal.Round(purchase.AmountPaid + amount, 2);
            purchase.LastPaymentReference = cleanRef;
            purchase.PaymentStatus = purchase.OutstandingBalance <= 0.01m ? "Paid" : "PartiallyPaid";
            if (purchase.PaymentStatus == "Paid")
            {
                purchase.PaidAt = DateTime.UtcNow;
                purchase.PaidBy = User?.Identity?.Name ?? "System";
            }

            var actor = User?.Identity?.Name ?? "System";
            if (_auditService != null)
            {
                await _auditService.LogAsync(
                    nameof(Purchase),
                    purchase.Id.ToString(),
                    "SupplierPaymentRecorded",
                    actor,
                    new
                    {
                        purchase.PropertyId,
                        purchase.InvoiceNo,
                        purchase.Supplier,
                        PaymentAmount = amount,
                        Reference = cleanRef,
                        purchase.AmountPaid,
                        purchase.OutstandingBalance,
                        purchase.PaymentStatus
                    });
            }

            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                message = $"Supplier payment of ₹{amount:N2} recorded successfully.",
                amountPaid = purchase.AmountPaid,
                outstanding = purchase.OutstandingBalance,
                status = purchase.PaymentStatus
            });
        }

        private string GenerateInvoiceNo(DateTime? date = null, int propertyId = 1)
        {
            var targetDate = date ?? DateTime.Today;
            var financialYear = targetDate.Month >= 4
                ? $"{targetDate:yyyy}-{targetDate.AddYears(1):yy}"
                : $"{targetDate.AddYears(-1):yyyy}-{targetDate:yy}";

            var nextNo = _context.Purchases.Count(p => p.PropertyId == propertyId) + 1;
            return $"PU / {nextNo:D4} / {financialYear}";
        }

        private static decimal CalculateItemAmount(PurchaseItem item)
        {
            var gross = item.Quantity * item.Rate;
            return gross - item.Discount + item.Tax;
        }
    }
}
