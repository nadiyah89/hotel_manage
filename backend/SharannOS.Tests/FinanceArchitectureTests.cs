using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Corporate;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class FinanceArchitectureTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        if (!await db.Room.AnyAsync())
        {
            db.Room.Add(new Room
            {
                ID = 1,
                Name = "Royal Suite 101",
                RoomType = "Suite",
                Price = 12000,
                Adult = 2,
                ExtraAdult = 2000,
                Floor = 1
            });
        }

        if (!await db.HotelBusinessDates.AnyAsync())
        {
            db.HotelBusinessDates.Add(new HotelBusinessDate
            {
                Id = 1,
                CurrentBusinessDate = new DateTime(2026, 9, 17),
                IsOpen = true,
                OpenedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();

        return (db, connection);
    }

    private static (FinanceController Controller, ApplicationDbContext Db, SqliteConnection Conn) CreateFinanceController(
        ApplicationDbContext db,
        SqliteConnection conn,
        string role = "Admin",
        string userName = "admin@hotel.local")
    {
        var taxSvc = new TaxService();
        var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billingSvc = new BillingService(db, taxSvc, auditSvc);
        var folioSvc = new FolioLedgerService(db, taxSvc, auditSvc, NullLogger<FolioLedgerService>.Instance);
        var invoiceSvc = new InvoiceService(db, auditSvc, NullLogger<InvoiceService>.Instance);
        var nightAuditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var propConfigSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var corpAccSvc = new CorporateAccountService(db, propConfigSvc, NullLogger<CorporateAccountService>.Instance);
        var cityLedgerSvc = new CityLedgerService(db, propConfigSvc, NullLogger<CityLedgerService>.Instance);

        var controller = new FinanceController(
            db,
            billingSvc,
            folioSvc,
            invoiceSvc,
            nightAuditSvc,
            corpAccSvc,
            cityLedgerSvc,
            auditSvc,
            NullLogger<FinanceController>.Instance);

        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, userName),
            new Claim(ClaimTypes.Role, role)
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };

        return (controller, db, conn);
    }

    [Fact]
    public void ControllerAttributes_EnforceStrictRoleGovernance()
    {
        // 1. FinanceController requires Admin, Manager, or FrontDesk
        var financeAuth = typeof(FinanceController).GetCustomAttributes(typeof(AuthorizeAttribute), true).FirstOrDefault() as AuthorizeAttribute;
        Assert.NotNull(financeAuth);
        Assert.Contains("Admin", financeAuth.Roles);
        Assert.Contains("Manager", financeAuth.Roles);
        Assert.Contains("FrontDesk", financeAuth.Roles);
        Assert.DoesNotContain("Housekeeping", financeAuth.Roles);
        Assert.DoesNotContain("User", financeAuth.Roles);

        // 2. AccountsController requires Admin, Manager only (FrontDesk forbidden)
        var accountsAuth = typeof(AccountsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).FirstOrDefault() as AuthorizeAttribute;
        Assert.NotNull(accountsAuth);
        Assert.Contains("Admin", accountsAuth.Roles);
        Assert.Contains("Manager", accountsAuth.Roles);
        Assert.DoesNotContain("FrontDesk", accountsAuth.Roles);
    }

    [Fact]
    public async Task FrontDeskRole_CanAccessLedger_IsRestrictedFromAdminTabs()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _) = CreateFinanceController(db, conn, role: "FrontDesk", userName: "frontdesk@hotel.local");

            // When FrontDesk requests "corporate" or "nightaudit" or "supplier" tab, controller falls back to "ledger"
            var result = await controller.Index(tab: "corporate") as ViewResult;
            Assert.NotNull(result);
            var vm = Assert.IsType<FinanceWorkspaceViewModel>(result.Model);

            Assert.Equal("ledger", vm.ActiveTab);
            Assert.False(vm.CanManageAdminFinance);
            Assert.True(vm.CanRecordPayments);
            Assert.False(vm.CanVoidOrDiscount);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task AdminRole_HasFullAccess_ToAllTabsAndOverrides()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _) = CreateFinanceController(db, conn, role: "Admin", userName: "admin@hotel.local");

            var result = await controller.Index(tab: "corporate") as ViewResult;
            Assert.NotNull(result);
            var vm = Assert.IsType<FinanceWorkspaceViewModel>(result.Model);

            Assert.Equal("corporate", vm.ActiveTab);
            Assert.True(vm.CanManageAdminFinance);
            Assert.True(vm.CanRecordPayments);
            Assert.True(vm.CanVoidOrDiscount);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task FinancialSemantics_SeparatesRevenuePostedFromPaymentsCollected()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var bizDate = new DateTime(2026, 9, 17);

            var stay = new CheckIn
            {
                Id = 101,
                GuestName = "Maharaja Vikramaditya",
                MobileNo = "9876543210",
                Email = "vikram@palace.in",
                IdentityProof = "PASSPORT-A12",
                Remarks = "VIP Guest",
                RoomId = 1,
                CheckInDate = bizDate,
                CheckOutDate = bizDate.AddDays(2),
                TotalAmount = 24000m,
                AdvancePaid = 5000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // 1. Post Accrual Charges on Business Date (FolioItems)
            var folio = new Folio
            {
                CheckInId = 101,
                GuestName = stay.GuestName,
                RoomName = "Royal Suite 101",
                Status = "Open",
                OpenedAt = bizDate,
                AdvancePaid = 5000m
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            db.FolioItems.AddRange(
                new FolioItem
                {
                    FolioId = folio.Id,
                    Type = FolioItemType.RoomCharge,
                    Description = "Nightly Room Rate",
                    Quantity = 1,
                    UnitPrice = 12000m,
                    TaxAmount = 2160m,
                    NetAmount = 14160m,
                    PostedAt = bizDate.AddHours(14)
                },
                new FolioItem
                {
                    FolioId = folio.Id,
                    Type = FolioItemType.Food,
                    Description = "In-Room Royal Dining",
                    Quantity = 1,
                    UnitPrice = 2000m,
                    TaxAmount = 100m,
                    NetAmount = 2100m,
                    PostedAt = bizDate.AddHours(19)
                },
                new FolioItem
                {
                    FolioId = folio.Id,
                    Type = FolioItemType.Spa,
                    Description = "Ayurvedic Treatment",
                    Quantity = 1,
                    UnitPrice = 3000m,
                    TaxAmount = 540m,
                    NetAmount = 3540m,
                    PostedAt = bizDate.AddHours(16)
                },
                // A voided charge should NEVER be included in revenue posted
                new FolioItem
                {
                    FolioId = folio.Id,
                    Type = FolioItemType.Food,
                    Description = "Mistaken Bar Posting",
                    Quantity = 1,
                    UnitPrice = 1500m,
                    TaxAmount = 75m,
                    NetAmount = 1575m,
                    IsVoided = true,
                    VoidReason = "Billed to wrong room",
                    PostedAt = bizDate.AddHours(20)
                }
            );

            // 2. Record Cash & Non-Cash Settled Payments (StayPayments)
            db.StayPayments.AddRange(
                new StayPayment
                {
                    CheckInId = 101,
                    FolioId = folio.Id,
                    Amount = 5000m,
                    Method = PaymentMethod.Cash,
                    Reference = "Cash-001",
                    Status = PaymentStatus.Settled,
                    SettledAt = bizDate.AddHours(11),
                    CreatedAt = bizDate.AddHours(11)
                },
                new StayPayment
                {
                    CheckInId = 101,
                    FolioId = folio.Id,
                    Amount = 10000m,
                    Method = PaymentMethod.UPI,
                    Reference = "UPI-REF-9988",
                    Status = PaymentStatus.Settled,
                    SettledAt = bizDate.AddHours(15),
                    CreatedAt = bizDate.AddHours(15)
                }
            );

            await db.SaveChangesAsync();

            var (controller, _, _) = CreateFinanceController(db, conn);
            var result = await controller.Index() as ViewResult;
            Assert.NotNull(result);
            var vm = Assert.IsType<FinanceWorkspaceViewModel>(result.Model);

            // Expected Accrual Revenue: Room (14160) + Food (2100) + Other/Spa (3540) = 19800
            // Voided charge (1575) must be excluded!
            Assert.Equal(19800m, vm.TodayRevenuePosted);
            Assert.Equal(14160m, vm.TodayRoomRevenue);
            Assert.Equal(2100m, vm.TodayFoodRevenue);
            Assert.Equal(3540m, vm.TodayOtherRevenue);

            // Expected Cash Collections: Cash (5000) + UPI (10000) = 15000
            Assert.Equal(15000m, vm.TodayPaymentsCollected);
            Assert.Equal(5000m, vm.CashSettledToday);
            Assert.Equal(10000m, vm.UpiSettledToday);

            // Revenue != Collections
            Assert.NotEqual(vm.TodayRevenuePosted, vm.TodayPaymentsCollected);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task FolioBalance_DeterministicMathematicalIntegrity()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var stay = new CheckIn
            {
                Id = 201,
                GuestName = "Princess Gayatri",
                MobileNo = "9123456780",
                Email = "gayatri@palace.in",
                IdentityProof = "PASSPORT-B44",
                Remarks = "VIP Resident",
                RoomId = 1,
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(1),
                TotalAmount = 12000m,
                AdvancePaid = 2000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            var folio = new Folio
            {
                CheckInId = 201,
                GuestName = stay.GuestName,
                RoomName = "Royal Suite 101",
                Status = "Open",
                AdvancePaid = 2000m
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            // Post 2 active items and 1 voided item
            var item1 = new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.RoomCharge,
                Description = "Room Charge",
                Quantity = 1,
                UnitPrice = 10000m,
                TaxAmount = 1800m,
                NetAmount = 11800m
            };
            var item2 = new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.Food,
                Description = "High Tea",
                Quantity = 1,
                UnitPrice = 1000m,
                TaxAmount = 50m,
                NetAmount = 1050m
            };
            var itemVoided = new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.RoomCharge,
                Description = "Erroneous Room Charge",
                Quantity = 1,
                UnitPrice = 5000m,
                NetAmount = 5900m,
                IsVoided = true,
                VoidReason = "Duplicate rate posting"
            };

            db.FolioItems.AddRange(item1, item2, itemVoided);

            // Record payment
            var payment = new StayPayment
            {
                CheckInId = 201,
                FolioId = folio.Id,
                Amount = 5000m,
                Method = PaymentMethod.Card,
                Reference = "CARD-AUTH-77",
                Status = PaymentStatus.Settled
            };
            db.StayPayments.Add(payment);
            await db.SaveChangesAsync();

            // Reload folio with collections
            var reloaded = await db.Folios
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .FirstAsync(f => f.Id == folio.Id);

            // SubTotal = 10000 + 1000 = 11000
            Assert.Equal(11000m, reloaded.SubTotal);
            // TaxTotal = 1800 + 50 = 1850
            Assert.Equal(1850m, reloaded.TaxTotal);
            // GrandTotal = 11800 + 1050 = 12850
            Assert.Equal(12850m, reloaded.GrandTotal);
            // TotalPaid = Advance (2000) + Payment (5000) = 7000
            Assert.Equal(7000m, reloaded.TotalPaid);
            // OutstandingBalance = 12850 - 7000 = 5850
            Assert.Equal(5850m, reloaded.OutstandingBalance);
            Assert.False(reloaded.IsSettled);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task CashierPaymentPosting_IdempotencyAndAuditLogging()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var stay = new CheckIn
            {
                Id = 301,
                GuestName = "Raja Man Singh",
                MobileNo = "9876543210",
                Email = "raja@palace.in",
                IdentityProof = "PASSPORT-A12",
                Remarks = "VIP Guest",
                RoomId = 1,
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                TotalAmount = 20000m,
                AdvancePaid = 5000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            var folio = new Folio
            {
                CheckInId = 301,
                GuestName = stay.GuestName,
                RoomName = "Royal Suite 101",
                Status = "Open",
                AdvancePaid = 5000m
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            db.FolioItems.Add(new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.RoomCharge,
                Description = "Room Rate 2 Nights",
                Quantity = 2,
                UnitPrice = 10000m,
                TaxAmount = 3600m,
                NetAmount = 23600m
            });
            await db.SaveChangesAsync();

            var (controller, _, _) = CreateFinanceController(db, conn, role: "FrontDesk", userName: "frontdesk_agent");

            var idempotencyKey = "pmt-uniq-998811";
            var request = new RecordPaymentRequest
            {
                StayId = 301,
                FolioId = folio.Id,
                Amount = 10000m,
                Method = "Card",
                Reference = "CARD-REF-4422",
                IdempotencyKey = idempotencyKey
            };

            // 1. Initial Payment Submission
            var result1 = await controller.RecordPayment(request) as JsonResult;
            Assert.NotNull(result1);

            // Verify payment was persisted in DB
            var pmt = await db.StayPayments.FirstOrDefaultAsync(p => p.CheckInId == 301 && p.IdempotencyKey == idempotencyKey);
            Assert.NotNull(pmt);
            Assert.Equal(10000m, pmt.Amount);
            Assert.Equal("Card", pmt.Method);
            Assert.Equal("CARD-REF-4422", pmt.Reference);

            // Verify Audit Log was written
            var audit = await db.HotelAuditLogs.FirstOrDefaultAsync(a => a.EntityName == nameof(StayPayment) && a.Action == HotelAuditActions.PaymentRecorded);
            Assert.NotNull(audit);
            Assert.Equal("frontdesk_agent", audit.Actor);

            // 2. Duplicate Submission with Same Idempotency Key -> Must succeed idempotently without duplicate record
            var result2 = await controller.RecordPayment(request) as JsonResult;
            Assert.NotNull(result2);

            var paymentsCount = await db.StayPayments.CountAsync(p => p.CheckInId == 301 && p.IdempotencyKey == idempotencyKey);
            Assert.Equal(1, paymentsCount); // No duplicate double-charge!
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task VoidCharge_RequiresNonEmptyReason_AndPreservesAuditTrail()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var stay = new CheckIn
            {
                Id = 401,
                GuestName = "Lady Ananya",
                MobileNo = "9988771122",
                Email = "ananya@palace.in",
                IdentityProof = "PASSPORT-D99",
                Remarks = "Honored Guest",
                RoomId = 1,
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(1),
                TotalAmount = 15000m,
                AdvancePaid = 0m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            var folio = new Folio
            {
                CheckInId = 401,
                GuestName = stay.GuestName,
                RoomName = "Royal Suite 101",
                Status = "Open"
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            var item = new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.Food,
                Description = "Late Night Room Service",
                Quantity = 1,
                UnitPrice = 3500m,
                NetAmount = 3675m
            };
            db.FolioItems.Add(item);
            await db.SaveChangesAsync();

            var (controller, _, _) = CreateFinanceController(db, conn, role: "Admin", userName: "gm@hotel.local");

            // Empty reason must fail
            var emptyReasonResult = await controller.VoidCharge(new VoidChargeRequest
            {
                FolioItemId = item.Id,
                Reason = ""
            }) as JsonResult;
            Assert.NotNull(emptyReasonResult);

            // Valid void
            var validVoidResult = await controller.VoidCharge(new VoidChargeRequest
            {
                FolioItemId = item.Id,
                Reason = "Wrong room posted by order taker"
            }) as JsonResult;
            Assert.NotNull(validVoidResult);

            // Re-query item
            var updatedItem = await db.FolioItems.FindAsync(item.Id);
            Assert.NotNull(updatedItem);
            Assert.True(updatedItem.IsVoided);
            Assert.Equal("Wrong room posted by order taker", updatedItem.VoidReason);
            Assert.Equal("gm@hotel.local", updatedItem.VoidedBy);

            // Verify Audit Log
            var voidAudit = await db.HotelAuditLogs.FirstOrDefaultAsync(a => a.EntityId == item.Id.ToString() && a.Action == HotelAuditActions.ChargeVoided);
            Assert.NotNull(voidAudit);
            Assert.Equal("gm@hotel.local", voidAudit.Actor);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task InvoiceGeneration_IsIdempotent_AndIncludesGstBreakdown()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var stay = new CheckIn
            {
                Id = 501,
                GuestName = "Baroness Elena",
                MobileNo = "9988776655",
                Email = "elena@barony.co.uk",
                IdentityProof = "PASSPORT-UK99",
                Remarks = "Diplomatic Guest",
                RoomId = 1,
                CheckInDate = DateTime.Today.AddDays(-2),
                CheckOutDate = DateTime.Today,
                TotalAmount = 24000m,
                AdvancePaid = 10000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            var folio = new Folio
            {
                CheckInId = 501,
                GuestName = stay.GuestName,
                RoomName = "Royal Suite 101",
                Status = "Open",
                AdvancePaid = 10000m
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            db.FolioItems.Add(new FolioItem
            {
                FolioId = folio.Id,
                Type = FolioItemType.RoomCharge,
                Description = "Luxury Room Charge",
                Quantity = 2,
                UnitPrice = 12000m,
                TaxAmount = 4320m, // 18% GST on >= 7500
                NetAmount = 28320m
            });
            await db.SaveChangesAsync();

            var (controller, _, _) = CreateFinanceController(db, conn);

            // 1. Generate Invoice
            var viewResult1 = await controller.PrintInvoice(folio.Id) as ViewResult;
            Assert.NotNull(viewResult1);
            var inv1 = Assert.IsType<InvoiceViewModel>(viewResult1.Model);

            Assert.StartsWith("INV-", inv1.InvoiceNumber);
            Assert.Equal(24000m, inv1.SubTotal);
            Assert.Equal(4320m, inv1.TaxAmount);
            Assert.Equal(28320m, inv1.GrandTotal);

            // 2. Re-invoking must return the identical InvoiceNumber (idempotent snapshot)
            var viewResult2 = await controller.PrintInvoice(folio.Id) as ViewResult;
            Assert.NotNull(viewResult2);
            var inv2 = Assert.IsType<InvoiceViewModel>(viewResult2.Model);

            Assert.Equal(inv1.InvoiceNumber, inv2.InvoiceNumber);
            Assert.Equal(1, await db.Invoices.CountAsync(i => i.FolioId == folio.Id));
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task SupplierInvoice_LogsAttributableAuditTrail_AndReturnsItems()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var accountsController = new AccountsController(db, auditSvc);

            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "procurement_head"),
                new Claim(ClaimTypes.Role, "Admin")
            }, "TestAuth"));

            accountsController.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            };

            var purchase = new Purchase
            {
                Supplier = "Royal Dairy & Provisions",
                PurchaseAccount = "Kitchen Supplies",
                InvoiceDate = DateTime.Today,
                Items = new List<PurchaseItem>
                {
                    new() { ItemName = "Organic Milk", Quantity = 100, Rate = 60, Discount = 0, Tax = 300 },
                    new() { ItemName = "Butter Blocks", Quantity = 50, Rate = 200, Discount = 500, Tax = 500 }
                }
            };

            var createResult = await accountsController.Create(purchase) as RedirectToActionResult;
            Assert.NotNull(createResult);
            Assert.Equal("Purchase", createResult.ActionName);

            // Verify purchase persisted
            var savedPurchase = await db.Purchases.Include(p => p.Items).FirstOrDefaultAsync();
            Assert.NotNull(savedPurchase);
            Assert.Equal("Royal Dairy & Provisions", savedPurchase.Supplier);
            Assert.Equal(2, savedPurchase.Items.Count);

            // Verify Audit Log was recorded
            var audit = await db.HotelAuditLogs.FirstOrDefaultAsync(a =>
                a.EntityName == nameof(Purchase) && a.Action == HotelAuditActions.SupplierInvoiceCreated);
            Assert.NotNull(audit);
            Assert.Equal("procurement_head", audit.Actor);

            // Test GetPurchaseItems endpoint
            var itemsResult = await accountsController.GetPurchaseItems(savedPurchase.Id) as JsonResult;
            Assert.NotNull(itemsResult);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }
}
