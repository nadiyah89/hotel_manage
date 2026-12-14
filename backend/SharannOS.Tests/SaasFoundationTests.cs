using System.Security.Claims;
using Dotnetdashboard.Application.Concierge;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Crm;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Luggage;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Transport;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Application.Valet;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Wellness;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace SharannOS.Tests;

public class SaasFoundationTests
{
    private sealed class FakeTenantContext(int tenantId, int propertyId, IReadOnlyList<int>? permitted = null, bool platform = false) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", platform, permitted ?? new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || (permitted ?? new[] { propertyId }).Contains(targetPropertyId));

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default)
        {
            if (!platform && !(permitted ?? new[] { propertyId }).Contains(targetPropertyId))
            {
                throw new UnauthorizedAccessException();
            }

            return Task.CompletedTask;
        }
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
        return (db, connection);
    }

    [Fact]
    public async Task SchemaUpgrader_CreatesDefaultTenantAndProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var tenant = await db.Tenants.SingleAsync(t => t.Id == 1);
        var property = await db.HotelProperties.SingleAsync(p => p.Id == 1);

        Assert.Equal("SHARANN-DEMO", tenant.TenantCode);
        Assert.Equal(tenant.Id, property.TenantId);
        Assert.Equal("SHARANN-PALACE", property.PropertyCode);
    }

    [Fact]
    public async Task TenantContext_ResolvesSelectedPropertyFromServerSideMembership()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = CreateServices(connection);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "TENANT-A", Name = "Tenant A" });
        db.HotelProperties.AddRange(
            new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "Tenant A Palace" },
            new HotelProperty { Id = 3, TenantId = 2, PropertyCode = "A2", Name = "Tenant A Retreat" },
            new HotelProperty { Id = 4, TenantId = 1, PropertyCode = "B1", Name = "Tenant B Hotel" });
        await db.SaveChangesAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var user = new ApplicationUsers
        {
            UserName = "clientadmin-a@test.local",
            Email = "clientadmin-a@test.local",
            TenantId = 2,
            LastSelectedPropertyId = 3,
            EmailConfirmed = true
        };
        var create = await userManager.CreateAsync(user);
        Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(e => e.Description)));

        db.UserPropertyAccesses.AddRange(
            new UserPropertyAccess { UserId = user.Id, TenantId = 2, PropertyId = 2, AccessRole = UserPropertyAccessRole.ClientAdmin },
            new UserPropertyAccess { UserId = user.Id, TenantId = 2, PropertyId = 3, AccessRole = UserPropertyAccessRole.ClientAdmin });
        await db.SaveChangesAsync();

        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        http.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimTypes.Name, user.Email!)
            }, "TestAuth"))
        };

        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var current = await context.GetCurrentAsync();

        Assert.Equal(2, current.TenantId);
        Assert.Equal(3, current.PropertyId);
        Assert.True(await context.CanAccessPropertyAsync(2));
        Assert.True(await context.CanAccessPropertyAsync(3));
        Assert.False(await context.CanAccessPropertyAsync(4));
        Assert.True(await context.CanAccessTenantAsync(2));
        Assert.False(await context.CanAccessTenantAsync(1));
    }

    [Fact]
    public async Task TenantContext_RejectsUnauthorizedPropertySelection()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = CreateServices(connection);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "TENANT-A", Name = "Tenant A" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "Tenant A Palace" });
        await db.SaveChangesAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var user = new ApplicationUsers { UserName = "manager@test.local", Email = "manager@test.local", TenantId = 2, EmailConfirmed = true };
        var create = await userManager.CreateAsync(user);
        Assert.True(create.Succeeded);

        db.UserPropertyAccesses.Add(new UserPropertyAccess { UserId = user.Id, TenantId = 2, PropertyId = 2, AccessRole = UserPropertyAccessRole.PropertyManager });
        await db.SaveChangesAsync();

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id)
            }, "TestAuth"))
        };

        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => context.SelectPropertyAsync(1));
    }

    [Fact]
    public async Task Reservations_ListAndMutations_AreScopedToCurrentProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.GuestBookings.AddRange(
            new GuestBooking { Id = 8001, PropertyId = 2, GuestName = "Tenant A Guest", MobileNo = "9000000001", Email = "a@test.local" },
            new GuestBooking { Id = 9001, PropertyId = 4, GuestName = "Tenant B Guest", MobileNo = "9000000002", Email = "b@test.local" });
        db.Room.AddRange(
            new Dotnetdashboard.Models.Room.Room { ID = 8201, PropertyId = 2, Name = "A-201", Status = 1, Price = 10000 },
            new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B-401", Status = 1, Price = 10000 });
        await db.SaveChangesAsync();

        var controller = CreateGuestBookingsController(db, new FakeTenantContext(2, 2));
        var result = Assert.IsType<ViewResult>(await controller.Index(null, null, null, null, null, null));
        var model = Assert.IsAssignableFrom<List<GuestBooking>>(result.Model);

        Assert.Single(model);
        Assert.Equal("Tenant A Guest", model[0].GuestName);

        var tamper = await controller.UpdateStatus(9001, BookingStatus.Confirmed);
        Assert.IsType<NotFoundResult>(tamper);
        Assert.Equal(BookingStatus.Pending, (await db.GuestBookings.SingleAsync(b => b.Id == 9001)).Status);
    }

    [Fact]
    public async Task Reservations_Create_IgnoresBrowserSuppliedPropertyId()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var controller = CreateGuestBookingsController(db, new FakeTenantContext(2, 2));
        var posted = new GuestBooking
        {
            GuestName = "Posted Property Tamper",
            MobileNo = "9000000099",
            Email = "posted@test.local",
            PropertyId = 4,
            CheckInDate = DateTime.Today.AddDays(1),
            CheckOutDate = DateTime.Today.AddDays(2)
        };

        var result = await controller.CreateBooking(posted);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = await db.GuestBookings.SingleAsync(b => b.GuestName == "Posted Property Tamper");
        Assert.Equal(2, saved.PropertyId);
    }

    [Fact]
    public async Task RoomInventory_ListAndDirectViews_AreScopedToSelectedProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.AddRange(
            new Dotnetdashboard.Models.Room.Room { ID = 8201, PropertyId = 2, Name = "A1-201", Status = 1, Price = 10000 },
            new Dotnetdashboard.Models.Room.Room { ID = 8301, PropertyId = 3, Name = "A2-301", Status = 1, Price = 10000 },
            new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B1-401", Status = 1, Price = 10000 });
        await db.SaveChangesAsync();

        var controller = new ManageRoomController(db, new FakeWebHostEnvironment(), new FakeTenantContext(2, 2));
        var result = Assert.IsType<ViewResult>(await controller.Index());
        var rooms = Assert.IsAssignableFrom<List<Dotnetdashboard.Models.Room.Room>>(result.Model);

        Assert.Single(rooms);
        Assert.Equal(8201, rooms[0].ID);
        Assert.IsType<NotFoundResult>(await controller.View(8301));
        Assert.IsType<NotFoundResult>(await controller.View(9401));
    }

    [Fact]
    public async Task PropertySwitcher_DeniesSameTenantAndCrossTenantUnauthorizedPropertySelection()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "TENANT-A", Name = "Tenant A" });
        db.HotelProperties.AddRange(
            new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "Property A1" },
            new HotelProperty { Id = 3, TenantId = 2, PropertyCode = "A2", Name = "Property A2" },
            new HotelProperty { Id = 4, TenantId = 1, PropertyCode = "B1", Name = "Property B1" });
        await db.SaveChangesAsync();

        var controller = new PropertySwitcherController(db, new FakeTenantContext(2, 2, new[] { 2 }));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        Assert.IsType<ForbidResult>(await controller.Switch(3));
        Assert.IsType<ForbidResult>(await controller.Switch(4));
    }

    [Fact]
    public async Task PropertySwitcher_AllowsMultiPropertyUserWithinTenant()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "TENANT-A", Name = "Tenant A" });
        db.HotelProperties.Add(new HotelProperty { Id = 3, TenantId = 2, PropertyCode = "A2", Name = "Property A2" });
        await db.SaveChangesAsync();

        var controller = new PropertySwitcherController(db, new FakeTenantContext(2, 2, new[] { 2, 3 }));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = Assert.IsType<RedirectToActionResult>(await controller.Switch(3));
        Assert.Equal("Index", result.ActionName);
        Assert.Equal("Dashboard", result.ControllerName);
    }

    [Fact]
    public async Task GuestServicesBatch_ServiceBoundaries_DenyForeignPropertyIds()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.AddRange(
            new Dotnetdashboard.Models.Room.Room { ID = 8201, PropertyId = 2, Name = "A1-201", Status = 1 },
            new Dotnetdashboard.Models.Room.Room { ID = 8301, PropertyId = 3, Name = "A2-301", Status = 1 },
            new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B1-401", Status = 1 });
        db.CheckIns.AddRange(
            new CheckIn { Id = 8201, PropertyId = 2, RoomId = 8201, GuestName = "A1 Guest", MobileNo = "9001", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) },
            new CheckIn { Id = 8301, PropertyId = 3, RoomId = 8301, GuestName = "A2 Guest", MobileNo = "9002", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) },
            new CheckIn { Id = 9401, PropertyId = 4, RoomId = 9401, GuestName = "B1 Guest", MobileNo = "9003", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) });
        db.GuestServiceRequests.AddRange(
            new GuestServiceRequest { Id = 8201, CheckInId = 8201, RoomId = 8201, GuestName = "A1 Guest", Description = "A1 request" },
            new GuestServiceRequest { Id = 8301, CheckInId = 8301, RoomId = 8301, GuestName = "A2 Guest", Description = "A2 request" },
            new GuestServiceRequest { Id = 9401, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Guest", Description = "B1 request" });
        db.ConciergeRequests.AddRange(
            new ConciergeRequest { Id = 8201, StayId = 8201, RoomId = 8201, GuestName = "A1 Guest", Description = "A1 concierge" },
            new ConciergeRequest { Id = 8301, StayId = 8301, RoomId = 8301, GuestName = "A2 Guest", Description = "A2 concierge" });
        db.TransportBookings.AddRange(
            new TransportBooking { Id = 8201, CheckInId = 8201, RoomId = 8201, GuestName = "A1 Guest", PickupLocation = "Lobby", DropLocation = "Airport" },
            new TransportBooking { Id = 9401, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Guest", PickupLocation = "Lobby", DropLocation = "Airport" });
        db.LuggageRecords.AddRange(
            new LuggageRecord { Id = 8201, CheckInId = 8201, RoomId = 8201, GuestName = "A1 Guest", TagReference = "A1-BAG" },
            new LuggageRecord { Id = 8301, CheckInId = 8301, RoomId = 8301, GuestName = "A2 Guest", TagReference = "A2-BAG" });
        db.WakeUpCalls.AddRange(
            new WakeUpCall { Id = 8201, CheckInId = 8201, RoomId = 8201, GuestName = "A1 Guest", RoomName = "A1-201" },
            new WakeUpCall { Id = 9401, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Guest", RoomName = "B1-401" });
        await db.SaveChangesAsync();

        var guestRequests = new GuestRequestService(db);
        Assert.Null(await guestRequests.AcknowledgeAsync(8201, propertyId: 2));
        Assert.Equal("Request not found.", await guestRequests.AcknowledgeAsync(8301, propertyId: 2));
        Assert.Equal("Request not found.", await guestRequests.AcknowledgeAsync(9401, propertyId: 2));

        var concierge = new ConciergeService(db);
        Assert.Null(await concierge.StartProgressAsync(8201, propertyId: 2));
        Assert.Equal("Concierge request not found.", await concierge.StartProgressAsync(8301, propertyId: 2));

        var transport = new TransportService(db, NullLogger<TransportService>.Instance);
        Assert.Null(await transport.CancelTransportAsync(8201, "Guest changed plans", propertyId: 2));
        Assert.Equal("Transport booking not found.", await transport.CancelTransportAsync(9401, "Foreign property", propertyId: 2));

        var luggage = new LuggageService(db);
        Assert.Null(await luggage.MarkInTransitAsync(8201, "Bell A", propertyId: 2));
        Assert.Equal("Luggage record not found.", await luggage.MarkInTransitAsync(8301, "Bell A", propertyId: 2));

        var wake = new WakeUpCallService(db);
        Assert.Null(await wake.CancelCallAsync(8201, propertyId: 2));
        Assert.Equal("Wake-up call not found.", await wake.CancelCallAsync(9401, propertyId: 2));
    }

    [Fact]
    public async Task GuestProfiles_AreTenantScopedAcrossSharedGuestIdentifiers()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var crm = new GuestCrmService(db);

        var tenantAProfile = await crm.GetOrCreateProfileAsync(
            "Shared VIP",
            "+91 9000000001",
            "shared.vip@test.local",
            tenantId: 2);

        var sameTenantLookup = await crm.GetOrCreateProfileAsync(
            "Shared VIP A2",
            "+91 9000000001",
            "shared.vip@test.local",
            tenantId: 2);

        var tenantBProfile = await crm.GetOrCreateProfileAsync(
            "Shared VIP B1",
            "+91 9000000001",
            "shared.vip@test.local",
            tenantId: 4);

        Assert.Equal(tenantAProfile.Id, sameTenantLookup.Id);
        Assert.NotEqual(tenantAProfile.Id, tenantBProfile.Id);
        Assert.NotNull(await crm.GetGuestFacingDossierAsync(tenantAProfile.Id, tenantId: 2));
        Assert.Null(await crm.GetGuestFacingDossierAsync(tenantAProfile.Id, tenantId: 4));
        Assert.Equal(2, tenantAProfile.TenantId);
        Assert.Equal(4, tenantBProfile.TenantId);
    }

    [Fact]
    public async Task GuestServiceChildParentSync_DoesNotMutateForeignParentRequests()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.AddRange(
            new Dotnetdashboard.Models.Room.Room { ID = 8201, PropertyId = 2, Name = "A1-201", Status = 1 },
            new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B1-401", Status = 1 });
        db.CheckIns.AddRange(
            new CheckIn { Id = 8201, PropertyId = 2, RoomId = 8201, GuestName = "A1 Guest", MobileNo = "9001", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) },
            new CheckIn { Id = 9401, PropertyId = 4, RoomId = 9401, GuestName = "B1 Guest", MobileNo = "9003", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) });
        db.GuestServiceRequests.AddRange(
            new GuestServiceRequest { Id = 9401, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Concierge Parent", Description = "B1 concierge parent", Status = GuestRequestStatus.New },
            new GuestServiceRequest { Id = 9402, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Transport Parent", Description = "B1 transport parent", Status = GuestRequestStatus.New },
            new GuestServiceRequest { Id = 9403, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Luggage Parent", Description = "B1 luggage parent", Status = GuestRequestStatus.New },
            new GuestServiceRequest { Id = 9404, CheckInId = 9401, RoomId = 9401, GuestName = "B1 Valet Parent", Description = "B1 valet parent", Status = GuestRequestStatus.New });
        db.ConciergeRequests.Add(new ConciergeRequest
        {
            Id = 8201,
            GuestServiceRequestId = 9401,
            StayId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            Description = "A1 concierge child"
        });
        db.TransportBookings.Add(new TransportBooking
        {
            Id = 8202,
            GuestServiceRequestId = 9402,
            CheckInId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            PickupLocation = "Lobby",
            DropLocation = "Airport",
            Status = "InProgress"
        });
        db.LuggageRecords.Add(new LuggageRecord
        {
            Id = 8203,
            GuestServiceRequestId = 9403,
            CheckInId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            TagReference = "A1-BAG",
            Status = "Stored"
        });
        db.ValetParkingRecords.Add(new ValetParkingRecord
        {
            Id = 8204,
            GuestServiceRequestId = 9404,
            CheckInId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            VehicleNumber = "DL01AA0001",
            Status = "DeliveredToPorch"
        });
        db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
        {
            Id = 8201,
            PropertyId = 2,
            EnableValetParking = true
        });
        await db.SaveChangesAsync();

        Assert.Null(await new ConciergeService(db).CompleteRequestAsync(8201, "Done", propertyId: 2));
        Assert.Null(await new TransportService(db, new PropertyConfigurationService(db)).CompleteTransportAsync(8202, propertyId: 2));
        Assert.Null(await new LuggageService(db).ReleaseToGuestAsync(8203, "Bell A", propertyId: 2));
        Assert.Null(await new ValetParkingService(db, null!, new PropertyConfigurationService(db)).MarkReturnedToGuestAsync(8204, propertyId: 2));

        var foreignParents = await db.GuestServiceRequests
            .Where(r => r.Id >= 9401 && r.Id <= 9404)
            .OrderBy(r => r.Id)
            .ToListAsync();

        Assert.All(foreignParents, parent =>
        {
            Assert.Equal(GuestRequestStatus.New, parent.Status);
            Assert.Null(parent.CompletedAt);
            Assert.Null(parent.LinkedEntityId);
        });
    }

    [Fact]
    public async Task GuestServiceFeatureGates_UseSelectedPropertyConfiguration()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.AddRange(
            new Dotnetdashboard.Models.Room.Room { ID = 8201, PropertyId = 2, Name = "A1-201", Status = 1 },
            new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B1-401", Status = 1 });
        db.CheckIns.AddRange(
            new CheckIn { Id = 8201, PropertyId = 2, RoomId = 8201, GuestName = "A1 Guest", MobileNo = "9001", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) },
            new CheckIn { Id = 9401, PropertyId = 4, RoomId = 9401, GuestName = "B1 Guest", MobileNo = "9003", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) });
        db.PropertyFeatureSettings.AddRange(
            new PropertyFeatureSettings { Id = 8202, PropertyId = 2, EnableTransportService = true, EnableValetParking = true },
            new PropertyFeatureSettings { Id = 9404, PropertyId = 4, EnableTransportService = false, EnableValetParking = false });
        await db.SaveChangesAsync();

        var config = new PropertyConfigurationService(db);
        var transport = new TransportService(db, config);
        var valet = new ValetParkingService(db, null!, config);

        await Assert.ThrowsAsync<InvalidOperationException>(() => transport.BookTransportAsync(new TransportBooking
        {
            CheckInId = 9401,
            RoomId = 9401,
            GuestName = "B1 Guest",
            PickupLocation = "Lobby",
            DropLocation = "Airport"
        }, propertyId: 4));

        var valetResult = await valet.IntakeVehicleAsync(new ValetParkingRecord
        {
            CheckInId = 9401,
            RoomId = 9401,
            GuestName = "B1 Guest",
            VehicleNumber = "MH01BB0001"
        }, propertyId: 4);

        var a1Transport = await transport.BookTransportAsync(new TransportBooking
        {
            CheckInId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            PickupLocation = "Lobby",
            DropLocation = "Airport"
        }, propertyId: 2);
        var a1Valet = await valet.IntakeVehicleAsync(new ValetParkingRecord
        {
            CheckInId = 8201,
            RoomId = 8201,
            GuestName = "A1 Guest",
            VehicleNumber = "DL01AA0001"
        }, propertyId: 2);

        Assert.Equal("Valet Parking module is disabled for this property.", valetResult.Error);
        Assert.NotNull(a1Transport);
        Assert.Null(a1Valet.Error);
        Assert.NotNull(a1Valet.Record);
    }

    [Fact]
    public async Task DiningOperations_BlockCrossPropertyOrderAndItemTampering()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.FoodOrders.AddRange(
            new FoodOrder { Id = 8201, PropertyId = 2, GuestName = "A1 Guest", MobileNo = "9001", Status = "New", TotalAmount = 500 },
            new FoodOrder { Id = 9401, PropertyId = 4, GuestName = "B1 Guest", MobileNo = "9002", Status = "New", TotalAmount = 900 });
        db.FoodOrderItems.AddRange(
            new FoodOrderItem { Id = 8201, FoodOrderId = 8201, FoodItemId = 8201, ItemName = "A1 Dish", Quantity = 1, Price = 500, Amount = 500, KitchenStatus = KitchenItemStatus.Queued },
            new FoodOrderItem { Id = 9401, FoodOrderId = 9401, FoodItemId = 9401, ItemName = "B1 Dish", Quantity = 1, Price = 900, Amount = 900, KitchenStatus = KitchenItemStatus.Queued });
        await db.SaveChangesAsync();

        var service = new RoomServiceWorkflowService(db, null!, NullLogger<RoomServiceWorkflowService>.Instance);

        var foreignOrder = await service.TransitionOrderStatusAsync(9401, "Accepted", propertyId: 2);
        var foreignItem = await service.TransitionItemStatusAsync(9401, KitchenItemStatus.Preparing, propertyId: 2);
        var allowed = await service.TransitionOrderStatusAsync(8201, "Accepted", propertyId: 2);

        Assert.Equal("Food order not found.", foreignOrder);
        Assert.Equal("Order item not found.", foreignItem.Error);
        Assert.Null(allowed);
        Assert.Equal("New", (await db.FoodOrders.SingleAsync(o => o.Id == 9401)).Status);
        Assert.Equal(KitchenItemStatus.Queued, (await db.FoodOrderItems.SingleAsync(i => i.Id == 9401)).KitchenStatus);
        Assert.Equal("Accepted", (await db.FoodOrders.SingleAsync(o => o.Id == 8201)).Status);
    }

    [Fact]
    public async Task DiningMenuManagement_DeniesForeignVenueMenuCategoryMutation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.DiningVenues.AddRange(
            new DiningVenue { Id = 8201, PropertyId = 2, Name = "A1 All Day", Code = "A1-ALL" },
            new DiningVenue { Id = 9401, PropertyId = 4, Name = "B1 All Day", Code = "B1-ALL" });
        db.DiningMenus.Add(new DiningMenu { Id = 9401, VenueId = 9401, Name = "B1 Menu", MealPeriod = "Dinner" });
        db.MenuCategories.Add(new MenuCategory { Id = 9401, MenuId = 9401, Name = "B1 Category" });
        db.FoodItems.Add(new FoodItem { Id = 9401, VenueId = 9401, MenuId = 9401, CategoryId = 9401, Name = "B1 Dish", Price = 900 });
        await db.SaveChangesAsync();

        var service = new MenuManagementService(db, NullLogger<MenuManagementService>.Instance);

        var toggleForeignVenue = await service.ToggleVenueActiveAsync(9401, propertyId: 2);
        var createForeignDish = await service.CreateFoodItemAsync(new FoodItem
        {
            Name = "A1 Browser Tamper",
            VenueId = 9401,
            MenuId = 9401,
            CategoryId = 9401,
            Price = 100
        }, propertyId: 2);
        var updateForeignDish = await service.UpdateFoodItemAsync(new FoodItem
        {
            Id = 9401,
            Name = "Tampered",
            VenueId = 9401,
            MenuId = 9401,
            CategoryId = 9401,
            Price = 1
        }, propertyId: 2);

        Assert.False(toggleForeignVenue);
        Assert.Equal("Selected dining venue is not available for this property.", createForeignDish.Error);
        Assert.Equal("Food item not found.", updateForeignDish.Error);
        Assert.Equal("B1 Dish", (await db.FoodItems.SingleAsync(i => i.Id == 9401)).Name);
    }

    [Fact]
    public async Task WellnessServices_BlockCrossPropertyBookingAndStatusTampering()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.PropertyFeatureSettings.AddRange(
            new PropertyFeatureSettings { Id = 8201, PropertyId = 2, EnableSpaModule = true, EnableSalonModule = true },
            new PropertyFeatureSettings { Id = 9401, PropertyId = 4, EnableSpaModule = true, EnableSalonModule = true });
        db.SpaServiceItems.AddRange(
            new SpaServiceItem { Id = 8201, PropertyId = 2, Name = "A1 Massage", Category = "Spa", Price = 2000, DurationMinutes = 60, IsActive = true },
            new SpaServiceItem { Id = 9401, PropertyId = 4, Name = "B1 Massage", Category = "Spa", Price = 3000, DurationMinutes = 60, IsActive = true });
        db.SpaBookings.Add(new SpaBooking
        {
            Id = 9401,
            PropertyId = 4,
            ServiceItemId = 9401,
            ServiceName = "B1 Massage",
            GuestName = "B1 Guest",
            Status = "Confirmed",
            ScheduledStartTime = DateTime.Today.AddHours(14),
            ScheduledEndTime = DateTime.Today.AddHours(15)
        });
        db.SalonServiceItems.Add(new SalonServiceItem { Id = 9401, PropertyId = 4, Name = "B1 Styling", Category = "Salon", Price = 1200, DurationMinutes = 45, IsActive = true });
        db.SalonBookings.Add(new SalonBooking
        {
            Id = 9401,
            PropertyId = 4,
            ServiceItemId = 9401,
            ServiceName = "B1 Styling",
            GuestName = "B1 Guest",
            Status = "Confirmed",
            ScheduledStartTime = DateTime.Today.AddHours(16),
            ScheduledEndTime = DateTime.Today.AddHours(17)
        });
        await db.SaveChangesAsync();

        var propertyConfig = new PropertyConfigurationService(db);
        var spa = new SpaService(db, null!, propertyConfig, NullLogger<SpaService>.Instance);
        var salon = new SalonService(db, null!, propertyConfig, NullLogger<SalonService>.Instance);

        var bookForeignSpa = await spa.BookTreatmentAsync(new SpaBooking
        {
            PropertyId = 2,
            ServiceItemId = 9401,
            GuestName = "A1 Guest",
            ScheduledStartTime = DateTime.Today.AddHours(10)
        }, propertyId: 2);
        var tamperSpaStatus = await spa.UpdateBookingStatusAsync(9401, "InService", propertyId: 2);
        var tamperSalonStatus = await salon.UpdateStatusAsync(9401, "Completed", propertyId: 2);

        Assert.Equal("Selected spa service is unavailable.", bookForeignSpa.Error);
        Assert.Equal("Spa booking not found.", tamperSpaStatus);
        Assert.Equal("Salon booking not found.", tamperSalonStatus);
        Assert.Equal("Confirmed", (await db.SpaBookings.SingleAsync(b => b.Id == 9401)).Status);
        Assert.Equal("Confirmed", (await db.SalonBookings.SingleAsync(b => b.Id == 9401)).Status);
    }

    [Fact]
    public async Task WellnessFolioPosting_RejectsStayFromDifferentProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Dotnetdashboard.Models.Room.Room { ID = 9401, PropertyId = 4, Name = "B1-401", Status = 1, Price = 10000 });
        db.CheckIns.Add(new CheckIn { Id = 9401, PropertyId = 4, RoomId = 9401, GuestName = "B1 Guest", MobileNo = "9002", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) });
        db.SpaBookings.Add(new SpaBooking
        {
            Id = 8201,
            PropertyId = 2,
            CheckInId = 9401,
            ServiceItemId = 8201,
            ServiceName = "A1 Massage",
            GuestName = "A1 Guest",
            Price = 2000,
            TaxAmount = 360,
            TotalAmount = 2360,
            Status = "Completed",
            ScheduledStartTime = DateTime.Today.AddHours(10),
            ScheduledEndTime = DateTime.Today.AddHours(11)
        });
        await db.SaveChangesAsync();

        var posting = CreateFolioPostingService(db);
        var result = await posting.PostSpaBookingToFolioAsync(8201, "Test", propertyId: 2);

        Assert.False(result.Success);
        Assert.Contains("no active stay in this property", result.ErrorMessage);
        Assert.Empty(await db.Folios.ToListAsync());
        Assert.Empty(await db.FolioItems.ToListAsync());
    }

    private static ServiceProvider CreateServices(SqliteConnection connection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<ApplicationUsers>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddScoped<ITenantContext, TenantContext>();
        return services.BuildServiceProvider();
    }

    private static FolioPostingService CreateFolioPostingService(ApplicationDbContext db)
    {
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        return new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
    }

    private static GuestBookingsController CreateGuestBookingsController(ApplicationDbContext db, ITenantContext tenantContext)
    {
        var controller = new GuestBookingsController(db, tenantContext: tenantContext);
        var httpContext = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());
        return controller;
    }
}
