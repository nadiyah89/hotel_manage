using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class OwnerIntelligenceTests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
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

        if (!await db.HotelBusinessDates.AnyAsync())
        {
            db.HotelBusinessDates.Add(new HotelBusinessDate
            {
                Id = 1,
                CurrentBusinessDate = new DateTime(2026, 9, 17),
                IsOpen = true,
                OpenedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return (db, connection);
    }

    private static (DashboardController Controller, OwnerDashboardService OwnerSvc, ApplicationDbContext Db, SqliteConnection Conn) CreateController(ApplicationDbContext db, SqliteConnection conn, ITenantContext? tenantContext = null, bool withPortfolio = false)
    {
        var managerCmdSvc = new ManagerCommandCenterService(db);
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var nightAuditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var commandCenterReadSvc = new CommandCenterReadService(db, managerCmdSvc, configSvc, nightAuditSvc);
        var billingSvc = new Dotnetdashboard.Application.Billing.BillingService(db);
        var immersiveRoomSvc = new ImmersiveRoomService(db, billingSvc);
        var ownerDashboardSvc = new OwnerDashboardService(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new RoomCleaningStatusService(db, audit);
        var tasks = new HousekeepingTaskService(db, cleaning, audit, NullLogger<HousekeepingTaskService>.Instance);
        var controller = new DashboardController(commandCenterReadSvc, immersiveRoomSvc, ownerDashboardSvc,
            tenantContext, withPortfolio ? db : null, withPortfolio ? new OwnerPortfolioService(db) : null,
            withPortfolio ? tasks : null);
        return (controller, ownerDashboardSvc, db, conn);
    }

    private sealed class SelectedPropertyContext(int propertyId, int tenantId = 1) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, "Test tenant", "Selected hotel", false, new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int requestedId, CancellationToken cancellationToken = default) =>
            Task.FromResult(requestedId == propertyId);

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetTenantId == tenantId);

        public Task SelectPropertyAsync(int requestedId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static void SetUserRole(Controller controller, string role, string? userId = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, "TestUser"),
            new(ClaimTypes.Role, role)
        };
        if (userId != null) claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
        var identity = new ClaimsIdentity(claims, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());
    }

    [Fact]
    public async Task PortfolioMaintenanceReview_RejectsForeignTenant_AndUsesExistingApprovalFlow()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var tenant = new Tenant { TenantCode = "APPROVAL-A", Name = "Group A" };
            var foreignTenant = new Tenant { TenantCode = "APPROVAL-B", Name = "Group B" };
            db.Tenants.AddRange(tenant, foreignTenant);
            await db.SaveChangesAsync();
            var hotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "APPROVAL-HOTEL-A", Name = "Hotel A" };
            var secondHotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "APPROVAL-HOTEL-A2", Name = "Hotel A2" };
            var foreignHotel = new HotelProperty { TenantId = foreignTenant.Id, PropertyCode = "APPROVAL-HOTEL-B", Name = "Hotel B" };
            db.HotelProperties.AddRange(hotel, secondHotel, foreignHotel);
            await db.SaveChangesAsync();
            var rooms = new[]
            {
                new Room { PropertyId = hotel.Id, Name = "A1" },
                new Room { PropertyId = foreignHotel.Id, Name = "B1" },
                new Room { PropertyId = secondHotel.Id, Name = "A2" }
            };
            db.Room.AddRange(rooms);
            await db.SaveChangesAsync();
            var tasks = new[]
            {
                new HousekeepingTask { RoomId = rooms[0].ID, TaskType = HousekeepingTaskType.Maintenance, Status = HousekeepingTaskStatus.Pending, Notes = "Repair A" },
                new HousekeepingTask { RoomId = rooms[1].ID, TaskType = HousekeepingTaskType.Maintenance, Status = HousekeepingTaskStatus.Pending, Notes = "Repair B" }
            };
            db.HousekeepingTasks.AddRange(tasks);
            var inspections = new[]
            {
                new HousekeepingTask { RoomId = rooms[0].ID, TaskType = HousekeepingTaskType.CheckOutCleaning, Status = HousekeepingTaskStatus.Completed, CompletedAt = DateTime.UtcNow },
                new HousekeepingTask { RoomId = rooms[1].ID, TaskType = HousekeepingTaskType.CheckOutCleaning, Status = HousekeepingTaskStatus.Completed, CompletedAt = DateTime.UtcNow },
                new HousekeepingTask { RoomId = rooms[2].ID, TaskType = HousekeepingTaskType.CheckOutCleaning, Status = HousekeepingTaskStatus.Completed, CompletedAt = DateTime.UtcNow }
            };
            db.HousekeepingTasks.AddRange(inspections);
            db.RoomOperations.AddRange(
                new RoomOperation { RoomId = rooms[0].ID, CleaningStatus = CleaningStatus.Inspected },
                new RoomOperation { RoomId = rooms[1].ID, CleaningStatus = CleaningStatus.Inspected },
                new RoomOperation { RoomId = rooms[2].ID, CleaningStatus = CleaningStatus.Inspected });
            var admin = new ApplicationUsers { UserName = "approval-admin", TenantId = tenant.Id };
            db.Users.Add(admin);
            await db.SaveChangesAsync();

            var (controller, _, _, _) = CreateController(db, conn,
                new SelectedPropertyContext(hotel.Id, tenant.Id), withPortfolio: true);
            SetUserRole(controller, "ClientAdmin", admin.Id);

            Assert.IsType<ForbidResult>(await controller.ReviewPortfolioMaintenance(tasks[1].Id, true));
            Assert.Equal(HousekeepingTaskStatus.Pending, tasks[1].Status);

            Assert.IsType<ForbidResult>(await controller.ReviewPortfolioInspection(inspections[1].Id, true, null));
            Assert.Equal(HousekeepingTaskStatus.Completed, inspections[1].Status);
            Assert.IsType<BadRequestObjectResult>(await controller.ReviewPortfolioInspection(inspections[0].Id, false, null));
            Assert.Equal(HousekeepingTaskStatus.Completed, inspections[0].Status);
            Assert.IsType<RedirectToActionResult>(await controller.ReviewPortfolioInspection(inspections[0].Id, true, null));
            Assert.Equal(HousekeepingTaskStatus.Inspected, inspections[0].Status);
            Assert.Equal(CleaningStatus.Clean, (await db.RoomOperations.FindAsync(rooms[0].ID))!.CleaningStatus);
            Assert.IsType<NotFoundResult>(await controller.ReviewPortfolioInspection(inspections[0].Id, true, null));
            Assert.IsType<RedirectToActionResult>(await controller.ReviewPortfolioInspection(inspections[2].Id, true, null));
            Assert.Equal(HousekeepingTaskStatus.Inspected, inspections[2].Status);
            Assert.Equal(CleaningStatus.Clean, (await db.RoomOperations.FindAsync(rooms[2].ID))!.CleaningStatus);

            Assert.IsType<RedirectToActionResult>(await controller.ReviewPortfolioMaintenance(tasks[0].Id, false));
            Assert.Equal(HousekeepingTaskStatus.Cancelled, tasks[0].Status);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboard_DoesNotMixCorporateReceivablesAcrossHotels()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            db.CorporateAccounts.AddRange(
                new CorporateAccount { PropertyId = 1, CompanyName = "A Corp", CurrentOutstandingArBalance = 100m },
                new CorporateAccount { PropertyId = 2, CompanyName = "B Corp", CurrentOutstandingArBalance = 900m });
            db.CityLedgerInvoices.AddRange(
                new CityLedgerInvoice { PropertyId = 1, CompanyName = "A Corp", InvoiceNumber = "A-1", TotalAmount = 50m, DueDate = DateTime.UtcNow.AddDays(-1) },
                new CityLedgerInvoice { PropertyId = 2, CompanyName = "B Corp", InvoiceNumber = "B-1", TotalAmount = 500m, DueDate = DateTime.UtcNow.AddDays(-1) });
            await db.SaveChangesAsync();

            var dashboard = await new OwnerDashboardService(db).GetDashboardAsync(1);

            Assert.Equal(100m, dashboard.CorporateCreditExposure);
            Assert.Equal(50m, dashboard.CorporateAROverdue);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerPortfolio_IsVisibleOnlyToItsGroupAdmin()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var tenant = new Tenant { TenantCode = "PORTFOLIO-ROLE", Name = "Owner group" };
            var otherTenant = new Tenant { TenantCode = "PORTFOLIO-OTHER", Name = "Other group" };
            db.Tenants.AddRange(tenant, otherTenant);
            await db.SaveChangesAsync();
            var hotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "ROLE-HOTEL", Name = "Role hotel" };
            var secondHotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "ROLE-SECOND", Name = "Second hotel" };
            db.HotelProperties.AddRange(hotel, secondHotel);
            var admin = new ApplicationUsers { UserName = "groupadmin", TenantId = tenant.Id };
            var outsider = new ApplicationUsers { UserName = "outsider", TenantId = otherTenant.Id };
            db.Users.AddRange(admin, outsider);
            await db.SaveChangesAsync();
            db.UserPropertyAccesses.Add(new UserPropertyAccess
            {
                TenantId = tenant.Id,
                PropertyId = hotel.Id,
                UserId = admin.Id,
                AccessRole = UserPropertyAccessRole.PropertyManager,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var context = new SelectedPropertyContext(hotel.Id, tenant.Id);
            var (groupController, _, _, _) = CreateController(db, conn, context, withPortfolio: true);
            SetUserRole(groupController, "ClientAdmin", admin.Id);
            var groupModel = Assert.IsType<CommandCenterViewModel>(Assert.IsType<ViewResult>(
                await groupController.Index(view: "owner")).Model);
            Assert.Equal(2, groupModel.OwnerPortfolio!.Properties.Count);

            var secondHotelModel = Assert.IsType<CommandCenterViewModel>(Assert.IsType<ViewResult>(
                await groupController.Index(view: "owner", propertyId: secondHotel.Id)).Model);
            Assert.Equal(secondHotel.Id, secondHotelModel.OwnerDashboard?.PropertyId);

            var export = Assert.IsType<FileContentResult>(
                await groupController.ExportOwnerPortfolio(propertyId: hotel.Id));
            var csv = System.Text.Encoding.UTF8.GetString(export.FileContents);
            Assert.Contains("Role hotel", csv);
            Assert.Contains("Second hotel", csv);
            Assert.DoesNotContain("Other group", csv);
            Assert.Equal("text/csv; charset=utf-8", export.ContentType);

            var (managerController, _, _, _) = CreateController(db, conn, context, withPortfolio: true);
            SetUserRole(managerController, "Manager", admin.Id);
            var managerModel = Assert.IsType<CommandCenterViewModel>(Assert.IsType<ViewResult>(
                await managerController.Index(view: "owner")).Model);
            Assert.Null(managerModel.OwnerPortfolio);
            Assert.IsType<ForbidResult>(await managerController.ExportOwnerPortfolio(propertyId: hotel.Id));

            var (outsiderController, _, _, _) = CreateController(db, conn, context, withPortfolio: true);
            SetUserRole(outsiderController, "ClientAdmin", outsider.Id);
            Assert.IsType<ForbidResult>(await outsiderController.Index(view: "owner"));
            Assert.IsType<ForbidResult>(await outsiderController.ExportOwnerPortfolio(propertyId: hotel.Id));
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboard_UsesOwnHotelName_WhenPropertyProfileIsMissing()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var tenant = new Tenant { TenantCode = "OWNER-NAME", Name = "Owner group", Status = TenantStatus.Active };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();

            var first = new HotelProperty { TenantId = tenant.Id, PropertyCode = "OWNER-A", Name = "Hotel A", Status = TenantStatus.Active };
            var second = new HotelProperty { TenantId = tenant.Id, PropertyCode = "OWNER-B", Name = "Hotel B", Status = TenantStatus.Active };
            db.HotelProperties.AddRange(first, second);
            await db.SaveChangesAsync();
            db.CompanyProfiles.Add(new CompanyProfile { PropertyId = first.Id, HotelName = "Hotel A Profile" });
            await db.SaveChangesAsync();

            var dashboard = await new OwnerDashboardService(db).GetDashboardAsync(second.Id);

            Assert.Equal("Hotel B", dashboard.PropertyName);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboard_UsesSelectedProperty_WhenNoPropertyIdIsSpecified()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _, _) = CreateController(db, conn, new SelectedPropertyContext(2));
            SetUserRole(controller, "Manager");

            var result = await controller.Index(view: "owner");
            var model = Assert.IsType<CommandCenterViewModel>(Assert.IsType<ViewResult>(result).Model);

            Assert.Equal(2, model.OwnerDashboard?.PropertyId);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dashboard_WhenViewIsOwner_AdminRole_Allowed()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _, _) = CreateController(db, conn);
            SetUserRole(controller, "Admin");

            var result = await controller.Index(view: "owner");
            var viewResult = Assert.IsType<ViewResult>(result);
            var model = Assert.IsType<CommandCenterViewModel>(viewResult.Model);

            Assert.Equal("owner", model.ActiveMode);
            Assert.NotNull(model.OwnerDashboard);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dashboard_WhenViewIsOwner_ManagerRole_Allowed()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _, _) = CreateController(db, conn);
            SetUserRole(controller, "Manager");

            var result = await controller.Index(view: "owner");
            var viewResult = Assert.IsType<ViewResult>(result);
            var model = Assert.IsType<CommandCenterViewModel>(viewResult.Model);

            Assert.Equal("owner", model.ActiveMode);
            Assert.NotNull(model.OwnerDashboard);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dashboard_WhenViewIsOwner_FrontDeskRole_Forbid()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _, _) = CreateController(db, conn);
            SetUserRole(controller, "FrontDesk");

            var result = await controller.Index(view: "owner");
            Assert.IsType<ForbidResult>(result);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dashboard_WhenViewIsOwner_HousekeepingRole_Forbid()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var (controller, _, _, _) = CreateController(db, conn);
            SetUserRole(controller, "Housekeeping");

            var result = await controller.Index(view: "owner");
            Assert.IsType<ForbidResult>(result);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboardService_CalculatesDepartmentalRevenue_FromAuthoritativeFolioItems()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var businessDate = new DateTime(2026, 9, 17);
            db.CheckIns.Add(new CheckIn { Id = 1, GuestName = "Guest", RoomId = 101, CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1) });
            db.Folios.Add(new Folio { Id = 1, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open, OpenedAt = businessDate });
            db.FolioItems.AddRange(
                new FolioItem { FolioId = 1, Description = "Room Night", NetAmount = 12000m, Type = "RoomCharge", PostedAt = businessDate.AddHours(10), IsVoided = false, PostedBy = "System" },
                new FolioItem { FolioId = 1, Description = "Restaurant Dinner", NetAmount = 3500m, Type = "Food", PostedAt = businessDate.AddHours(14), IsVoided = false, PostedBy = "System" },
                new FolioItem { FolioId = 1, Description = "Spa Therapy", NetAmount = 4000m, Type = "Spa", PostedAt = businessDate.AddHours(16), IsVoided = false, PostedBy = "System" },
                new FolioItem { FolioId = 1, Description = "Voided Charge", NetAmount = 9999m, Type = "RoomCharge", PostedAt = businessDate.AddHours(11), IsVoided = true, PostedBy = "System" } // Should be ignored
            );
            await db.SaveChangesAsync();

            var service = new OwnerDashboardService(db);
            var dashboard = await service.GetDashboardAsync(1, businessDate, "today");

            Assert.Equal(12000m, dashboard.RoomRevenue);
            Assert.Equal(3500m, dashboard.FoodRevenue);
            Assert.Equal(4000m, dashboard.OtherRevenue);
            Assert.Equal(19500m, dashboard.RoomRevenue + dashboard.FoodRevenue + dashboard.OtherRevenue);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboardService_CalculatesTenderSettlements_FromAuthoritativeStayPayments()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var businessDate = new DateTime(2026, 9, 17);
            db.CheckIns.Add(new CheckIn { Id = 1, GuestName = "Guest", RoomId = 101, CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1) });
            db.StayPayments.AddRange(
                new StayPayment { CheckInId = 1, Amount = 5000m, Method = "Cash", CreatedAt = businessDate.AddHours(9), SettledAt = businessDate.AddHours(9), Reference = "CSH-1", Status = "Settled" },
                new StayPayment { CheckInId = 1, Amount = 7000m, Method = "Card", CreatedAt = businessDate.AddHours(11), SettledAt = businessDate.AddHours(11), Reference = "CRD-1", Status = "Settled" },
                new StayPayment { CheckInId = 1, Amount = 3500m, Method = "UPI", CreatedAt = businessDate.AddHours(15), SettledAt = businessDate.AddHours(15), Reference = "UPI-1", Status = "Settled" },
                new StayPayment { CheckInId = 1, Amount = 1500m, Method = "BankTransfer", CreatedAt = businessDate.AddHours(16), SettledAt = businessDate.AddHours(16), Reference = "BNK-1", Status = "Settled" }
            );
            await db.SaveChangesAsync();

            var service = new OwnerDashboardService(db);
            var dashboard = await service.GetDashboardAsync(1, businessDate, "today");

            Assert.Equal(5000m, dashboard.CashCollected);
            Assert.Equal(7000m, dashboard.CardCollected);
            Assert.Equal(3500m, dashboard.UpiCollected);
            Assert.Equal(1500m, dashboard.OtherTenderCollected);
            Assert.Equal(17000m, dashboard.PaymentsCollected);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboardService_UsesSettledAtBusinessDate_ForTenderSettlements()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var businessDate = new DateTime(2026, 9, 17);
            db.CheckIns.Add(new CheckIn { Id = 1, GuestName = "Guest", RoomId = 101, CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1) });
            db.StayPayments.AddRange(
                new StayPayment
                {
                    CheckInId = 1,
                    Amount = 5100m,
                    Method = PaymentMethod.Card,
                    CreatedAt = businessDate.AddDays(2).AddHours(1),
                    SettledAt = businessDate.AddHours(23),
                    Reference = "CARD-BIZ-1",
                    Status = PaymentStatus.Settled
                },
                new StayPayment
                {
                    CheckInId = 1,
                    Amount = 999m,
                    Method = PaymentMethod.Cash,
                    CreatedAt = businessDate.AddHours(9),
                    SettledAt = businessDate.AddDays(-1).AddHours(23),
                    Reference = "CASH-OLD-BIZ",
                    Status = PaymentStatus.Settled
                })
            ;
            await db.SaveChangesAsync();

            var service = new OwnerDashboardService(db);
            var dashboard = await service.GetDashboardAsync(1, businessDate, "today");

            Assert.Equal(5100m, dashboard.PaymentsCollected);
            Assert.Equal(5100m, dashboard.CardCollected);
            Assert.Equal(0m, dashboard.CashCollected);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboardService_CalculatesUSALI_Canonical_ADR_And_RevPAR()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var businessDate = new DateTime(2026, 9, 17);
            db.CheckIns.AddRange(
                new CheckIn { Id = 1, GuestName = "Guest 1", RoomId = 101, CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1) },
                new CheckIn { Id = 2, GuestName = "Guest 2", RoomId = 102, CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1) }
            );
            db.Folios.AddRange(
                new Folio { Id = 1, CheckInId = 1, GuestName = "Guest 1", Status = FolioStatus.Open, OpenedAt = businessDate },
                new Folio { Id = 2, CheckInId = 2, GuestName = "Guest 2", Status = FolioStatus.Open, OpenedAt = businessDate }
            );
            // 4 rooms total
            db.Room.AddRange(
                new Room { ID = 101, Name = "101", RoomType = "Deluxe", Price = 10000, Floor = 1 },
                new Room { ID = 102, Name = "102", RoomType = "Deluxe", Price = 10000, Floor = 1 },
                new Room { ID = 103, Name = "103", RoomType = "Deluxe", Price = 10000, Floor = 1 },
                new Room { ID = 104, Name = "104", RoomType = "Deluxe", Price = 10000, Floor = 1 }
            );
            // 2 occupied rooms with room charges totaling 20,000 for 2 room nights
            db.FolioItems.AddRange(
                new FolioItem { FolioId = 1, NetAmount = 10000m, Type = "RoomCharge", Quantity = 1, PostedAt = businessDate.AddHours(10), IsVoided = false, PostedBy = "System", Description = "Room 101" },
                new FolioItem { FolioId = 2, NetAmount = 10000m, Type = "RoomCharge", Quantity = 1, PostedAt = businessDate.AddHours(10), IsVoided = false, PostedBy = "System", Description = "Room 102" }
            );
            await db.SaveChangesAsync();

            var service = new OwnerDashboardService(db);
            var dashboard = await service.GetDashboardAsync(1, businessDate, "today");

            // ADR = RoomRevenue / EffectiveRoomNights = 20000 / 2 = 10000
            Assert.Equal(10000m, dashboard.ADR);
            // RevPAR = RoomRevenue / TotalAvailableRoomNights = 20000 / 4 = 5000
            Assert.Equal(5000m, dashboard.RevPAR);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerDashboardService_YesterdayDepartures_QueriesDepartedAtCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        try
        {
            var businessDate = new DateTime(2026, 9, 17);
            var yesterday = businessDate.AddDays(-1);

            db.CheckIns.Add(new CheckIn
            {
                Id = 10,
                GuestName = "Departed Guest Yesterday",
                RoomId = 101,
                CheckInDate = yesterday.AddDays(-2),
                CheckOutDate = yesterday
            });

            db.StayDepartures.Add(new StayDeparture
            {
                CheckInId = 10,
                DepartedAt = yesterday.AddHours(11),
                RecordedBy = "System"
            });
            await db.SaveChangesAsync();

            var service = new OwnerDashboardService(db);
            var yesterdayDashboard = await service.GetDashboardAsync(1, businessDate, "yesterday");

            Assert.Equal(1, yesterdayDashboard.DeparturesToday);
        }
        finally
        {
            await conn.DisposeAsync();
        }
    }
}
