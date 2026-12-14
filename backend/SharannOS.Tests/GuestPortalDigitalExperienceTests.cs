using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class GuestPortalDigitalExperienceTests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options);
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static async Task SeedGuestPortalDataAsync(ApplicationDbContext db)
    {
        db.CompanyProfiles.Add(new CompanyProfile
        {
            HotelName = "Sharann Palace",
            Address = "Lake Road",
            ContactNo = "100"
        });

        db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
        {
            PropertyId = 1,
            PropertyName = "Sharann Palace",
            EnableHousekeeping = true,
            EnableRoomService = true,
            EnableRestaurantPos = true,
            EnableConcierge = false,
            EnableLaundryService = false,
            EnableTransportService = false,
            EnableWakeUpCalls = true,
            EnableBellDesk = true
        });

        db.Room.Add(new Room
        {
            ID = 101,
            PropertyId = 1,
            Name = "101",
            Floor = 1,
            RoomType = "Royal Deluxe",
            BedType = "King",
            Occupancy = 2,
            Adult = 2,
            Children = 0,
            ExtraAdult = 0,
            Price = 12000,
            Extension = 2101,
            Amenity = "Lake view",
            Status = 1
        });

        db.CheckIns.Add(new CheckIn
        {
            Id = 501,
            GuestName = "Aarav Sharma",
            MobileNo = "9999999999",
            Email = "aarav@example.com",
            IdentityProof = "Passport",
            Remarks = "VIP",
            RoomId = 101,
            PropertyId = 1,
            Adults = 2,
            Children = 0,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today.AddDays(2),
            TotalAmount = 24000,
            AdvancePaid = 5000
        });

        db.DiningVenues.Add(new DiningVenue { Id = 1, PropertyId = 1, Code = "IRD", Name = "In-Room Dining", IsActive = true });
        db.FoodItems.Add(new FoodItem
        {
            Id = 301,
            VenueId = 1,
            Name = "Dal Makhani",
            Category = "North Indian",
            MealPeriod = "Dinner",
            Description = "Slow-cooked black lentils.",
            Price = 450,
            IsAvailable = true,
            IsRoomServiceEligible = true,
            BaseFoodType = BaseFoodType.Vegetarian,
            KitchenStation = "Indian Hot Kitchen"
        });

        await db.SaveChangesAsync();
    }

    private static GuestPortalController CreateController(ApplicationDbContext db, INightAuditService? nightAuditService = null)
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
            nightAuditService: nightAuditService);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());
        return controller;
    }

    [Fact]
    public async Task Access_WithValidToken_ProjectsStayWithoutFinancialDetails()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        var result = await controller.Access(token);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(view.Model);
        Assert.Equal("Aarav Sharma", model.Stay!.GuestName);
        Assert.Equal("101", model.Room!.Name);
        Assert.DoesNotContain(model.Services, s => s.Category == GuestRequestCategory.Concierge);
        Assert.Contains(model.Services, s => s.Category == GuestRequestCategory.ExtraTowels);
        Assert.NotEmpty(model.MenuSections);
    }

    [Fact]
    public async Task Access_ResolvesActiveStayFromHotelBusinessDate()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var businessDate = new DateTime(2026, 9, 18);
        db.HotelBusinessDates.Add(new HotelBusinessDate
        {
            CurrentBusinessDate = businessDate,
            IsOpen = true,
            OpenedAt = DateTime.UtcNow
        });

        var stay = await db.CheckIns.SingleAsync(c => c.RoomId == 101);
        stay.CheckInDate = businessDate.AddDays(-3);
        stay.CheckOutDate = businessDate;
        await db.SaveChangesAsync();

        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var controller = CreateController(db, nightAudit);
        var token = controller.CreateToken(new GuestAccessTokenPayload
        {
            RoomId = 101,
            PropertyId = 1,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
        });

        var result = await controller.Access(token);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(view.Model);
        Assert.True(model.HasStay);
        Assert.Equal("Aarav Sharma", model.Stay!.GuestName);
    }

    [Fact]
    public async Task Access_WithExpiredToken_ReturnsInvalidView()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1) });

        var result = await controller.Access(token);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", view.ViewName);
        Assert.Equal(400, controller.Response.StatusCode);
    }

    [Fact]
    public async Task RoomAccessLink_UsesCanonicalExternalUrlAndUrlSafeToken()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);

        var result = controller.RoomAccessLink(101);
        var json = Assert.IsType<JsonResult>(result);
        var url = json.Value!.GetType().GetProperty("url")!.GetValue(json.Value)!.ToString()!;
        var token = json.Value!.GetType().GetProperty("token")!.GetValue(json.Value)!.ToString()!;

        Assert.StartsWith("https://guest.sharannos.test/GuestPortal/Access/", url);
        Assert.DoesNotContain("localhost", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/", token);
        Assert.DoesNotContain("+", token);
        Assert.DoesNotContain("=", token);
        Assert.DoesNotContain("RoomId", url);
        Assert.DoesNotContain("CheckInId", url);
        Assert.DoesNotContain("Aarav", url);
    }

    [Fact]
    public async Task RoomQr_And_RoomAccessLink_AgreeOnCanonicalUrlContract()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);

        var linkResult = Assert.IsType<JsonResult>(controller.RoomAccessLink(101));
        var linkUrl = linkResult.Value!.GetType().GetProperty("url")!.GetValue(linkResult.Value)!.ToString()!;

        var qrResult = Assert.IsType<ContentResult>(controller.RoomQr(101));
        Assert.Equal("image/svg+xml", qrResult.ContentType);
        Assert.Contains("<svg", qrResult.Content);
        Assert.StartsWith("https://guest.sharannos.test/GuestPortal/Access/", controller.Response.Headers["X-SharannOS-QR-URL"].ToString());

        var qrToken = controller.Response.Headers["X-SharannOS-QR-URL"].ToString().Split('/').Last();
        var linkToken = linkUrl.Split('/').Last();
        Assert.NotEqual(linkToken, qrToken);
        Assert.NotNull(controller.UnprotectToken(Uri.UnescapeDataString(qrToken)).Payload);
        Assert.NotNull(controller.UnprotectToken(Uri.UnescapeDataString(linkToken)).Payload);
    }

    [Fact]
    public async Task Token_TamperMissingAndCrossProperty_AreRejectedSafely()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, PropertyId = 1, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        Assert.Null(controller.UnprotectToken(token + "x").Payload);
        Assert.Null(controller.UnprotectToken("").Payload);

        var crossPropertyToken = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, PropertyId = 2, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });
        var result = await controller.Access(crossPropertyToken);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", view.ViewName);
        Assert.Equal(404, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Access_WithValidRoomButNoActiveStay_LoadsGuestSafeState()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);
        db.CheckIns.RemoveRange(db.CheckIns);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, PropertyId = 1, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        var result = await controller.Access(token);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(view.Model);
        Assert.NotNull(model.Room);
        Assert.Null(model.Stay);
        Assert.False(model.HasStay);
    }

    [Fact]
    public void Token_SurvivesProviderRestart_WhenDataProtectionKeysPersist()
    {
        var keyDir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), $"sharannos-dp-{Guid.NewGuid():N}"));
        var provider1 = DataProtectionProvider.Create(keyDir, builder => builder.SetApplicationName("SharannOS.HotelBooking"));
        var provider2 = DataProtectionProvider.Create(keyDir, builder => builder.SetApplicationName("SharannOS.HotelBooking"));
        var protector1 = provider1.CreateProtector("SharannOS.GuestPortal.AccessToken.v1");
        var protector2 = provider2.CreateProtector("SharannOS.GuestPortal.AccessToken.v1");

        var json = System.Text.Json.JsonSerializer.Serialize(new GuestAccessTokenPayload
        {
            Context = "Room",
            PropertyId = 1,
            RoomId = 101,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
        }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        var protectedBytes = protector1.Protect(System.Text.Encoding.UTF8.GetBytes(json));
        var token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(protectedBytes);
        var roundTrip = System.Text.Encoding.UTF8.GetString(protector2.Unprotect(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(token)));

        Assert.Contains("\"roomId\":101", roundTrip);
    }

    [Fact]
    public async Task RequestService_UsesAuthoritativeGuestRequestAndPreventsRapidDuplicate()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        await controller.RequestService(new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Two large towels"
        });
        await controller.RequestService(new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Two large towels"
        });

        var requests = await db.GuestServiceRequests.ToListAsync();
        Assert.Single(requests);
        Assert.Equal("Housekeeping", requests[0].Department);
        Assert.Equal(501, requests[0].CheckInId);
        Assert.Equal("GuestPortal", requests[0].CreatedBy);
    }

    [Fact]
    public async Task RequestService_DisabledFeature_IsRejectedEvenWhenPostedDirectly()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        await controller.RequestService(new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.Concierge,
            Description = "Book a table"
        });

        Assert.Empty(await db.GuestServiceRequests.ToListAsync());
        Assert.Contains("not enabled", controller.TempData["GuestError"]?.ToString());
    }

    [Fact]
    public async Task OrderFood_RoutesThroughRoomServiceWorkflowForKdsAndIrd()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            Notes = "Less spice",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 301, Quantity = 2 }]
        });

        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync();
        Assert.Equal("Ordered", order.Status);
        Assert.Equal("Bill To Room", order.PaymentMethod);
        Assert.Equal("101", order.RoomName);
        Assert.Equal("Queued", order.Items.Single().KitchenStatus);
        Assert.Equal("Indian Hot Kitchen", order.Items.Single().KitchenStationSnapshot);
    }

    [Fact]
    public async Task RestaurantOnlyProperty_DoesNotOfferOrAcceptRoomServiceOrders()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        var settings = await db.PropertyFeatureSettings.SingleAsync(p => p.PropertyId == 1);
        settings.EnableRoomService = false;
        settings.EnableRestaurantPos = true;
        await db.SaveChangesAsync();

        Assert.False(GuestServiceQrRegistry.GetByCode(GuestServiceQrRegistry.Food)!.IsEnabled(settings));

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });
        var page = Assert.IsType<ViewResult>(await controller.Access(token));
        Assert.Empty(Assert.IsType<GuestPortalPageViewModel>(page.Model).MenuSections);

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 301, Quantity = 1 }]
        });
        Assert.Contains("not enabled", controller.TempData["GuestError"]?.ToString());
        Assert.Empty(await db.FoodOrders.ToListAsync());
    }

    [Fact]
    public async Task RoomMenuAndOrder_RejectItemsOwnedByAnotherProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedGuestPortalDataAsync(db);

        db.DiningVenues.Add(new DiningVenue { Id = 2, PropertyId = 2, Code = "IRD", Name = "Other Hotel Dining", IsActive = true });
        db.FoodItems.Add(new FoodItem
        {
            Id = 302,
            VenueId = 2,
            Name = "Other Hotel Dish",
            Price = 900,
            IsAvailable = true,
            IsRoomServiceEligible = true
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 101, ExpiresAtUtc = DateTime.UtcNow.AddDays(1) });
        var page = Assert.IsType<ViewResult>(await controller.Access(token));
        var model = Assert.IsType<GuestPortalPageViewModel>(page.Model);
        Assert.DoesNotContain(model.MenuSections.SelectMany(section => section.Items), item => item.Id == 302);

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 302, Quantity = 1 }]
        });
        Assert.Contains("unavailable", controller.TempData["GuestError"]?.ToString());
        Assert.Empty(await db.FoodOrders.ToListAsync());
    }
}
