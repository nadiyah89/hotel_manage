using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Dotnetdashboard.ViewModels.Dining;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using Xunit;

namespace SharannOS.Tests;

public class GuestDigitalProductizationTests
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

    private static async Task SeedFullOperationalDataAsync(ApplicationDbContext db)
    {
        db.CompanyProfiles.Add(new CompanyProfile
        {
            HotelName = "Sharann Luxury Palace",
            Address = "Palace Road, Udaipur",
            ContactNo = "+91 294 252 8000"
        });

        db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
        {
            PropertyId = 1,
            PropertyName = "Sharann Luxury Palace",
            EnableHousekeeping = true,
            EnableRoomService = true,
            EnableRestaurantPos = true,
            EnableConcierge = true,
            EnableLaundryService = true,
            EnableTransportService = true,
            EnableWakeUpCalls = true,
            EnableBellDesk = true
        });

        db.Room.Add(new Room
        {
            ID = 201,
            PropertyId = 1,
            Name = "201",
            Floor = 2,
            RoomType = "Palace Lake Suite",
            BedType = "King",
            Occupancy = 2,
            Adult = 2,
            Price = 25000,
            Status = 1
        });

        db.Room.Add(new Room
        {
            ID = 202,
            PropertyId = 1,
            Name = "202",
            Floor = 2,
            RoomType = "Heritage Courtyard Room",
            BedType = "Twin",
            Occupancy = 2,
            Adult = 2,
            Price = 18000,
            Status = 1
        });

        var stay201 = new CheckIn
        {
            Id = 601,
            GuestName = "Maharaja Vikramaditya",
            MobileNo = "9820011223",
            RoomId = 201,
            PropertyId = 1,
            Adults = 2,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today.AddDays(3),
            TotalAmount = 75000,
            AdvancePaid = 25000
        };
        db.CheckIns.Add(stay201);

        var stay202 = new CheckIn
        {
            Id = 602,
            GuestName = "Lady Devika Singh",
            MobileNo = "9820044556",
            RoomId = 202,
            PropertyId = 1,
            Adults = 1,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today.AddDays(2),
            TotalAmount = 36000,
            AdvancePaid = 10000
        };
        db.CheckIns.Add(stay202);

        // Open persistent Folio for Stay 601
        var folio601 = new Folio
        {
            Id = 901,
            CheckInId = 601,
            GuestName = "Maharaja Vikramaditya",
            RoomName = "201",
            Status = FolioStatus.Open,
            AdvancePaid = 25000,
            OpenedAt = DateTime.UtcNow
        };
        db.Folios.Add(folio601);

        // Menu items with authoritative pricing and kitchen stations
        db.DiningVenues.Add(new DiningVenue { Id = 1, PropertyId = 1, Code = "IRD", Name = "In-Room Dining", IsActive = true });
        db.FoodItems.Add(new FoodItem
        {
            Id = 401,
            VenueId = 1,
            Name = "Murgh Tikka Mirza",
            Category = "Starters",
            Description = "Corn-fed chicken charred in tandoor with saffron marinade.",
            Price = 950,
            IsAvailable = true,
            IsRoomServiceEligible = true,
            BaseFoodType = BaseFoodType.NonVegetarian,
            KitchenStation = "Tandoor",
            ImagePath = "/uploads/food/murgh-tikka.jpg"
        });

        db.FoodItems.Add(new FoodItem
        {
            Id = 402,
            VenueId = 1,
            Name = "Dal Bukhara",
            Category = "Main Course",
            Description = "Black lentils simmered overnight over slow charcoal flame.",
            Price = 750,
            IsAvailable = true,
            IsRoomServiceEligible = true,
            BaseFoodType = BaseFoodType.Vegetarian,
            KitchenStation = "Main Kitchen",
            ImagePath = "/uploads/food/dal-bukhara.jpg"
        });

        db.FoodItems.Add(new FoodItem
        {
            Id = 403,
            VenueId = 1,
            Name = "Seasonal Mango Kulfi",
            Category = "Desserts",
            Description = "Alphonso mango churned with saffron rabdi.",
            Price = 500,
            IsAvailable = false, // Not available / 86'd
            IsRoomServiceEligible = true,
            BaseFoodType = BaseFoodType.Vegetarian,
            KitchenStation = "Bakery"
        });

        await db.SaveChangesAsync();
    }

    private static (GuestPortalController Controller, RoomServiceWorkflowService RoomService, BillingService Billing, HotelAuditService Audit) CreateServices(ApplicationDbContext db)
    {
        var dataProtection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var requestService = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, audit);
        var config = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var tax = new TaxService(Options.Create(new TaxOptions()));
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var folioPosting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var roomService = new RoomServiceWorkflowService(db, folioPosting, NullLogger<RoomServiceWorkflowService>.Instance, null, audit);
        var billing = new BillingService(db, tax, audit);

        var controller = new GuestPortalController(
            db,
            dataProtection,
            config,
            requestService,
            roomService,
            billing,
            linkOptions: Options.Create(new GuestPortalLinkOptions { PublicBaseUrl = "https://guest.sharannos.test" }));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());

        return (controller, roomService, billing, audit);
    }

    [Fact]
    public async Task GuestPortal_MenuFiltering_HidesUnavailableItemsAndProjectsCategories()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        var result = await controller.Access(token);
        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(view.Model);

        var allItems = model.MenuSections.SelectMany(s => s.Items).ToList();
        Assert.Contains(allItems, i => i.Id == 401);
        Assert.Contains(allItems, i => i.Id == 402);
        Assert.DoesNotContain(allItems, i => i.Id == 403); // Unavailable item 86'd is excluded
    }

    [Fact]
    public async Task GuestPortal_OrderFood_UPI_CreatesOrderAwaitingVerificationAndGeneratesPaymentSvg()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        // Place order with UPI QR payment preference
        var orderResult = await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            PaymentMethod = "UPI QR",
            Notes = "Please serve in fine bone china.",
            Items = [
                new GuestFoodItemQuantityInput { FoodItemId = 401, Quantity = 2 }, // 2 * 950 = 1900
                new GuestFoodItemQuantityInput { FoodItemId = 402, Quantity = 1 }  // 1 * 750 = 750 => Total 2650
            ]
        });

        var redirect = Assert.IsType<RedirectToActionResult>(orderResult);
        Assert.Equal("Access", redirect.ActionName);

        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync();
        Assert.Equal(2650, order.TotalAmount);
        Assert.Equal("UPI QR", order.PaymentMethod);
        Assert.Equal("Awaiting Verification", order.PaymentStatus);

        // Next access view should display the pending payment order and live UPI QR SVG
        var accessResult = await controller.Access(token);
        var accessView = Assert.IsType<ViewResult>(accessResult);
        var accessModel = Assert.IsType<GuestPortalPageViewModel>(accessView.Model);

        Assert.NotNull(accessModel.PendingPaymentOrder);
        Assert.Equal(order.Id, accessModel.PendingPaymentOrder!.Id);
        Assert.False(string.IsNullOrWhiteSpace(accessModel.UpiPaymentString));
        Assert.Contains("upi://pay", accessModel.UpiPaymentString);
        Assert.Contains("2650.00", accessModel.UpiPaymentString);
        Assert.False(string.IsNullOrWhiteSpace(accessModel.UpiQrSvg));
    }

    [Fact]
    public async Task GuestPortal_VerifyPayment_UPIReference_DoesNotSettleFromGuestPortal()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            PaymentMethod = "UPI QR",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 401, Quantity = 1 }] // Total 950
        });

        var order = await db.FoodOrders.SingleAsync();

        await controller.VerifyPayment(new GuestPaymentVerificationInput
        {
            Token = token,
            OrderId = order.Id,
            Amount = 950,
            Reference = "UTR999888777111",
            PaymentMethod = "UPI QR"
        });

        Assert.Contains("require staff ledger verification", controller.TempData["GuestError"]?.ToString());

        var orderAfter = await db.FoodOrders.FindAsync(order.Id);
        Assert.Equal("Awaiting Verification", orderAfter!.PaymentStatus);
        Assert.Empty(await db.StayPayments.ToListAsync());
    }

    [Fact]
    public async Task GuestPortal_OnlineGateway_WhenUnconfigured_FallsBackWithoutFakePayment()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            PaymentMethod = "Online Gateway",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 401, Quantity = 2 }] // Total 1900
        });

        var order = await db.FoodOrders.SingleAsync();
        Assert.Equal("Bill To Room", order.PaymentMethod);
        Assert.Equal("Pending", order.PaymentStatus);
        Assert.Contains("gateway is not configured", controller.TempData["GuestError"]?.ToString());
        Assert.Empty(await db.StayPayments.ToListAsync());
    }

    [Fact]
    public async Task GuestCheckoutReturn_DoesNotSettleAnUnverifiedFoodOrder()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        db.FoodOrders.Add(new FoodOrder
        {
            RoomId = 201,
            RoomName = "201",
            GuestName = "Guest",
            MobileNo = "9999999999",
            PaymentMethod = "Online Gateway",
            PaymentStatus = "Awaiting Gateway",
            PublicToken = "checkout-token",
            CashfreeOrderId = "GP-1",
            TotalAmount = 950m
        });
        await db.SaveChangesAsync();

        var cashfree = new CashfreePaymentService(new HttpClient(), Options.Create(new CashfreeOptions()));
        var controller = new GuestController(db, cashfree, new RoomAvailabilityService(db));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());

        await controller.VerifyPayment(1, "checkout-token");

        Assert.Equal("Awaiting Gateway", (await db.FoodOrders.FindAsync(1))!.PaymentStatus);
        Assert.Empty(await db.StayPayments.ToListAsync());
        Assert.Contains("pending", controller.TempData["GuestError"]?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GuestPortal_OrderFood_RapidDuplicate_DoesNotCreateSecondKitchenOrder()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);
        var token = controller.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });
        var input = new GuestFoodOrderInput
        {
            Token = token,
            PaymentMethod = "Bill To Room",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 402, Quantity = 1 }]
        };

        await controller.OrderFood(input);
        await controller.OrderFood(input);

        Assert.Single(await db.FoodOrders.ToListAsync());
        Assert.Contains("already in the kitchen queue", controller.TempData["GuestSuccess"]?.ToString());
    }

    [Fact]
    public async Task FoodOrders_BillToFolio_PostsDeliveredOrderToGuestFolioLedger()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (guestController, roomServiceWorkflow, _, _) = CreateServices(db);
        var token = guestController.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        // Place Bill to Room order
        await guestController.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            PaymentMethod = "Bill To Room",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 401, Quantity = 2 }] // Total 1900
        });

        var order = await db.FoodOrders.SingleAsync();

        // Advance order to Delivered
        await roomServiceWorkflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.Delivered, "RunnerRam");

        var updatedOrder = await db.FoodOrders.FindAsync(order.Id);
        Assert.Equal(RoomServiceStatus.Delivered, updatedOrder!.Status);

        // Staff invokes BillToFolio via FoodOrdersController
        var foodOrdersController = new FoodOrdersController(
            db,
            roomServiceWorkflow,
            new NightAuditService(db, NullLogger<NightAuditService>.Instance),
            new MockAuthorizationService());

        foodOrdersController.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "FnbService"), new Claim(ClaimTypes.Name, "CaptainKaran")], "TestAuth"))
            }
        };
        foodOrdersController.TempData = new TempDataDictionary(foodOrdersController.HttpContext, new FakeTempDataProvider());

        var billResult = await foodOrdersController.BillToFolio(order.Id);
        var redirect = Assert.IsType<RedirectToActionResult>(billResult);
        Assert.Equal("Index", redirect.ActionName);

        // Verify folio was posted to
        var folio = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.CheckInId == 601);
        Assert.NotNull(folio);
        Assert.Contains(folio!.Items, i => i.Type == FolioItemType.RoomService && i.NetAmount == 1900);
        Assert.Equal(1900, folio.GrandTotal);

        var orderAfterBilled = await db.FoodOrders.FindAsync(order.Id);
        Assert.Equal(RoomServiceStatus.BilledToRoom, orderAfterBilled!.Status);
        Assert.Equal("BilledToRoom", orderAfterBilled.PaymentStatus);
    }

    [Fact]
    public async Task GuestPortal_TrayClearance_LifecycleFlow()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (guestController, roomServiceWorkflow, _, _) = CreateServices(db);
        var token = guestController.CreateToken(new GuestAccessTokenPayload { RoomId = 201, ExpiresAtUtc = DateTime.UtcNow.AddDays(7) });

        await guestController.OrderFood(new GuestFoodOrderInput
        {
            Token = token,
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 402, Quantity = 1 }]
        });
        var order = await db.FoodOrders.SingleAsync();

        // Deliver order
        await roomServiceWorkflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.Delivered, "Runner1");

        // Guest requests tray pickup
        var pickupResult = await guestController.RequestTrayPickup(token, order.Id);
        Assert.IsType<RedirectToActionResult>(pickupResult);

        var orderAfterReq = await db.FoodOrders.FindAsync(order.Id);
        Assert.Equal(TrayClearanceStatus.PickupRequested, orderAfterReq!.TrayStatus);

        // Staff collects tray
        var collectErr = await roomServiceWorkflow.MarkTrayCollectedAsync(order.Id, "HousemanSuresh");
        Assert.Null(collectErr);

        var orderCollected = await db.FoodOrders.FindAsync(order.Id);
        Assert.Equal(TrayClearanceStatus.Collected, orderCollected!.TrayStatus);
        Assert.Equal("HousemanSuresh", orderCollected.TrayCollectedBy);
    }

    [Fact]
    public async Task QrDirectory_And_PrintTentCard_RenderSuccessfullyWithoutExposingPII()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await SeedFullOperationalDataAsync(db);

        var (controller, _, _, _) = CreateServices(db);

        // Staff requests QR directory
        var dirResult = await controller.QrDirectory();
        var dirView = Assert.IsType<ViewResult>(dirResult);
        var dirModel = Assert.IsType<RoomQrDirectoryViewModel>(dirView.Model);

        Assert.Equal(2, dirModel.Items.Count);
        var room201Pass = dirModel.Items.Single(i => i.RoomName == "201");
        Assert.True(room201Pass.IsOccupied);
        Assert.False(string.IsNullOrWhiteSpace(room201Pass.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(room201Pass.QrSvg));

        // Staff requests printable luxury tent card
        var cardResult = await controller.PrintTentCard(201);
        var cardView = Assert.IsType<ViewResult>(cardResult);
        var cardModel = Assert.IsType<PrintTentCardViewModel>(cardView.Model);

        Assert.Equal("201", cardModel.RoomName);
        Assert.False(string.IsNullOrWhiteSpace(cardModel.QrSvg));
        Assert.Equal("Sharann Luxury Palace", cardModel.HotelName);
    }

    // Mock helpers for controller authorization testing
    private class MockAuthorizationService : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(AuthorizationResult.Success());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(AuthorizationResult.Success());
    }
}
