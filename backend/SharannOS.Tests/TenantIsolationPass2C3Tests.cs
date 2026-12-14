using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Documents;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Automation.Outbox;
using Dotnetdashboard.Application.Automation.Templates;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class TenantIsolationPass2C3Tests
{
    private sealed class FakeTenantContext(int tenantId, int propertyId, IReadOnlyList<int>? permitted = null, bool platform = false) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", platform, permitted ?? new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || (permitted ?? new[] { propertyId }).Contains(targetPropertyId));

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class FakeWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "SharannOS.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options);

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        // Seed Tenant 1 (Properties 1 and 2) and Tenant 2 (Property 3)
        if (!await db.Tenants.AnyAsync(t => t.Id == 2))
        {
            db.Tenants.Add(new Tenant
            {
                Id = 2,
                Name = "Tenant Two",
                TenantCode = "T2",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            });
        }

        if (!await db.HotelProperties.AnyAsync(p => p.Id == 2))
        {
            db.HotelProperties.Add(new HotelProperty
            {
                Id = 2,
                TenantId = 1,
                Name = "Property A2",
                PropertyCode = "PROP-A2",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            });
        }

        if (!await db.HotelProperties.AnyAsync(p => p.Id == 3))
        {
            db.HotelProperties.Add(new HotelProperty
            {
                Id = 3,
                TenantId = 2,
                Name = "Property B1",
                PropertyCode = "PROP-B1",
                Status = TenantStatus.Active,
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
        return (db, connection);
    }

    private static ClaimsPrincipal CreateUser(string role = "Admin") =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "SecurityAuditor"),
            new Claim(ClaimTypes.Role, role)
        }, "TestAuth"));

    private static GuestPortalController CreateGuestPortalController(ApplicationDbContext db, ITenantContext? tenantContext = null)
    {
        var dataProtection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var requestService = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, audit);
        var config = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var tax = new TaxService(Options.Create(new TaxOptions()));
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var folioPosting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var roomService = new RoomServiceWorkflowService(db, folioPosting, NullLogger<RoomServiceWorkflowService>.Instance, null, audit);

        var controller = new GuestPortalController(
            db,
            dataProtection,
            config,
            requestService,
            roomService,
            linkOptions: Options.Create(new GuestPortalLinkOptions { PublicBaseUrl = "https://guest.sharannos.test" }),
            tenantContext: tenantContext);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());
        return controller;
    }

    // =========================================================================
    // 1. DOCUMENT CENTER & GENERATION ISOLATION
    // =========================================================================

    [Fact]
    public async Task DocumentService_StaffRetrieval_EnforcesPropertyIsolation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);

        var docA1 = new DocumentArtifact
        {
            PropertyId = 1,
            DocumentType = DocumentTypes.TaxInvoice,
            DocumentNumber = "INV-001",
            EntityName = "Folio",
            EntityId = "101",
            Title = "Invoice A1",
            FileName = "inv-001.pdf",
            ContentType = "text/html",
            HtmlContent = "<h1>Invoice A1</h1>",
            BinaryData = new byte[] { 1, 2, 3 },
            SecureToken = "tok-a1",
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = "System"
        };

        var docB1 = new DocumentArtifact
        {
            PropertyId = 3,
            DocumentType = DocumentTypes.TaxInvoice,
            DocumentNumber = "INV-003",
            EntityName = "Folio",
            EntityId = "301",
            Title = "Invoice B1",
            FileName = "inv-003.pdf",
            ContentType = "text/html",
            HtmlContent = "<h1>Invoice B1</h1>",
            BinaryData = new byte[] { 4, 5, 6 },
            SecureToken = "tok-b1",
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = "System"
        };

        db.DocumentArtifacts.AddRange(docA1, docB1);
        await db.SaveChangesAsync();

        // Property 1 staff retrieves A1 document -> SUCCESS
        var retrievedA1 = await docService.GetByIdAsync(docA1.Id, authorizedPropertyId: 1);
        Assert.NotNull(retrievedA1);
        Assert.Equal("INV-001", retrievedA1.DocumentNumber);

        // Property 1 staff retrieves B1 document -> DENIED (Throws UnauthorizedAccessException)
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            docService.GetByIdAsync(docB1.Id, authorizedPropertyId: 1));

        // Direct search is property scoped
        var searchA1 = await docService.SearchDocumentsAsync(null, null, null, 1, 25, propertyId: 1);
        Assert.Contains(searchA1, d => d.Id == docA1.Id);
        Assert.DoesNotContain(searchA1, d => d.Id == docB1.Id);
    }

    [Fact]
    public async Task DocumentService_CrossPropertySourceEntity_RejectsGeneration()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);

        // Booking belongs to Property 3 (Tenant B)
        var bookingB1 = new GuestBooking
        {
            Id = 999,
            PropertyId = 3,
            GuestName = "Foreign Guest",
            MobileNo = "9998887776",
            Email = "guest@b.com",
            RoomName = "Suite 300",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            Status = "Confirmed"
        };
        db.GuestBookings.Add(bookingB1);
        await db.SaveChangesAsync();

        // Property 1 request attempting to generate document for Property 3 booking -> REJECTED
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            docService.GenerateBookingConfirmationAsync(bookingId: 999, actor: "StaffA1", authorizedPropertyId: 1));
    }

    [Fact]
    public async Task AutomationController_StaffDocumentEndpoints_DenyCrossPropertyTampering()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var docB1 = new DocumentArtifact
        {
            PropertyId = 3,
            DocumentType = DocumentTypes.TaxInvoice,
            DocumentNumber = "INV-B1-99",
            EntityName = "Folio",
            EntityId = "99",
            Title = "Invoice Foreign",
            FileName = "inv-b1.pdf",
            ContentType = "text/html",
            HtmlContent = "<h1>Secret B1 Invoice</h1>",
            BinaryData = new byte[] { 1 },
            SecureToken = "tok-secret-b1",
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = "System"
        };
        db.DocumentArtifacts.Add(docB1);
        await db.SaveChangesAsync();

        // Staff session for Property 1
        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var controller = new AutomationController(
            db, null!, null!, null!, docService, null!, null!, NullLogger<AutomationController>.Instance, tenantCtx);

        // Details ID tampering
        var detailsRes = await controller.DocumentDetails(docB1.Id);
        Assert.IsType<NotFoundResult>(detailsRes);

        // Preview ID tampering
        var previewRes = await controller.DocumentPreview(docB1.Id);
        Assert.IsType<NotFoundResult>(previewRes);

        // Download ID tampering
        var downloadRes = await controller.DownloadDocument(docB1.Id);
        Assert.IsType<NotFoundResult>(downloadRes);
    }

    // =========================================================================
    // 2. AUTOMATION CENTER & RULES ISOLATION
    // =========================================================================

    [Fact]
    public async Task AutomationController_RulesAndOutbox_AreStrictlyPropertyScoped()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        // Rule for Property 1
        var ruleA1 = new AutomationRule
        {
            PropertyId = 1,
            Name = "CheckIn Confirmation P1",
            EventType = AutomationEventTypes.GuestCheckedIn,
            EmailEnabled = true,
            TemplateKey = "welcome_p1",
            IsActive = true
        };

        // Rule for Property 3
        var ruleB1 = new AutomationRule
        {
            PropertyId = 3,
            Name = "CheckIn Confirmation B1",
            EventType = AutomationEventTypes.GuestCheckedIn,
            EmailEnabled = true,
            TemplateKey = "welcome_b1",
            IsActive = true
        };

        db.AutomationRules.AddRange(ruleA1, ruleB1);
        await db.SaveChangesAsync();

        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new AutomationController(
            db, null!, null!, null!, null!, null!, null!, NullLogger<AutomationController>.Instance, tenantCtx);

        // 1. Rules list shows only P1
        var rulesResult = await controller.Rules();
        var view = Assert.IsType<ViewResult>(rulesResult);
        var rules = Assert.IsAssignableFrom<List<AutomationRule>>(view.Model);
        Assert.Contains(rules, r => r.Id == ruleA1.Id);
        Assert.DoesNotContain(rules, r => r.Id == ruleB1.Id);

        // 2. Cross-property rule toggle tampering -> 404 NotFound
        var toggleRes = await controller.ToggleRule(ruleB1.Id, "email", false);
        Assert.IsType<NotFoundResult>(toggleRes);
    }

    [Fact]
    public async Task AutomationOutboxService_MetricsAndResend_EnforcePropertyIsolation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var msgA1 = new CommunicationMessage
        {
            PropertyId = 1,
            Channel = AutomationChannels.Email,
            Recipient = "guestA1@test.com",
            Body = "Welcome to A1",
            Status = DeliveryStatus.Sent,
            SentAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };

        var msgB1 = new CommunicationMessage
        {
            PropertyId = 3,
            Channel = AutomationChannels.Email,
            Recipient = "guestB1@test.com",
            Body = "Welcome to B1",
            Status = DeliveryStatus.Failed,
            CreatedAt = DateTime.UtcNow
        };

        db.CommunicationMessages.AddRange(msgA1, msgB1);
        await db.SaveChangesAsync();

        var outboxService = new AutomationOutboxService(db, null!, null!, null!, NullLogger<AutomationOutboxService>.Instance);

        var metricsA1 = await outboxService.GetMetricsAsync(propertyId: 1);
        Assert.Equal(1, metricsA1.SentToday);
        Assert.Equal(0, metricsA1.FailedCount);

        // Cross-property resend attempt -> throws UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            outboxService.ResendMessageAsync(msgB1.Id, authorizedPropertyId: 1));
    }

    // =========================================================================
    // 3. OPERATIONAL ATTENTION ISOLATION
    // =========================================================================

    [Fact]
    public async Task OperationalAttention_EvaluateAndList_IsolateForeignPropertyItems()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        // Seed item in Property 1
        // Seed rooms and overdue service requests in Property 1 and Property 3
        var roomA1 = new Room { Name = "101", PropertyId = 1, RoomType = "Deluxe Room", Floor = 1 };
        var roomB1 = new Room { Name = "301", PropertyId = 3, RoomType = "Deluxe Room", Floor = 3 };
        db.Room.AddRange(roomA1, roomB1);
        await db.SaveChangesAsync();

        var reqA1 = new GuestServiceRequest
        {
            RoomId = roomA1.ID,
            RoomName = "101",
            GuestName = "Guest A1",
            Description = "Towels needed",
            Category = "Housekeeping",
            Department = "FrontDesk",
            Status = GuestRequestStatus.New,
            DueAt = DateTime.UtcNow.AddMinutes(-30),
            TargetResolutionMinutes = 15,
            CreatedAt = DateTime.UtcNow.AddHours(-1)
        };
        var reqB1 = new GuestServiceRequest
        {
            RoomId = roomB1.ID,
            RoomName = "301",
            GuestName = "Guest B1",
            Description = "Towels needed",
            Category = "Housekeeping",
            Department = "FrontDesk",
            Status = GuestRequestStatus.New,
            DueAt = DateTime.UtcNow.AddMinutes(-30),
            TargetResolutionMinutes = 15,
            CreatedAt = DateTime.UtcNow.AddHours(-1)
        };
        db.GuestServiceRequests.AddRange(reqA1, reqB1);
        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new OperationalAttentionController(attentionService, db, tenantCtx);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "FrontDesk") }, "test"))
            }
        };

        var res = await controller.Index();
        var view = Assert.IsType<ViewResult>(res);
        var items = Assert.IsAssignableFrom<List<OperationalAttentionItem>>(view.Model);

        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(1, i.PropertyId));
        Assert.Contains(items, i => i.EntityId == reqA1.Id.ToString());
        Assert.DoesNotContain(items, i => i.EntityId == reqB1.Id.ToString());
    }

    // =========================================================================
    // 4. QR STAFF ADMINISTRATION ISOLATION
    // =========================================================================

    [Fact]
    public async Task GuestPortalController_StaffRoomQr_EnforcesPropertyIsolation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var roomA1 = new Room
        {
            ID = 101,
            PropertyId = 1,
            Name = "101",
            RoomType = "Deluxe",
            Status = 1
        };

        var roomB1 = new Room
        {
            ID = 301,
            PropertyId = 3,
            Name = "301",
            RoomType = "Luxury Villa",
            Status = 1
        };

        db.Room.AddRange(roomA1, roomB1);
        await db.SaveChangesAsync();

        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = CreateGuestPortalController(db, tenantCtx);

        // 1. RoomAccessLink for A1 -> SUCCESS (JsonResult)
        var accessA1 = controller.RoomAccessLink(101);
        Assert.IsType<JsonResult>(accessA1);

        // 2. RoomAccessLink for B1 -> 404 NotFound
        var accessB1 = controller.RoomAccessLink(301);
        Assert.IsType<NotFoundObjectResult>(accessB1);

        // 3. RoomQr for A1 -> ContentResult (SVG)
        var qrA1 = controller.RoomQr(101);
        Assert.IsType<ContentResult>(qrA1);

        // 4. RoomQr for B1 -> 404 NotFound
        var qrB1 = controller.RoomQr(301);
        Assert.IsType<NotFoundObjectResult>(qrB1);

        // 5. RotateRoomQr for B1 -> 404 NotFound
        var rotateB1 = await controller.RotateRoomQr(301);
        Assert.IsType<NotFoundObjectResult>(rotateB1);
    }

    // =========================================================================
    // 5. SUPPLIER A/P & PURCHASES ISOLATION
    // =========================================================================

    [Fact]
    public async Task AccountsController_PurchasesAndItems_AreStrictlyPropertyScoped()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var purchaseA1 = new Purchase
        {
            PropertyId = 1,
            InvoiceNo = "PUR-A1-001",
            PurchaseInvoiceNo = "VINV-100",
            Supplier = "Supplier A",
            PurchaseAccount = "Inventory",
            InvoiceDate = DateTime.UtcNow,
            Total = 50000,
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Linen Sheets", Quantity = 10, Rate = 5000, Amount = 50000 }
            }
        };

        var purchaseB1 = new Purchase
        {
            PropertyId = 3,
            InvoiceNo = "PUR-B1-001",
            PurchaseInvoiceNo = "VINV-300",
            Supplier = "Supplier B",
            PurchaseAccount = "Food & Beverage",
            InvoiceDate = DateTime.UtcNow,
            Total = 90000,
            Items = new List<PurchaseItem>
            {
                new() { ItemName = "Wine Cases", Quantity = 20, Rate = 4500, Amount = 90000 }
            }
        };

        db.Purchases.AddRange(purchaseA1, purchaseB1);
        await db.SaveChangesAsync();

        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new AccountsController(db, null, null, tenantCtx);

        // 1. Purchase listing shows only P1
        var listRes = await controller.Purchase(null, null, null, null);
        var view = Assert.IsType<ViewResult>(listRes);
        var purchases = Assert.IsAssignableFrom<List<Purchase>>(view.Model);
        Assert.Contains(purchases, p => p.Id == purchaseA1.Id);
        Assert.DoesNotContain(purchases, p => p.Id == purchaseB1.Id);

        // 2. Direct ID tampering on GetPurchaseItems
        var itemsA1 = await controller.GetPurchaseItems(purchaseA1.Id);
        Assert.IsType<JsonResult>(itemsA1);

        var itemsB1 = await controller.GetPurchaseItems(purchaseB1.Id);
        Assert.IsType<NotFoundObjectResult>(itemsB1);

        // 3. Duplicate vendor invoice check is scoped to property
        var dupInOtherProp = await db.Purchases.AnyAsync(p => p.PropertyId == 1 && p.PurchaseInvoiceNo == "VINV-300");
        Assert.False(dupInOtherProp); // "VINV-300" belongs to Property 3, so not duplicate in Property 1
    }

    // =========================================================================
    // 6. REPORTS & READ SERVICES ISOLATION
    // =========================================================================

    [Fact]
    public async Task CommandCenterReadService_OmniSearch_DoesNotLeakForeignEntities()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 101, PropertyId = 1, Name = "101-Executive", RoomType = "Executive", Status = 1 });
        db.Room.Add(new Room { ID = 301, PropertyId = 3, Name = "301-Executive", RoomType = "Executive", Status = 1 });

        db.GuestBookings.Add(new GuestBooking
        {
            Id = 111,
            PropertyId = 1,
            GuestName = "Aarav Sharma",
            MobileNo = "9876543210",
            RoomName = "Executive",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            Status = "Confirmed"
        });

        db.GuestBookings.Add(new GuestBooking
        {
            Id = 333,
            PropertyId = 3,
            GuestName = "Aarav Sharma",
            MobileNo = "9876543210",
            RoomName = "Executive",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            Status = "Confirmed"
        });

        await db.SaveChangesAsync();

        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var mgrService = new ManagerCommandCenterService(db, nightAudit);
        var configService = new PropertyConfigurationService(db);
        var readService = new CommandCenterReadService(db, mgrService, configService, nightAudit);

        var user = CreateUser("Manager");

        // OmniSearch executed for Property 1
        var resultsP1 = await readService.OmniSearchAsync("Executive", 1, user);
        Assert.Contains(resultsP1, r => r.Category == "Room" && r.Id == 101);
        Assert.DoesNotContain(resultsP1, r => r.Category == "Room" && r.Id == 301);

        var searchGuest = await readService.OmniSearchAsync("Aarav", 1, user);
        Assert.Contains(searchGuest, r => r.Category == "Reservation" && r.Id == 111);
        Assert.DoesNotContain(searchGuest, r => r.Category == "Reservation" && r.Id == 333);
    }

    // =========================================================================
    // 7. PROPERTY CONFIGURATION & PROFILE ISOLATION
    // =========================================================================

    [Fact]
    public async Task ProfileController_ConfigAndModules_EnforcePropertyBoundary()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.CompanyProfiles.Add(new CompanyProfile
        {
            PropertyId = 1,
            HotelName = "Sharann Palace A1",
            Address = "Road 1",
            City = "City 1"
        });

        db.CompanyProfiles.Add(new CompanyProfile
        {
            PropertyId = 3,
            HotelName = "Sharann Retreat B1",
            Address = "Road 3",
            City = "City 3"
        });

        await db.SaveChangesAsync();

        var configService = new PropertyConfigurationService(db);
        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new ProfileController(db, configService, tenantCtx);
        controller.TempData = new TempDataDictionary(new DefaultHttpContext(), new FakeTempDataProvider());

        // 1. Index returns Property 1's profile
        var indexRes = await controller.Index();
        var view = Assert.IsType<ViewResult>(indexRes);
        var profile = Assert.IsType<CompanyProfile>(view.Model);
        Assert.Equal("Sharann Palace A1", profile.HotelName);

        // 2. Tampering to update Property 3 modules returns Forbid
        var modUpdate = new PropertyFeatureSettings
        {
            PropertyId = 3,
            EnableSpaModule = false
        };
        var updateRes = await controller.UpdateModules(modUpdate);
        Assert.IsType<ForbidResult>(updateRes);
    }

    // =========================================================================
    // 8. ROOM CATEGORIES & MEDIA ADMIN ISOLATION
    // =========================================================================

    [Fact]
    public async Task RoomCategoriesController_CrudAndMedia_EnforcePropertyBoundary()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var catA1 = new RoomCategory
        {
            PropertyId = 1,
            CategoryName = "Deluxe Room A1",
            ShortCode = "DLX-A1",
            BasePrice = 12000,
            IsActive = true
        };

        var catB1 = new RoomCategory
        {
            PropertyId = 3,
            CategoryName = "Royal Suite B1",
            ShortCode = "RS-B1",
            BasePrice = 35000,
            IsActive = true
        };

        db.RoomCategories.AddRange(catA1, catB1);
        await db.SaveChangesAsync();

        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new RoomCategoriesController(
            db, new FakeWebHostEnvironment(), NullLogger<RoomCategoriesController>.Instance, tenantCtx);
        controller.TempData = new TempDataDictionary(new DefaultHttpContext(), new FakeTempDataProvider());

        // 1. Listing returns only Property 1 categories
        var indexRes = await controller.Index();
        var view = Assert.IsType<ViewResult>(indexRes);
        var cats = Assert.IsAssignableFrom<List<RoomCategory>>(view.Model);
        Assert.Contains(cats, c => c.Id == catA1.Id);
        Assert.DoesNotContain(cats, c => c.Id == catB1.Id);

        // 2. Details tampering on B1 category -> 404 NotFound
        var detRes = await controller.Details(catB1.Id);
        Assert.IsType<NotFoundResult>(detRes);

        // 3. Edit tampering on B1 category -> 404 NotFound
        var editRes = await controller.Edit(catB1.Id);
        Assert.IsType<NotFoundResult>(editRes);

        // 4. Media upload tampering on B1 category -> 404 NotFound
        var uploadRes = await controller.UploadMedia(catB1.Id, "hero", null);
        Assert.IsType<NotFoundResult>(uploadRes);

        // 5. Delete tampering on B1 category -> 404 NotFound
        var deleteRes = await controller.Delete(catB1.Id);
        Assert.IsType<NotFoundResult>(deleteRes);

        // 6. ToggleStatus tampering on B1 category -> 404 NotFound
        var toggleRes = await controller.ToggleStatus(catB1.Id);
        Assert.IsType<NotFoundResult>(toggleRes);
    }

    // =========================================================================
    // 9. SAME-TENANT PROPERTY BOUNDARY VERIFICATION
    // =========================================================================

    [Fact]
    public async Task SameTenant_MultiProperty_MaintainsStrictDataSeparation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        // Tenant 1 owns Property 1 AND Property 2.
        // Seed purchases in both properties
        db.Purchases.Add(new Purchase
        {
            PropertyId = 1,
            InvoiceNo = "PUR-A1-900",
            Supplier = "Vendor 1",
            PurchaseAccount = "Inventory",
            Total = 10000,
            InvoiceDate = DateTime.UtcNow
        });

        db.Purchases.Add(new Purchase
        {
            PropertyId = 2,
            InvoiceNo = "PUR-A2-900",
            Supplier = "Vendor 2",
            PurchaseAccount = "Inventory",
            Total = 20000,
            InvoiceDate = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        // User A1 has access ONLY to Property 1
        var ctxA1Only = new FakeTenantContext(1, 1, new[] { 1 });
        var controllerA1 = new AccountsController(db, null, null, ctxA1Only);

        var resA1 = await controllerA1.Purchase(null, null, null, null);
        var viewA1 = Assert.IsType<ViewResult>(resA1);
        var purchasesA1 = Assert.IsAssignableFrom<List<Purchase>>(viewA1.Model);

        Assert.Single(purchasesA1);
        Assert.Equal("PUR-A1-900", purchasesA1[0].InvoiceNo);

        // User has access to both A1 and A2, but currently selects Property 2
        var ctxA2Selected = new FakeTenantContext(1, 2, new[] { 1, 2 });
        var controllerA2 = new AccountsController(db, null, null, ctxA2Selected);

        var resA2 = await controllerA2.Purchase(null, null, null, null);
        var viewA2 = Assert.IsType<ViewResult>(resA2);
        var purchasesA2 = Assert.IsAssignableFrom<List<Purchase>>(viewA2.Model);

        Assert.Single(purchasesA2);
        Assert.Equal("PUR-A2-900", purchasesA2[0].InvoiceNo);
    }

    // =========================================================================
    // 10. SAAS AUDIT GAP REGRESSION TESTS
    // =========================================================================

    [Fact]
    public async Task PaymentWebhook_WhenGatewayUnconfigured_RejectsWithServiceUnavailable()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var unconfiguredOptions = Options.Create(new CashfreeOptions
        {
            Enabled = false,
            ClientId = "",
            ClientSecret = ""
        });
        var cashfreeService = new CashfreePaymentService(new HttpClient(), unconfiguredOptions);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billingService = new BillingService(db, new TaxService(), auditService, null);

        var controller = new PaymentWebhookController(db, billingService, cashfreeService, auditService);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"data\":{}}"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var result = await controller.HandleCashfreeWebhook();
        var statusResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, statusResult.StatusCode);
    }

    [Fact]
    public async Task ProfileController_WhenPropertyHasNoProfile_DoesNotLeakFlagshipProfile()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        // Flagship profile for Property 1
        db.CompanyProfiles.Add(new CompanyProfile
        {
            PropertyId = 1,
            HotelName = "Sharann Luxury Palace",
            Address = "1 Palace Gates",
            GstNo = "08AAAAA0000A1Z5",
            PanNo = "AAAAA0000A",
            ContactNo = "9876543210"
        });
        await db.SaveChangesAsync();

        var configService = new PropertyConfigurationService(db);
        // TenantContext selects Property 2 (which has no profile in db yet)
        var ctxProp2 = new FakeTenantContext(1, 2, new[] { 2 });
        var controller = new ProfileController(db, configService, ctxProp2);

        var indexRes = await controller.Index();
        var view = Assert.IsType<ViewResult>(indexRes);
        var profile = Assert.IsType<CompanyProfile>(view.Model);

        Assert.Equal(2, profile.PropertyId);
        // Must NOT leak Property 1's GSTIN, address, or phone
        Assert.NotEqual("08AAAAA0000A1Z5", profile.GstNo);
        Assert.NotEqual("1 Palace Gates", profile.Address);
        Assert.NotEqual("9876543210", profile.ContactNo);
    }

    [Fact]
    public async Task TransportController_ValetRevenueToday_OnlyAggregatesCurrentProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var today = DateTime.UtcNow.Date;

        // Property 1 stay & folio
        var stay1 = new CheckIn { PropertyId = 1, RoomId = 101, GuestName = "Guest 1", MobileNo = "111", IdentityProof = "ID1", Remarks = "VIP", CheckInDate = today, CheckOutDate = today.AddDays(1) };
        var stay2 = new CheckIn { PropertyId = 2, RoomId = 201, GuestName = "Guest 2", MobileNo = "222", IdentityProof = "ID2", Remarks = "VIP", CheckInDate = today, CheckOutDate = today.AddDays(1) };
        db.CheckIns.AddRange(stay1, stay2);
        await db.SaveChangesAsync();

        var folio1 = new Folio { CheckInId = stay1.Id, GuestName = "Guest 1" };
        var folio2 = new Folio { CheckInId = stay2.Id, GuestName = "Guest 2" };
        db.Folios.AddRange(folio1, folio2);
        await db.SaveChangesAsync();

        // 500 valet in Prop 1, 800 valet in Prop 2
        var item1 = new FolioItem { FolioId = folio1.Id, Type = FolioItemType.Valet, Description = "Valet Fee", Quantity = 1, UnitPrice = 500m, NetAmount = 500m, PostedAt = DateTime.UtcNow };
        var item2 = new FolioItem { FolioId = folio2.Id, Type = FolioItemType.Valet, Description = "Valet Fee", Quantity = 1, UnitPrice = 800m, NetAmount = 800m, PostedAt = DateTime.UtcNow };
        db.FolioItems.AddRange(item1, item2);
        await db.SaveChangesAsync();

        var configService = new PropertyConfigurationService(db);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioLedger = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance, null);
        var folioPostingService = new FolioPostingService(db, folioLedger, auditService, NullLogger<FolioPostingService>.Instance);
        var valetService = new Dotnetdashboard.Application.Valet.ValetParkingService(db, folioPostingService, configService, NullLogger<Dotnetdashboard.Application.Valet.ValetParkingService>.Instance, auditService);
        var transportService = new Dotnetdashboard.Application.Transport.TransportService(db, configService, auditService, folioLedger, null, NullLogger<Dotnetdashboard.Application.Transport.TransportService>.Instance);

        var adminUser = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "admin-1"),
            new Claim(ClaimTypes.Role, "Admin")
        }, "TestAuth"));

        // Access Property 1
        var ctxProp1 = new FakeTenantContext(1, 1, new[] { 1 });
        var controllerProp1 = new TransportController(db, transportService, valetService, configService, NullLogger<TransportController>.Instance, ctxProp1);
        controllerProp1.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = adminUser } };

        var res1 = await controllerProp1.Index();
        var view1 = Assert.IsType<ViewResult>(res1);
        var model1 = Assert.IsType<Dotnetdashboard.ViewModels.Mobility.MobilityDashboardViewModel>(view1.Model);

        Assert.Equal(500m, model1.ValetRevenueToday);

        // Access Property 2
        var ctxProp2 = new FakeTenantContext(1, 2, new[] { 2 });
        var controllerProp2 = new TransportController(db, transportService, valetService, configService, NullLogger<TransportController>.Instance, ctxProp2);
        controllerProp2.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = adminUser } };

        var res2 = await controllerProp2.Index();
        var view2 = Assert.IsType<ViewResult>(res2);
        var model2 = Assert.IsType<Dotnetdashboard.ViewModels.Mobility.MobilityDashboardViewModel>(view2.Model);

        Assert.Equal(800m, model2.ValetRevenueToday);
    }
}
