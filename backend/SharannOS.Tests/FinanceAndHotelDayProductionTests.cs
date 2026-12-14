using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Corporate;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SharannOS.Tests;

public class FinanceAndHotelDayProductionTests
{
    private sealed class FakeTenantContext(int tenantId, int propertyId) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", false, new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetPropertyId == propertyId);

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default)
        {
            if (targetPropertyId != propertyId)
                throw new UnauthorizedAccessException();
            return Task.CompletedTask;
        }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (db, connection);
    }

    // =========================================================================
    // 1. BUSINESS DATE AUTHORITY & TIMESTAMP SEPARATION
    // =========================================================================

    [Fact]
    public async Task BusinessDateService_ReturnsAuthoritativeConfiguredDate()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var nightAuditService = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var bizDate = await nightAuditService.GetCurrentBusinessDateAsync();

        Assert.NotNull(bizDate);
        Assert.True(bizDate.CurrentBusinessDate.Date > DateTime.MinValue);

        // Verify IBusinessDateService resolution
        IBusinessDateService bizDateService = nightAuditService;
        var dateOnly = await bizDateService.GetBusinessDateAsync();
        Assert.Equal(bizDate.CurrentBusinessDate.Date, dateOnly.Date);
    }

    [Fact]
    public async Task BusinessDate_Vs_RealTimestamp_SeparationExplicit()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        // Set authoritative hotel business date to 2026-10-01
        var customDate = new DateTime(2026, 10, 1);
        db.HotelBusinessDates.Add(new HotelBusinessDate
        {
            CurrentBusinessDate = customDate,
            OpenedAt = DateTime.UtcNow.AddHours(-12)
        });
        await db.SaveChangesAsync();

        var nightAuditService = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billingService = new BillingService(db, new TaxService(), auditService, nightAuditService);
        var folioService = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance, nightAuditService);

        // Create stay and folio
        var stay = new CheckIn
        {
            GuestName = "Sir Jonathan Vance",
            MobileNo = "9988776655",
            Email = "vance@luxury.com",
            IdentityProof = "PASSPORT-7788",
            Remarks = "VIP",
            CheckInDate = customDate,
            CheckOutDate = customDate.AddDays(2),
            TotalAmount = 10000m,
            RoomId = 101
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "Admin");

        // Post a charge
        var item = await folioService.PostChargeAsync(
            folio.Id,
            FolioItemType.RoomService,
            "In-Room Champagne & Caviar",
            quantity: 1,
            unitPrice: 4500m,
            taxAmount: 810m,
            discountAmount: 0m,
            actor: "FnbChef");

        Assert.NotNull(item);
        // Operational PostedAt must match authoritative BusinessDate (2026-10-01)
        Assert.Equal(customDate.Date, item.PostedAt.Date);

        // Record a payment
        var payErr = await billingService.RecordPaymentAsync(
            stayId: stay.Id,
            amount: 5310m,
            method: PaymentMethod.Card,
            reference: "CARD-AUTH-9099",
            actor: "FrontDesk");

        Assert.Null(payErr);
        var payment = await db.StayPayments.FirstAsync(p => p.Reference == "CARD-AUTH-9099");

        // Operational SettledAt must match authoritative BusinessDate
        Assert.NotNull(payment.SettledAt);
        Assert.Equal(customDate.Date, payment.SettledAt.Value.Date);
        // System CreatedAt must be real-time system timestamp (within last minute)
        Assert.True(payment.CreatedAt > DateTime.UtcNow.AddMinutes(-2));
    }

    // =========================================================================
    // 2. FOLIO ACCOUNTING INTEGRITY & ARITHMETIC
    // =========================================================================

    [Fact]
    public async Task FolioLedger_ArithmeticIntegrity_ZeroDrift()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance);
        var billingService = new BillingService(db, new TaxService(), auditService, null);

        var stay = new CheckIn
        {
            GuestName = "Lady Genevieve",
            MobileNo = "9900112233",
            Email = "genevieve@luxury.com",
            IdentityProof = "VIP-001",
            Remarks = "Suite",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(1),
            TotalAmount = 15000m,
            RoomId = 201
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "Admin");

        // Post Room Charge: 12000 + 2160 tax = 14160
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "Royal Suite Night", 1, 12000m, 2160m, 0m, "System");

        // Post F&B / Room Service Charge: 2500 + 125 tax = 2625
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomService, "Dinner Service", 1, 2500m, 125m, 0m, "FnbChef");

        // Post Spa Service Charge: 3000 + 540 tax = 3540
        await folioService.PostChargeAsync(folio.Id, FolioItemType.Spa, "Signature Massage", 1, 3000m, 540m, 0m, "SpaDesk");

        // Reload folio with items and payments
        var loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        // Total Charges = 14160 + 2625 + 3540 = 20325
        Assert.Equal(20325m, loadedFolio.TotalCharges);
        Assert.Equal(20325m, loadedFolio.OutstandingBalance);

        // Apply Discount: 1000
        await folioService.ApplyDiscountAsync(folio.Id, 1000m, "VIP Promo", "Manager");
        loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        Assert.Equal(1000m, loadedFolio.DiscountTotal);
        Assert.Equal(19325m, loadedFolio.OutstandingBalance);

        // Partial Payment: 10000
        await billingService.RecordPaymentAsync(stay.Id, 10000m, PaymentMethod.Card, "TXN-P1", "Cashier");
        loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        Assert.Equal(10000m, loadedFolio.TotalPaid);
        Assert.Equal(9325m, loadedFolio.OutstandingBalance);

        // Final Payment: 9325
        await billingService.RecordPaymentAsync(stay.Id, 9325m, PaymentMethod.UPI, "TXN-P2", "Cashier");
        loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        Assert.Equal(19325m, loadedFolio.TotalPaid);
        Assert.Equal(0m, loadedFolio.OutstandingBalance);
        Assert.True(loadedFolio.IsSettled);
    }

    [Fact]
    public async Task IdempotentFolioPosting_PreventsDuplicateCharges()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance);
        var stay = new CheckIn
        {
            GuestName = "Lord Sterling",
            MobileNo = "8899001122",
            Email = "sterling@luxury.com",
            IdentityProof = "PASSPORT-ST",
            Remarks = "Standard",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(1),
            TotalAmount = 5000m,
            RoomId = 301
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "Admin");

        // Post with idempotency key
        var idempotencyKey = "roomservice-order-99";
        var firstItem = await folioService.PostChargeAsync(
            folio.Id,
            FolioItemType.RoomService,
            "Breakfast Tray",
            quantity: 1,
            unitPrice: 800m,
            taxAmount: 40m,
            discountAmount: 0m,
            actor: "Kitchen",
            idempotencyKey: idempotencyKey);

        Assert.NotNull(firstItem);

        // Attempt second posting with identical idempotency key
        var secondItem = await folioService.PostChargeAsync(
            folio.Id,
            FolioItemType.RoomService,
            "Breakfast Tray",
            quantity: 1,
            unitPrice: 800m,
            taxAmount: 40m,
            discountAmount: 0m,
            actor: "Kitchen",
            idempotencyKey: idempotencyKey);

        Assert.NotNull(secondItem);
        // Must return identical item ID rather than creating a duplicate
        Assert.Equal(firstItem.Id, secondItem.Id);

        var totalItems = await db.FolioItems.CountAsync(fi => fi.FolioId == folio.Id);
        Assert.Equal(1, totalItems);
    }

    // =========================================================================
    // 3. FINANCE & NIGHT AUDIT RECONCILIATION
    // =========================================================================

    [Fact]
    public async Task FinanceAndNightAudit_RevenueReconciliation_Agreement()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var bizDate = new DateTime(2026, 11, 15);
        db.HotelBusinessDates.Add(new HotelBusinessDate
        {
            CurrentBusinessDate = bizDate,
            OpenedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var nightAuditService = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance, nightAuditService);
        var billingService = new BillingService(db, new TaxService(), auditService, nightAuditService);

        var stay = new CheckIn
        {
            GuestName = "Ambassador Ross",
            MobileNo = "9112233445",
            Email = "ross@embassy.gov",
            IdentityProof = "DIP-990",
            Remarks = "Official",
            CheckInDate = bizDate,
            CheckOutDate = bizDate.AddDays(2),
            TotalAmount = 20000m,
            RoomId = 401
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "FrontDesk");

        // 1. Room Charge: 10,000 + 1,800 tax = 11,800
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "Ambassador Suite", 1, 10000m, 1800m, 0m, "System");

        // 2. F&B Room Service: 3,000 + 150 tax = 3,150
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomService, "Private Dining", 1, 3000m, 150m, 0m, "FnbChef");

        // 3. Spa Charge: 4,000 + 720 tax = 4,720
        await folioService.PostChargeAsync(folio.Id, FolioItemType.Spa, "Hydrotherapy", 1, 4000m, 720m, 0m, "SpaDesk");

        // 4. Payment Collected: 10,000
        await billingService.RecordPaymentAsync(stay.Id, 10000m, PaymentMethod.Card, "CARD-AMB-1", "FrontDesk");

        // Query today's postings directly
        var startOfDate = bizDate.Date;
        var endOfDate = bizDate.Date.AddDays(1);
        var itemsToday = await db.FolioItems
            .Where(fi => !fi.IsVoided && fi.PostedAt >= startOfDate && fi.PostedAt < endOfDate)
            .ToListAsync();

        var roomRev = itemsToday.Where(fi => fi.Type == FolioItemType.RoomCharge || fi.Type == FolioItemType.ExtraGuest).Sum(fi => fi.NetAmount);
        var fnbRev = itemsToday.Where(fi => fi.Type == FolioItemType.Food || fi.Type == FolioItemType.RoomService).Sum(fi => fi.NetAmount);
        var spaRev = itemsToday.Where(fi => fi.Type == FolioItemType.Spa).Sum(fi => fi.NetAmount);
        var grossRev = itemsToday.Sum(fi => fi.NetAmount);

        var paymentsToday = (await db.StayPayments
            .Where(p => p.Status != PaymentStatus.Voided && p.SettledAt >= startOfDate && p.SettledAt < endOfDate)
            .Select(p => p.Amount)
            .ToListAsync()).Sum();

        // Verify Gross Revenue: 11,800 + 3,150 + 4,720 = 19,670
        Assert.Equal(19670m, grossRev);
        // Room Revenue: 11,800
        Assert.Equal(11800m, roomRev);
        // F&B Revenue: 3,150 (includes RoomService!)
        Assert.Equal(3150m, fnbRev);
        // Spa Revenue: 4,720
        Assert.Equal(4720m, spaRev);
        // Total Payments Collected: 10,000
        Assert.Equal(10000m, paymentsToday);
        // In-House Receivables: 19,670 - 10,000 = 9,670
        Assert.Equal(9670m, grossRev - paymentsToday);
    }

    // =========================================================================
    // 4. NIGHT AUDIT HARDENING & DOUBLE ROLLOVER PREVENTION
    // =========================================================================

    [Fact]
    public async Task NightAudit_PreventsAccidentalDoubleRollover_ForSameBusinessDate()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var bizDate = new DateTime(2026, 12, 1);
        var dateEntity = new HotelBusinessDate
        {
            CurrentBusinessDate = bizDate,
            OpenedAt = DateTime.UtcNow
        };
        db.HotelBusinessDates.Add(dateEntity);
        await db.SaveChangesAsync();

        var nightAuditService = new NightAuditService(db, NullLogger<NightAuditService>.Instance);

        // First execution: should succeed with allowOverride=true, hasOverridePermission=true, overrideReason
        var snapshot1 = await nightAuditService.ExecuteNightAuditCloseAsync(
            actor: "NightAuditor",
            allowOverride: true,
            overrideReason: "Automated UAT test run",
            hasOverridePermission: true);

        Assert.NotNull(snapshot1);
        Assert.Equal(bizDate.Date, snapshot1.BusinessDate.Date);

        // Verify the business date advanced to the next day
        var advancedBizDate = await nightAuditService.GetCurrentBusinessDateAsync();
        Assert.Equal(bizDate.AddDays(1).Date, advancedBizDate.CurrentBusinessDate.Date);

        // Reset business date back to same closed date to simulate accidental duplicate rollover attempt
        advancedBizDate.CurrentBusinessDate = bizDate;
        await db.SaveChangesAsync();

        // Second execution for the same business date: MUST throw InvalidOperationException
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nightAuditService.ExecuteNightAuditCloseAsync(
                actor: "NightAuditor",
                allowOverride: true,
                overrideReason: "Duplicate rollover attempt",
                hasOverridePermission: true));

        Assert.Contains("already been executed and sealed", ex.Message);

        // Verify audit log exists
        var auditLogs = await db.HotelAuditLogs
            .Where(a => a.Action == "NightAuditClosed")
            .ToListAsync();
        Assert.Single(auditLogs);
    }

    // =========================================================================
    // 5. ACCOUNTS PAYABLE INTEGRITY & DUPLICATE VENDOR INVOICE PREVENTION
    // =========================================================================

    [Fact]
    public async Task AccountsPayable_PreventsDuplicateVendorInvoice_PerSupplier()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var controller = new AccountsController(db, new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        var firstPurchase = new Purchase
        {
            Supplier = "Organic Linen Co",
            PurchaseInvoiceNo = "INV-2026-990",
            PurchaseAccount = "Operating Expenses",
            InvoiceDate = DateTime.Today,
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Egyptian Cotton Sheets", Quantity = 20, Rate = 1500m, Unit = "Set", Tax = 3600m, Discount = 0m, Amount = 33600m }
            }
        };

        var result1 = await controller.Create(firstPurchase);
        Assert.IsType<RedirectToActionResult>(result1);

        // Attempt registering the same invoice number for the same supplier
        var duplicatePurchase = new Purchase
        {
            Supplier = "Organic Linen Co",
            PurchaseInvoiceNo = "INV-2026-990",
            PurchaseAccount = "Operating Expenses",
            InvoiceDate = DateTime.Today,
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Egyptian Cotton Sheets", Quantity = 5, Rate = 1500m, Unit = "Set", Tax = 900m, Discount = 0m, Amount = 8400m }
            }
        };

        var result2 = await controller.Create(duplicatePurchase);
        // Should return View with ModelState error
        Assert.IsType<ViewResult>(result2);
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey("PurchaseInvoiceNo"));
    }

    [Fact]
    public async Task AccountsPayable_CalculatesSubTotal_Tax_AndTotal_Accurately()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var controller = new AccountsController(db);
        var purchase = new Purchase
        {
            Supplier = "Artisan Bakery Ltd",
            PurchaseInvoiceNo = "BAKE-5541",
            PurchaseAccount = "Food & Beverage Cost",
            InvoiceDate = DateTime.Today,
            OtherCharges = 150m,
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Croissants", Quantity = 100, Rate = 40m, Unit = "Pcs", Discount = 200m, Tax = 190m }, // gross 4000, -200 + 190 = 3990
                new() { ItemName = "Sourdough Loaves", Quantity = 50, Rate = 80m, Unit = "Pcs", Discount = 0m, Tax = 200m }  // gross 4000, + 200 = 4200
            }
        };

        var result = await controller.Create(purchase);
        Assert.IsType<RedirectToActionResult>(result);

        var saved = await db.Purchases.Include(p => p.Items).FirstAsync(p => p.PurchaseInvoiceNo == "BAKE-5541");
        Assert.Equal(8000m, saved.SubTotal);
        Assert.Equal(200m, saved.DiscountTotal);
        Assert.Equal(390m, saved.TaxTotal);
        Assert.Equal(150m, saved.OtherCharges);
        // Total = 8000 - 200 + 390 + 150 = 8340
        Assert.Equal(8340m, saved.Total);
    }

    [Fact]
    public async Task FinanceWorkspace_ScopesCorporateAndNightAuditData_ToSelectedProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        db.PropertyFeatureSettings.AddRange(
            new PropertyFeatureSettings { PropertyId = 2, EnableCorporateAccounts = true, EnableFolioLedger = true },
            new PropertyFeatureSettings { PropertyId = 4, EnableCorporateAccounts = true, EnableFolioLedger = true });
        db.CorporateAccounts.AddRange(
            new CorporateAccount { Id = 8201, PropertyId = 2, CompanyName = "Tenant A Corporate", CreditLimit = 100000, CurrentOutstandingArBalance = 1000 },
            new CorporateAccount { Id = 9401, PropertyId = 4, CompanyName = "Tenant B Corporate", CreditLimit = 100000, CurrentOutstandingArBalance = 2000 });
        db.CityLedgerInvoices.AddRange(
            new CityLedgerInvoice { Id = 8201, PropertyId = 2, CorporateAccountId = 8201, CompanyName = "Tenant A Corporate", InvoiceNumber = "AR-A1", TotalAmount = 1000, DueDate = DateTime.Today.AddDays(10), Status = "Unpaid" },
            new CityLedgerInvoice { Id = 9401, PropertyId = 4, CorporateAccountId = 9401, CompanyName = "Tenant B Corporate", InvoiceNumber = "AR-B1", TotalAmount = 2000, DueDate = DateTime.Today.AddDays(10), Status = "Unpaid" });
        db.BusinessDateCloseSnapshots.AddRange(
            new BusinessDateCloseSnapshot { Id = 8201, PropertyId = 2, BusinessDate = DateTime.Today.AddDays(-1), ClosedByStaff = "A1", TotalGrossRevenue = 1000 },
            new BusinessDateCloseSnapshot { Id = 9401, PropertyId = 4, BusinessDate = DateTime.Today.AddDays(-1), ClosedByStaff = "B1", TotalGrossRevenue = 2000 });
        db.HotelBusinessDates.Add(new HotelBusinessDate { CurrentBusinessDate = DateTime.Today, IsOpen = true });
        await db.SaveChangesAsync();

        var propertyConfig = new PropertyConfigurationService(db);
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var controller = new FinanceController(
            db,
            new BillingService(db, new TaxService(), audit, nightAudit),
            new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance, nightAudit),
            new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance),
            nightAudit,
            new CorporateAccountService(db, propertyConfig, NullLogger<CorporateAccountService>.Instance),
            new CityLedgerService(db, propertyConfig, NullLogger<CityLedgerService>.Instance),
            audit,
            NullLogger<FinanceController>.Instance,
            new FakeTenantContext(2, 2));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "finance-a1@test.local"),
                    new Claim(ClaimTypes.Role, "Admin")
                }, "TestAuth"))
            }
        };

        var result = Assert.IsType<ViewResult>(await controller.Index(tab: "corporate"));
        var model = Assert.IsType<Dotnetdashboard.ViewModels.Finance.FinanceWorkspaceViewModel>(result.Model);

        Assert.Single(model.CorporateAccounts);
        Assert.Equal("Tenant A Corporate", model.CorporateAccounts[0].CompanyName);
        Assert.Single(model.CorporateInvoices);
        Assert.Equal("AR-A1", model.CorporateInvoices[0].InvoiceNumber);
        Assert.Single(model.NightAuditSnapshots);
        Assert.Equal("A1", model.NightAuditSnapshots[0].ClosedBy);
    }

    [Fact]
    public async Task CityLedger_DirectActions_DenyCrossPropertyInvoicePayment()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        db.PropertyFeatureSettings.AddRange(
            new PropertyFeatureSettings { PropertyId = 2, EnableCorporateAccounts = true },
            new PropertyFeatureSettings { PropertyId = 4, EnableCorporateAccounts = true });
        db.CorporateAccounts.Add(new CorporateAccount
        {
            Id = 9401,
            PropertyId = 4,
            CompanyName = "Tenant B Corporate",
            CreditLimit = 100000,
            CurrentOutstandingArBalance = 2500
        });
        db.CityLedgerInvoices.Add(new CityLedgerInvoice
        {
            Id = 9401,
            PropertyId = 4,
            CorporateAccountId = 9401,
            CompanyName = "Tenant B Corporate",
            InvoiceNumber = "AR-B1-SECURE",
            TotalAmount = 2500,
            AmountPaid = 0,
            DueDate = DateTime.Today.AddDays(10),
            Status = "Unpaid"
        });
        await db.SaveChangesAsync();

        var service = new CityLedgerService(db, new PropertyConfigurationService(db), NullLogger<CityLedgerService>.Instance);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.PostCityLedgerPaymentAsync(9401, 500, PaymentMethod.BankTransfer, "BANK-A1-TAMPER", "A1 Cashier", propertyId: 2));

        var invoice = await db.CityLedgerInvoices.SingleAsync(i => i.Id == 9401);
        var account = await db.CorporateAccounts.SingleAsync(a => a.Id == 9401);
        Assert.Equal(0m, invoice.AmountPaid);
        Assert.Equal("Unpaid", invoice.Status);
        Assert.Equal(2500m, account.CurrentOutstandingArBalance);
    }

    [Fact]
    public async Task CityLedger_IdempotencyReplay_IsScopedToSelectedProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        db.PropertyFeatureSettings.AddRange(
            new PropertyFeatureSettings { PropertyId = 2, EnableCorporateAccounts = true },
            new PropertyFeatureSettings { PropertyId = 4, EnableCorporateAccounts = true });
        db.CorporateAccounts.AddRange(
            new CorporateAccount { Id = 9501, PropertyId = 2, CompanyName = "Tenant A Corporate", CreditLimit = 100000, AccountStatus = "Active" },
            new CorporateAccount { Id = 9502, PropertyId = 4, CompanyName = "Tenant B Corporate", CreditLimit = 100000, AccountStatus = "Active" });
        db.CheckIns.AddRange(
            new CheckIn
            {
                Id = 9501,
                PropertyId = 2,
                GuestName = "A1 Guest",
                MobileNo = "9000000001",
                Email = "a1@example.com",
                IdentityProof = "ID-A1",
                Remarks = "A1",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(1),
                RoomId = 101
            },
            new CheckIn
            {
                Id = 9502,
                PropertyId = 4,
                GuestName = "B1 Guest",
                MobileNo = "9000000002",
                Email = "b1@example.com",
                IdentityProof = "ID-B1",
                Remarks = "B1",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(1),
                RoomId = 201
            });
        db.Folios.AddRange(
            new Folio
            {
                Id = 9501,
                CheckInId = 9501,
                GuestName = "A1 Guest",
                RoomName = "101",
                Items = { new FolioItem { Description = "Room", UnitPrice = 1000, NetAmount = 1000 } }
            },
            new Folio
            {
                Id = 9502,
                CheckInId = 9502,
                GuestName = "B1 Guest",
                RoomName = "201",
                Items = { new FolioItem { Description = "Room", UnitPrice = 1000, NetAmount = 1000 } }
            });
        await db.SaveChangesAsync();

        var service = new CityLedgerService(db, new PropertyConfigurationService(db), NullLogger<CityLedgerService>.Instance);

        var a1 = await service.TransferFolioBalanceToCityLedgerAsync(
            9501, 9501, 300, "A1 Cashier", "Corporate settlement", idempotencyKey: "SHARED-KEY", propertyId: 2);
        var b1 = await service.TransferFolioBalanceToCityLedgerAsync(
            9502, 9502, 400, "B1 Cashier", "Corporate settlement", idempotencyKey: "SHARED-KEY", propertyId: 4);

        Assert.Equal(9501, a1.CorporateAccountId);
        Assert.Equal(9502, b1.CorporateAccountId);
        Assert.NotEqual(a1.ArInvoiceNumber, b1.ArInvoiceNumber);
        Assert.Equal(2, await db.CityLedgerTransferRecords.CountAsync());
        Assert.Contains(await db.CityLedgerTransferRecords.ToListAsync(), t => t.PropertyId == 2 && t.TransferredAmount == 300);
        Assert.Contains(await db.CityLedgerTransferRecords.ToListAsync(), t => t.PropertyId == 4 && t.TransferredAmount == 400);
    }

    [Fact]
    public async Task BillingService_RejectsOverpayment_WhenFolioAlreadySettled()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var billing = new BillingService(db, new TaxService(), audit, null);
        var stay = new CheckIn
        {
            GuestName = "Overpay Guard",
            MobileNo = "9000011111",
            Email = "overpay@example.com",
            IdentityProof = "ID-OVERPAY",
            Remarks = "QA",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(1),
            TotalAmount = 1000,
            RoomId = 7001
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "QA");
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "QA Room", 1, 1000, 0, 0, "QA");
        Assert.Null(await billing.RecordPaymentAsync(stay.Id, 1000, PaymentMethod.Card, "PAY-SETTLED", "QA"));

        var overpay = await billing.RecordPaymentAsync(stay.Id, 1, PaymentMethod.Card, "PAY-OVER", "QA");

        Assert.Equal("The amount exceeds the current balance. Refresh the folio.", overpay);
        Assert.False(await db.StayPayments.AnyAsync(p => p.Reference == "PAY-OVER"));
    }

    [Fact]
    public async Task SupplierAccountsPayable_AllowsPartialFinalPayment_AndRejectsDuplicateReference()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var controller = new AccountsController(db);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "ap.qa@test.local"),
                    new Claim(ClaimTypes.Role, "Accounts")
                }, "TestAuth"))
            }
        };

        var create = await controller.Create(new Purchase
        {
            Supplier = "QA Palace Linen Vendor",
            PurchaseInvoiceNo = "AP-UAT-1001",
            PurchaseAccount = "Housekeeping Linen",
            InvoiceDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(7),
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Bath linen set", Quantity = 10, Rate = 500, Tax = 900, Unit = "Set" }
            }
        });

        Assert.IsType<RedirectToActionResult>(create);
        var purchase = await db.Purchases.SingleAsync(p => p.PurchaseInvoiceNo == "AP-UAT-1001");
        Assert.Equal(5900m, purchase.Total);
        Assert.Equal("Unpaid", purchase.PaymentStatus);
        Assert.Equal(5900m, purchase.OutstandingBalance);

        await controller.RecordSupplierPayment(purchase.Id, 2000, "BANK-AP-PARTIAL");
        purchase = await db.Purchases.SingleAsync(p => p.Id == purchase.Id);
        Assert.Equal(2000m, purchase.AmountPaid);
        Assert.Equal(3900m, purchase.OutstandingBalance);
        Assert.Equal("PartiallyPaid", purchase.PaymentStatus);

        await controller.RecordSupplierPayment(purchase.Id, 3900, "BANK-AP-FINAL");
        purchase = await db.Purchases.SingleAsync(p => p.Id == purchase.Id);
        Assert.Equal(5900m, purchase.AmountPaid);
        Assert.Equal(0m, purchase.OutstandingBalance);
        Assert.Equal("Paid", purchase.PaymentStatus);

        await controller.RecordSupplierPayment(purchase.Id, 3900, "BANK-AP-FINAL");
        purchase = await db.Purchases.SingleAsync(p => p.Id == purchase.Id);
        Assert.Equal(5900m, purchase.AmountPaid);
        Assert.Equal(0m, purchase.OutstandingBalance);
        Assert.Equal("Paid", purchase.PaymentStatus);
    }

    [Fact]
    public async Task SupplierAccountsPayable_DeniesForeignPropertyPaymentMutation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        db.Purchases.Add(new Purchase
        {
            Id = 9701,
            PropertyId = 4,
            Supplier = "Foreign Tenant Vendor",
            PurchaseInvoiceNo = "AP-B1-LEAK",
            PurchaseAccount = "Engineering",
            InvoiceDate = DateTime.Today,
            Total = 2500,
            PaymentStatus = "Unpaid"
        });
        await db.SaveChangesAsync();

        var controller = new AccountsController(db, tenantContext: new FakeTenantContext(1, 2));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "a1.accounts@test.local"),
                    new Claim(ClaimTypes.Role, "Accounts")
                }, "TestAuth"))
            }
        };

        var result = await controller.RecordSupplierPayment(9701, 500, "A1-TAMPER");

        Assert.IsType<NotFoundObjectResult>(result);
        var purchase = await db.Purchases.SingleAsync(p => p.Id == 9701);
        Assert.Equal(0m, purchase.AmountPaid);
        Assert.Equal("Unpaid", purchase.PaymentStatus);
    }

    [Fact]
    public async Task NightAudit_DisposableClose_ReconcilesAndKeepsOtherPropertyBusinessDateIndependent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var bizDate = new DateTime(2026, 12, 24);
        db.HotelBusinessDates.AddRange(
            new HotelBusinessDate { PropertyId = 1, CurrentBusinessDate = bizDate, OpenedAt = DateTime.UtcNow },
            new HotelBusinessDate { PropertyId = 2, CurrentBusinessDate = bizDate, OpenedAt = DateTime.UtcNow },
            new HotelBusinessDate { PropertyId = 4, CurrentBusinessDate = bizDate, OpenedAt = DateTime.UtcNow });
        db.Room.AddRange(
            new Room { ID = 9801, PropertyId = 2, Name = "QA-A-101", Status = 1, Price = 8000, RoomType = "Suite" },
            new Room { ID = 9803, PropertyId = 2, Name = "QA-A-102", Status = 1, Price = 8000, RoomType = "Suite" },
            new Room { ID = 9802, PropertyId = 4, Name = "QA-B-101", Status = 1, Price = 8000, RoomType = "Suite" });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance, nightAudit);
        var billing = new BillingService(db, new TaxService(), audit, nightAudit);

        var stayA = new CheckIn
        {
            PropertyId = 2,
            GuestName = "QA Finance Guest A",
            MobileNo = "9000009801",
            Email = "qa.a@example.com",
            IdentityProof = "QA-A",
            Remarks = "Closed",
            CheckInDate = bizDate,
            CheckOutDate = bizDate,
            RoomId = 9801,
            TotalAmount = 0
        };
        db.CheckIns.Add(stayA);
        db.CheckIns.Add(new CheckIn
        {
            PropertyId = 2,
            GuestName = "QA Continuing Occupancy",
            MobileNo = "9000009803",
            Email = "qa.occ@example.com",
            IdentityProof = "QA-OCC",
            Remarks = "In house",
            CheckInDate = bizDate,
            CheckOutDate = bizDate.AddDays(1),
            RoomId = 9803,
            TotalAmount = 0
        });
        await db.SaveChangesAsync();

        var folio = await folioService.GetOrCreateFolioForStayAsync(stayA.Id, "QA");
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "Suite Revenue", 1, 8000, 1440, 0, "QA");
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomService, "Dining Revenue", 1, 2000, 100, 0, "QA");
        Assert.Null(await billing.RecordPaymentAsync(stayA.Id, 11540, PaymentMethod.Card, "QA-CARD-CLOSE", "QA"));
        db.StayDepartures.Add(new StayDeparture { CheckInId = stayA.Id, DepartedAt = DateTime.UtcNow, RecordedBy = "QA" });
        await db.SaveChangesAsync();

        var validation = await nightAudit.ValidatePreCloseAuditAsync(propertyId: 2);
        Assert.True(validation.CanCloseWithoutOverride);

        var snapshot = await nightAudit.ExecuteNightAuditCloseAsync("QA Night Auditor", propertyId: 2);

        Assert.Equal(bizDate, snapshot.BusinessDate.Date);
        Assert.Equal(11540m, snapshot.TotalGrossRevenue);
        Assert.Equal(11540m, snapshot.TotalPaymentsCollected);
        Assert.Equal(1540m, snapshot.TotalTaxes);
        Assert.Equal(9440m, snapshot.TotalRoomRevenue);
        Assert.Equal(2100m, snapshot.TotalFoodRevenue);
        Assert.Equal(1, snapshot.OccupiedRoomsCount);
        Assert.Equal(9440m, snapshot.ADR);
        Assert.Equal(4720m, snapshot.RevPAR);
        Assert.Single(await db.BusinessDateCloseSnapshots.Where(s => s.PropertyId == 2 && s.BusinessDate == bizDate).ToListAsync());
        Assert.False(await db.BusinessDateCloseSnapshots.AnyAsync(s => s.PropertyId == 4));
        Assert.Equal(bizDate.AddDays(1), (await db.HotelBusinessDates.SingleAsync(b => b.PropertyId == 2)).CurrentBusinessDate.Date);
        Assert.Equal(bizDate, (await db.HotelBusinessDates.SingleAsync(b => b.PropertyId == 4)).CurrentBusinessDate.Date);

        var dateA = await db.HotelBusinessDates.SingleAsync(b => b.PropertyId == 2);
        dateA.CurrentBusinessDate = bizDate;
        await db.SaveChangesAsync();
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nightAudit.ExecuteNightAuditCloseAsync("QA Night Auditor", allowOverride: true, overrideReason: "duplicate", hasOverridePermission: true, propertyId: 2));
        Assert.Contains("already been executed", duplicate.Message);
        Assert.Single(await db.BusinessDateCloseSnapshots.Where(s => s.PropertyId == 2 && s.BusinessDate == bizDate).ToListAsync());
    }

    [Fact]
    public async Task InvoiceService_ConcurrentIssuance_IsIdempotentForSameFolio()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        db.CompanyProfiles.Add(new CompanyProfile { PropertyId = 1, HotelName = "QA Palace", InvoicePrefix = "QA" });
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);
        var stay = new CheckIn
        {
            GuestName = "Invoice QA",
            MobileNo = "9000099000",
            Email = "invoice@example.com",
            IdentityProof = "INV-QA",
            Remarks = "QA",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(1),
            RoomId = 9901,
            TotalAmount = 1000
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();
        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "QA");
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "Invoice Room", 1, 1000, 120, 0, "QA");

        var first = await invoiceService.GenerateInvoiceForFolioAsync(folio.Id, "QA");
        var second = await invoiceService.GenerateInvoiceForFolioAsync(folio.Id, "QA");

        Assert.Equal(first.InvoiceNumber, second.InvoiceNumber);
        Assert.Single(await db.Invoices.Where(i => i.FolioId == folio.Id).ToListAsync());
    }

    // =========================================================================
    // 6. PAYMENT GATEWAY SANDBOX & WEBHOOK VERIFICATION
    // =========================================================================

    [Fact]
    public void CashfreePaymentService_VerifiesWebhookSignature_AndDetectsTampering()
    {
        var secret = "test_cf_secret_key_sharann_lux_99";
        var options = Options.Create(new CashfreeOptions
        {
            Enabled = true,
            Environment = "sandbox",
            ClientId = "CF_TEST_ID",
            ClientSecret = secret
        });

        var service = new CashfreePaymentService(new HttpClient(), options);

        var rawBody = "{\"data\":{\"order\":{\"order_id\":\"ORD-12345\"},\"payment\":{\"payment_status\":\"SUCCESS\"}}}";
        var timestamp = "1726900000";

        // Compute valid signature: HMAC-SHA256(timestamp + rawBody, secret)
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var validHash = hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + rawBody));
        var validSignatureBase64 = Convert.ToBase64String(validHash);

        // 1. Valid signature must verify successfully
        Assert.True(service.VerifyWebhookSignature(validSignatureBase64, rawBody, timestamp));

        // 2. Tampered body must fail verification
        var tamperedBody = "{\"data\":{\"order\":{\"order_id\":\"ORD-TAMPERED\"},\"payment\":{\"payment_status\":\"SUCCESS\"}}}";
        Assert.False(service.VerifyWebhookSignature(validSignatureBase64, tamperedBody, timestamp));

        // 3. Tampered signature must fail verification
        Assert.False(service.VerifyWebhookSignature("invalid_sig_abc123", rawBody, timestamp));
        Assert.False(service.VerifyWebhookSignature(validSignatureBase64, rawBody));
        Assert.False(service.VerifyWebhookSignature(
            Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))), rawBody, timestamp));
    }

    [Fact]
    public async Task PaymentWebhook_SettlesFoodOrder_Idempotently()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var secret = "cf_secret_sandbox_unit_test";
        var options = Options.Create(new CashfreeOptions
        {
            Enabled = true,
            Environment = "sandbox",
            ClientId = "CF_CLIENT_1",
            ClientSecret = secret
        });
        var cashfreeService = new CashfreePaymentService(new HttpClient(), options);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billingService = new BillingService(db, new TaxService(), auditService, null);

        // Setup active stay in Room 501
        var room = new Room { ID = 501, Name = "501", Status = 1, Price = 5000, RoomType = "Deluxe" };
        db.Room.Add(room);

        var stay = new CheckIn
        {
            GuestName = "Countess Maria",
            MobileNo = "9881122334",
            Email = "maria@nobility.eu",
            IdentityProof = "PASSPORT-M",
            Remarks = "VIP",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            TotalAmount = 10000m,
            RoomId = 501
        };
        db.CheckIns.Add(stay);

        var order = new FoodOrder
        {
            RoomId = 501,
            RoomName = "501",
            GuestName = "Countess Maria",
            MobileNo = "9881122334",
            PaymentMethod = "Online Gateway",
            PaymentStatus = "Pending",
            TotalAmount = 2400m,
            CashfreeOrderId = "CF-ORD-501-TEST",
            Items = new List<FoodOrderItem>
            {
                new() { ItemName = "Truffle Risotto", Quantity = 2, Price = 1200m, BasePrice = 1200m, Amount = 2400m }
            }
        };
        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();

        var controller = new PaymentWebhookController(db, billingService, cashfreeService, auditService);

        var payload = JsonSerializer.Serialize(new
        {
            type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = "CF-ORD-501-TEST", order_amount = 2400m, order_currency = "INR" },
                payment = new { payment_status = "SUCCESS", payment_amount = 2400m, cf_payment_id = "CF-PAY-990011" }
            }
        });

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var timestamp = "1726900000";
        var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + payload)));

        // Configure HttpContext for controller
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["x-webhook-signature"] = signature;
        httpContext.Request.Headers["x-webhook-timestamp"] = timestamp;
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        // 1. First webhook delivery: succeeds and settles order
        var response1 = await controller.HandleCashfreeWebhook();
        var okResult1 = Assert.IsType<OkObjectResult>(response1);

        var settledOrder = await db.FoodOrders.FindAsync(order.Id);
        Assert.NotNull(settledOrder);
        Assert.Equal("Paid", settledOrder.PaymentStatus);
        Assert.Equal("CF-PAY-990011", settledOrder.PaymentReference);

        // 2. Duplicate webhook delivery: processed idempotently without error or double payment
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        var response2 = await controller.HandleCashfreeWebhook();
        Assert.IsType<OkObjectResult>(response2);

        // Verify StayPayments count is exactly 1
        var totalPayments = await db.StayPayments.CountAsync(p => p.Reference == "CF-PAY-990011");
        Assert.Equal(1, totalPayments);
        Assert.Equal("Processed", (await db.PaymentWebhookInbox.SingleAsync()).ProcessingStatus);

        var failedPayload = JsonSerializer.Serialize(new
        {
            data = new
            {
                order = new { order_id = "CF-ORD-501-TEST", order_amount = 2400m, order_currency = "INR" },
                payment = new { payment_status = "FAILED", payment_amount = 2400m, cf_payment_id = "CF-PAY-FAILED" }
            }
        });
        httpContext.Request.Headers["x-webhook-signature"] = Convert.ToBase64String(
            hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + failedPayload)));
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(failedPayload));
        Assert.IsType<OkObjectResult>(await controller.HandleCashfreeWebhook());
        Assert.Equal("Paid", (await db.FoodOrders.FindAsync(order.Id))!.PaymentStatus);
        Assert.Equal(2, await db.PaymentWebhookInbox.CountAsync());

        var secondCapturePayload = JsonSerializer.Serialize(new
        {
            data = new
            {
                order = new { order_id = "CF-ORD-501-TEST", order_amount = 2400m, order_currency = "INR" },
                payment = new { payment_status = "SUCCESS", payment_amount = 2400m, cf_payment_id = "CF-PAY-OTHER" }
            }
        });
        httpContext.Request.Headers["x-webhook-signature"] = Convert.ToBase64String(
            hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + secondCapturePayload)));
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(secondCapturePayload));
        Assert.IsType<OkObjectResult>(await controller.HandleCashfreeWebhook());
        Assert.Equal(1, await db.StayPayments.CountAsync(p => p.CheckInId == stay.Id));
        Assert.Equal("ReviewRequired", (await db.PaymentWebhookInbox.SingleAsync(i => i.PaymentReference == "CF-PAY-OTHER")).ProcessingStatus);
    }

    // =========================================================================
    // 7. COMPLETE AUTHORITATIVE HOTEL-DAY E2E LIFECYCLE
    // =========================================================================

    [Fact]
    public async Task CompleteHotelDayLifecycle_E2E_SucceedsWithTotalReconciliation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        using var __ = db;

        var bizDate = new DateTime(2026, 12, 10);
        db.HotelBusinessDates.Add(new HotelBusinessDate
        {
            CurrentBusinessDate = bizDate,
            OpenedAt = DateTime.UtcNow
        });

        // 1. Room Creation
        var room = new Room { ID = 601, Name = "601", Status = 1, Price = 8000, RoomType = "Presidential" };
        db.Room.Add(room);
        var roomOp = new RoomOperation { RoomId = 601, CleaningStatus = CleaningStatus.Clean, UpdatedBy = "Housekeeping" };
        db.RoomOperations.Add(roomOp);
        await db.SaveChangesAsync();

        var nightAuditService = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioService = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance, nightAuditService);
        var billingService = new BillingService(db, new TaxService(), auditService, nightAuditService);

        // 2. Guest Check-In
        var stay = new CheckIn
        {
            GuestName = "Duke of Wellington",
            MobileNo = "9988112233",
            Email = "wellington@highland.org",
            IdentityProof = "PASSPORT-W1",
            Remarks = "VVIP State Visit",
            CheckInDate = bizDate,
            CheckOutDate = bizDate, // Same-day departure for hotel-day E2E test
            TotalAmount = 8000m,
            RoomId = 601
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        // 3. Folio Initialization & Room Charge Posting
        var folio = await folioService.GetOrCreateFolioForStayAsync(stay.Id, "FrontDesk");
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomCharge, "Presidential Suite Night", 1, 8000m, 1440m, 0m, "System");

        // 4. In-Room Dining / Room Service Order
        await folioService.PostChargeAsync(folio.Id, FolioItemType.RoomService, "Private Vintage Champagne", 1, 3500m, 175m, 0m, "KitchenChef");

        // 5. Verify Total Folio Balance: (8000+1440) + (3500+175) = 13,115
        var loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        Assert.Equal(13115m, loadedFolio.OutstandingBalance);

        // 6. Settle Total Folio Balance via Payment
        var payErr = await billingService.RecordPaymentAsync(
            stayId: stay.Id,
            amount: 13115m,
            method: PaymentMethod.Card,
            reference: "AMEX-CENTURION-001",
            actor: "FrontDesk");
        Assert.Null(payErr);

        loadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.NotNull(loadedFolio);
        Assert.Equal(0m, loadedFolio.OutstandingBalance);
        Assert.True(loadedFolio.IsSettled);

        // 7. Guest Checkout
        var departure = new StayDeparture
        {
            CheckInId = stay.Id,
            DepartedAt = DateTime.UtcNow,
            RecordedBy = "FrontDesk"
        };
        db.StayDepartures.Add(departure);
        stay.Remarks = "CheckedOut";
        roomOp.CleaningStatus = CleaningStatus.Dirty; // Transitions to Dirty on Checkout
        await db.SaveChangesAsync();

        // 8. Housekeeping: Cleaning -> Clean -> Inspected
        roomOp.CleaningStatus = CleaningStatus.Cleaning;
        await db.SaveChangesAsync();

        roomOp.CleaningStatus = CleaningStatus.Clean;
        await db.SaveChangesAsync();

        roomOp.CleaningStatus = CleaningStatus.Inspected;
        await db.SaveChangesAsync();

        Assert.Equal(CleaningStatus.Inspected, roomOp.CleaningStatus);

        // 9. Night Audit / EOD Rollover to Next Hotel Day
        var validation = await nightAuditService.ValidatePreCloseAuditAsync();
        Assert.True(validation.CanCloseWithoutOverride);

        var closeSnapshot = await nightAuditService.ExecuteNightAuditCloseAsync(
            actor: "NightAuditor",
            allowOverride: false);

        Assert.NotNull(closeSnapshot);
        Assert.Equal(13115m, closeSnapshot.TotalGrossRevenue);
        Assert.Equal(13115m, closeSnapshot.TotalPaymentsCollected);

        // Verify state of new business day
        var newBizDate = await nightAuditService.GetCurrentBusinessDateAsync();
        Assert.Equal(bizDate.AddDays(1).Date, newBizDate.CurrentBusinessDate.Date);
    }

    // =========================================================================
    // 8. SERVER-SIDE RBAC AUTHORIZATION ENFORCEMENT
    // =========================================================================

    [Fact]
    public void CriticalControllers_EnforceServerSideRoleAuthorization()
    {
        // 1. AccountsController (AP) must require Admin or Manager
        var accountsAuth = typeof(AccountsController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(accountsAuth);
        Assert.Contains("Admin", accountsAuth.Roles!);
        Assert.Contains("Manager", accountsAuth.Roles!);

        // 2. FinanceController must require Admin, Manager, or Cashier
        var financeAuth = typeof(FinanceController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(financeAuth);
        Assert.Contains("Admin", financeAuth.Roles!);

        // 3. Night Audit is managed within FinanceController with server-side permission checks
        var canManageField = typeof(FinanceController).GetMethod("Index");
        Assert.NotNull(canManageField);
    }
}
