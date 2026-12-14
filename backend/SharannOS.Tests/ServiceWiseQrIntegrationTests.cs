using System.Collections;
using System.Security.Claims;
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
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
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
using QRCoder;
using Xunit;
using ZXing;
using ZXing.Common;

namespace SharannOS.Tests;

public class ServiceWiseQrIntegrationTests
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

    private static async Task SeedHotelDataAsync(ApplicationDbContext db)
    {
        db.CompanyProfiles.Add(new CompanyProfile
        {
            HotelName = "Sharann Luxury Palace",
            Address = "Palace Road, Lake Pichola",
            ContactNo = "+91 (0) 294 252 8008"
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
            EnableValetParking = true,
            EnableSpaModule = true,
            EnableWakeUpCalls = true,
            EnableBellDesk = true,
            EnableGuestRequests = true,
            EnableFolioLedger = true
        });

        db.Room.Add(new Room
        {
            ID = 101,
            PropertyId = 1,
            Name = "101",
            RoomType = "Maharaja Heritage Suite",
            Floor = 1,
            Occupancy = 2,
            Price = 35000,
            Status = 1
        });

        db.Room.Add(new Room
        {
            ID = 102,
            PropertyId = 1,
            Name = "102",
            RoomType = "Palace Royal Chamber",
            Floor = 1,
            Occupancy = 2,
            Price = 28000,
            Status = 1
        });

        // Active stay in Room 101
        db.CheckIns.Add(new CheckIn
        {
            Id = 501,
            PropertyId = 1,
            RoomId = 101,
            GuestName = "Maharani Gayatri Devi",
            MobileNo = "9876543210",
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today.AddDays(2),
            TotalAmount = 70000,
            AdvancePaid = 35000
        });

        db.DiningVenues.Add(new DiningVenue { Id = 1, PropertyId = 1, Code = "IRD", Name = "In-Room Dining", IsActive = true });
        db.FoodItems.Add(new FoodItem
        {
            Id = 10,
            VenueId = 1,
            Name = "Laal Maas (Kachhwaha Recipe)",
            Description = "Slow-cooked fiery lamb curry with Mathania chilies",
            Price = 1650,
            Category = "Royal In-Room Dining",
            PrepMinutes = 25,
            BaseFoodType = BaseFoodType.NonVegetarian,
            IsAvailable = true,
            IsRoomServiceEligible = true,
            KitchenStation = "Hot Kitchen"
        });

        db.FoodItems.Add(new FoodItem
        {
            Id = 11,
            VenueId = 1,
            Name = "Dal Baati Churma",
            Description = "Traditional baked wheat rolls with Panchmel dal and ghee churma",
            Price = 1250,
            Category = "Royal In-Room Dining",
            PrepMinutes = 20,
            BaseFoodType = BaseFoodType.Vegetarian,
            IsAvailable = true,
            IsRoomServiceEligible = true,
            KitchenStation = "Hot Kitchen"
        });

        // Spa item
        db.SpaServiceItems.Add(new SpaServiceItem
        {
            Id = 1,
            Name = "Royal Abhyanga Massage",
            Category = "Ayurveda",
            DurationMinutes = 90,
            BufferMinutes = 15,
            Price = 7500,
            IsActive = true
        });

        // Valet record for active stay
        db.ValetParkingRecords.Add(new ValetParkingRecord
        {
            Id = 1,
            CheckInId = 501,
            RoomId = 101,
            RoomName = "101",
            GuestName = "Maharani Gayatri Devi",
            VehicleNumber = "RJ-14-CC-0001",
            VehicleMakeModel = "Rolls-Royce Ghost",
            TicketNumber = "VAL-101-001",
            Status = "Parked",
            ReceivedTime = DateTime.UtcNow.AddHours(-3)
        });

        await db.SaveChangesAsync();
    }

    private static (GuestPortalController Controller, IDataProtectionProvider DataProtection) CreateController(
        ApplicationDbContext db,
        IDataProtectionProvider? dataProtection = null,
        GuestPortalLinkOptions? options = null,
        INightAuditService? nightAuditService = null)
    {
        var dp = dataProtection ?? new EphemeralDataProtectionProvider();
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var config = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var requestService = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, audit);
        var tax = new TaxService(Options.Create(new TaxOptions()));
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var folioPosting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var roomService = new RoomServiceWorkflowService(db, folioPosting, NullLogger<RoomServiceWorkflowService>.Instance, null, audit);
        var billing = new BillingService(db);

        var controller = new GuestPortalController(
            db,
            dp,
            config,
            requestService,
            roomService,
            billing,
            cashfreePaymentService: null,
            Options.Create(options ?? new GuestPortalLinkOptions
            {
                PublicBaseUrl = "https://palace.sharannos.com",
                DefaultTokenDays = 30
            }),
            nightAuditService: nightAuditService);

        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "AdminUser"),
            new Claim(ClaimTypes.Role, "Admin")
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());

        return (controller, dp);
    }

    // Helper: Decode a QR code matrix directly via ZXing
    private static string DecodeQrCode(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);

        int quietZone = 4;
        int scale = 10;
        int rawSize = data.ModuleMatrix.Count;
        int totalModules = rawSize + (quietZone * 2);
        int pixelSize = totalModules * scale;

        var luminances = new byte[pixelSize * pixelSize];
        Array.Fill(luminances, (byte)255);

        for (int y = 0; y < rawSize; y++)
        {
            for (int x = 0; x < rawSize; x++)
            {
                if (data.ModuleMatrix[y][x])
                {
                    int startX = (x + quietZone) * scale;
                    int startY = (y + quietZone) * scale;
                    for (int py = 0; py < scale; py++)
                    {
                        for (int px = 0; px < scale; px++)
                        {
                            luminances[(startY + py) * pixelSize + (startX + px)] = 0;
                        }
                    }
                }
            }
        }

        var source = new RGBLuminanceSource(luminances, pixelSize, pixelSize, RGBLuminanceSource.BitmapFormat.Gray8);
        var binarizer = new HybridBinarizer(source);
        var binaryBitmap = new BinaryBitmap(binarizer);
        var reader = new ZXing.QrCode.QRCodeReader();
        var hints = new Dictionary<DecodeHintType, object>
        {
            { DecodeHintType.POSSIBLE_FORMATS, new List<BarcodeFormat> { BarcodeFormat.QR_CODE } },
            { DecodeHintType.PURE_BARCODE, true },
            { DecodeHintType.TRY_HARDER, true }
        };
        var result = reader.decode(binaryBitmap, hints);

        return result?.Text ?? string.Empty;
    }

    // =========================================================================
    // 1 to 10: VERIFY EACH OF THE 10 SERVICE QR CODES INDEPENDENTLY
    // =========================================================================

    [Fact]
    public async Task Test01_RoomQr_GeneratesValidTokenAndDirectsToHome()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Room);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Room, model.Context);
        Assert.Equal("#home", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
        Assert.Equal("101", model.Room?.Name);
        Assert.True(model.HasStay);
    }

    [Fact]
    public async Task Test02_FoodQr_GeneratesValidTokenAndDirectsToMenu()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Food);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Food, model.Context);
        Assert.Equal("#menu", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
        Assert.True(model.CanOrderFood);
        Assert.NotEmpty(model.MenuSections);
    }

    [Fact]
    public async Task Test03_HousekeepingQr_GeneratesValidTokenAndDirectsToHousekeeping()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Housekeeping);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Housekeeping, model.Context);
        Assert.Equal("#housekeeping", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    [Fact]
    public async Task Test04_ConciergeQr_GeneratesValidTokenAndDirectsToConcierge()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Concierge);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Concierge, model.Context);
        Assert.Equal("#concierge", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    [Fact]
    public async Task Test05_SpaQr_GeneratesValidTokenAndDirectsToSpa()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Spa);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Spa, model.Context);
        Assert.Equal("#spa", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
        Assert.NotEmpty(model.SpaServices);
    }

    [Fact]
    public async Task Test06_TransportQr_GeneratesValidTokenAndDirectsToTransport()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Transport);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Transport, model.Context);
        Assert.Equal("#transport", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    [Fact]
    public async Task Test07_ValetQr_GeneratesValidTokenAndDirectsToValet()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Valet);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Valet, model.Context);
        Assert.Equal("#valet", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
        Assert.NotEmpty(model.ActiveValetRecords);
    }

    [Fact]
    public async Task Test08_LuggageQr_GeneratesValidTokenAndDirectsToLuggage()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Luggage);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Luggage, model.Context);
        Assert.Equal("#luggage", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    [Fact]
    public async Task Test09_WakeUpQr_GeneratesValidTokenAndDirectsToWakeUp()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.WakeUp);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.WakeUp, model.Context);
        Assert.Equal("#wakeup", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    [Fact]
    public async Task Test10_HotelAssistanceQr_GeneratesValidTokenAndDirectsToAssistance()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Assistance);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal(GuestServiceQrRegistry.Assistance, model.Context);
        Assert.Equal("#assistance", model.TargetAnchor);
        Assert.False(model.IsServiceDisabled);
    }

    // =========================================================================
    // 11 to 25: CANONICAL URL, QR DECODE, SECURITY, TAMPERING, FEATURE FLAGS
    // =========================================================================

    [Fact]
    public async Task Test11_QrCanonicalExternalUrl_UsesConfiguredPublicBaseUrl()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        var (controller, _) = CreateController(db, options: new GuestPortalLinkOptions
        {
            PublicBaseUrl = "https://palace.sharannos.com"
        });

        var url = controller.CreateCanonicalRoomAccessUrl(101, "Food");
        Assert.StartsWith("https://palace.sharannos.com/GuestPortal/Access/", url);
        Assert.DoesNotContain("localhost", url);
        Assert.DoesNotContain("127.0.0.1", url);
    }

    [Fact]
    public async Task Test12_QrDecode_MatchesCanonicalUrl_ProgrammaticDecodeViaZXing()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Verify QR decoding across services
        var servicesToVerify = new[]
        {
            GuestServiceQrRegistry.Room,
            GuestServiceQrRegistry.Food,
            GuestServiceQrRegistry.Housekeeping,
            GuestServiceQrRegistry.Concierge,
            GuestServiceQrRegistry.Spa,
            GuestServiceQrRegistry.Transport,
            GuestServiceQrRegistry.Valet,
            GuestServiceQrRegistry.Luggage,
            GuestServiceQrRegistry.WakeUp,
            GuestServiceQrRegistry.Assistance
        };

        foreach (var svc in servicesToVerify)
        {
            var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, svc);
            var decodedUrl = DecodeQrCode(canonicalUrl);

            Assert.Equal(canonicalUrl, decodedUrl);
        }
    }

    [Fact]
    public async Task Test13_ProtectedServiceContext_ResolvedServerSideFromToken()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var url = controller.CreateCanonicalRoomAccessUrl(101, "Food");
        var token = url.Split('/').Last();

        var (payload, error) = controller.UnprotectToken(token);
        Assert.Null(error);
        Assert.NotNull(payload);
        Assert.Equal("Food", payload.Context);
        Assert.Equal(101, payload.RoomId);
        Assert.Equal(2, payload.TokenVersion);
    }

    [Fact]
    public async Task Test14_ServiceTampering_ViaQueryString_Rejected_ServerEnforcesTokenPayload()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Token created for Housekeeping
        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, "Housekeeping");
        var token = canonicalUrl.Split('/').Last();

        // Browser attempts tampering by appending query parameter ?service=Food
        controller.Request.QueryString = new QueryString("?service=Food");

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        // Server authoritative context MUST be Housekeeping, NOT Food
        Assert.Equal("Housekeeping", model.Context);
        Assert.Equal("#housekeeping", model.TargetAnchor);
    }

    [Fact]
    public async Task Test15_RoomTampering_AlteredToken_RejectedWithBadRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, "Room");
        var token = canonicalUrl.Split('/').Last();

        // Flip characters in ciphertext
        var tamperedToken = token.Substring(0, token.Length - 5) + "abcde";

        var result = await controller.Access(tamperedToken);
        var viewResult = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", viewResult.ViewName);
        Assert.Equal(StatusCodes.Status400BadRequest, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Test16_PropertyMismatch_RoomInDifferentProperty_RejectedWithNotFound()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Craft token for property 999
        var token = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 999,
            RoomId = 101,
            Context = "Room",
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
        });

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", viewResult.ViewName);
        Assert.Equal(StatusCodes.Status404NotFound, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Test17_ExpiredToken_RejectedWithBadRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Expired token
        var token = controller.CreateToken(new GuestAccessTokenPayload
        {
            RoomId = 101,
            Context = "Room",
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1)
        });

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", viewResult.ViewName);
        Assert.Equal(StatusCodes.Status400BadRequest, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Test18_InvalidToken_GarbageCiphertext_RejectedWithBadRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var result = await controller.Access("completely-invalid-base64-token-12345");
        var viewResult = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", viewResult.ViewName);
        Assert.Equal(StatusCodes.Status400BadRequest, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Test19_NoRawRoomId_ExposedInPublicUrl()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var url = controller.CreateCanonicalRoomAccessUrl(101, "Room");
        Assert.DoesNotContain("roomId=101", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/101", url);
    }

    [Fact]
    public async Task Test20_NoStayIdOrCheckInId_ExposedInPublicUrl()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var url = controller.CreateCanonicalRoomAccessUrl(101, "Food");
        Assert.DoesNotContain("stayId", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkInId", url, StringComparison.OrdinalIgnoreCase);
        // The URL must not contain structured ID query parameters; bare numeric values may
        // legitimately appear inside the opaque base64 token and are not a security leak.
        Assert.DoesNotContain("stayId=501", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkInId=501", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stay_id=501", url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test21_NoGuestPii_ExposedInPublicUrl()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var url = controller.CreateCanonicalRoomAccessUrl(101, "Food");
        Assert.DoesNotContain("Gayatri", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("9876543210", url);
    }

    [Fact]
    public async Task Test22_NoActiveStay_VacantRoom_HandledSafelyWithoutExposingPreviousGuest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Room 102 has NO active check-in
        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(102, "Room");
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Equal("102", model.Room?.Name);
        Assert.False(model.HasStay);
        Assert.Null(model.Stay);
        Assert.Empty(model.RecentOrders);
        Assert.Empty(model.RecentRequests);
    }

    [Fact]
    public async Task Test23_CurrentActiveStay_ResolvedDynamically()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        // Room 101 has stay for Gayatri Devi
        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, "Room");
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.True(model.HasStay);
        Assert.Equal("Maharani Gayatri Devi", model.Stay?.GuestName);
        Assert.Equal(501, model.Stay?.Id);
    }

    [Fact]
    public async Task Test24_DisabledService_RejectedWithForbidden()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        // Disable Spa module
        var settings = await db.PropertyFeatureSettings.FirstAsync();
        settings.EnableSpaModule = false;
        await db.SaveChangesAsync();

        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Spa);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid", viewResult.ViewName);
        Assert.Equal(StatusCodes.Status403Forbidden, controller.Response.StatusCode);
    }

    [Fact]
    public void Test25_QrAdminAuthorization_RequiresElevatedRoles()
    {
        var qrDirectoryMethod = typeof(GuestPortalController).GetMethod(nameof(GuestPortalController.QrDirectory));
        var printTentCardMethod = typeof(GuestPortalController).GetMethod(nameof(GuestPortalController.PrintTentCard));

        var authDir = qrDirectoryMethod?.GetCustomAttributes(typeof(AuthorizeAttribute), false).FirstOrDefault() as AuthorizeAttribute;
        var authPrint = printTentCardMethod?.GetCustomAttributes(typeof(AuthorizeAttribute), false).FirstOrDefault() as AuthorizeAttribute;

        Assert.NotNull(authDir);
        Assert.Contains("Admin", authDir.Roles ?? string.Empty);
        Assert.Contains("FrontDesk", authDir.Roles ?? string.Empty);

        Assert.NotNull(authPrint);
        Assert.Contains("Admin", authPrint.Roles ?? string.Empty);
        Assert.Contains("FrontDesk", authPrint.Roles ?? string.Empty);
    }

    // =========================================================================
    // 26 to 32: END-TO-END WORKFLOW INTEGRATION
    // =========================================================================

    [Fact]
    public async Task Test26_FoodQr_E2E_PlacesFoodOrderAndPostsToActiveStay()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Food);
        var token = canonicalUrl.Split('/').Last();

        var orderInput = new GuestFoodOrderInput
        {
            Token = token,
            Notes = "Mild spice please",
            PaymentMethod = "Bill To Room",
            Items = new List<GuestFoodItemQuantityInput>
            {
                new() { FoodItemId = 10, Quantity = 1 }
            }
        };

        var postResult = await controller.OrderFood(orderInput);
        var redirect = Assert.IsType<RedirectToActionResult>(postResult);
        Assert.Equal(nameof(GuestPortalController.Access), redirect.ActionName);

        // Verify FoodOrder in DB
        var savedOrder = await db.FoodOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.RoomId == 101);
        Assert.NotNull(savedOrder);
        Assert.Equal("Maharani Gayatri Devi", savedOrder.GuestName);
        Assert.Equal(1650, savedOrder.TotalAmount);
        Assert.Single(savedOrder.Items);
        Assert.Equal("Laal Maas (Kachhwaha Recipe)", savedOrder.Items[0].ItemName);
    }

    [Fact]
    public async Task Test27_HousekeepingQr_E2E_CreatesAuthoritativeGuestServiceRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Housekeeping);
        var token = canonicalUrl.Split('/').Last();

        var requestInput = new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Two extra bath sheets please."
        };

        var postResult = await controller.RequestService(requestInput);
        var redirect = Assert.IsType<RedirectToActionResult>(postResult);
        Assert.Equal(nameof(GuestPortalController.Access), redirect.ActionName);

        // Verify GuestServiceRequest row
        var savedRequest = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.RoomId == 101);
        Assert.NotNull(savedRequest);
        Assert.Equal(GuestRequestCategory.ExtraTowels, savedRequest.Category);
        Assert.Equal("Maharani Gayatri Devi", savedRequest.GuestName);
        Assert.Equal(501, savedRequest.CheckInId);
        Assert.Equal("New", savedRequest.Status);
    }

    [Fact]
    public async Task Test28_ConciergeQr_E2E_CreatesAuthoritativeGuestServiceRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Concierge);
        var token = canonicalUrl.Split('/').Last();

        var requestInput = new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.Concierge,
            Description = "Dinner reservation at Lake Palace terrace at 8:00 PM."
        };

        var postResult = await controller.RequestService(requestInput);
        var redirect = Assert.IsType<RedirectToActionResult>(postResult);
        Assert.Equal(nameof(GuestPortalController.Access), redirect.ActionName);

        var savedRequest = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.Category == GuestRequestCategory.Concierge);
        Assert.NotNull(savedRequest);
        Assert.Equal("New", savedRequest.Status);
        Assert.Contains("Lake Palace", savedRequest.Description);
    }

    [Fact]
    public async Task Test29_SpaQr_E2E_LoadsActualSpaServicesAndPrices()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Spa);
        var token = canonicalUrl.Split('/').Last();

        var result = await controller.Access(token);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

        Assert.Single(model.SpaServices);
        var spaItem = model.SpaServices[0];
        Assert.Equal("Royal Abhyanga Massage", spaItem.Name);
        Assert.Equal(7500, spaItem.Price);
        Assert.Equal(90, spaItem.DurationMinutes);
    }

    [Fact]
    public async Task Test30_TransportQr_E2E_CreatesAuthoritativeTransportRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Transport);
        var token = canonicalUrl.Split('/').Last();

        var requestInput = new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.Transport,
            Description = "Palace Jaguar drop to Udaipur Airport at 11:30 AM."
        };

        var postResult = await controller.RequestService(requestInput);
        var redirect = Assert.IsType<RedirectToActionResult>(postResult);
        Assert.Equal(nameof(GuestPortalController.Access), redirect.ActionName);

        var savedRequest = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.Category == GuestRequestCategory.Transport);
        Assert.NotNull(savedRequest);
        Assert.Equal(501, savedRequest.CheckInId);
        Assert.Contains("Udaipur Airport", savedRequest.Description);
    }

    [Fact]
    public async Task Test31_ValetQr_E2E_CreatesAuthoritativeValetRetrievalRequest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var canonicalUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Valet);
        var token = canonicalUrl.Split('/').Last();

        var requestInput = new GuestServiceRequestInput
        {
            Token = token,
            Category = GuestRequestCategory.Valet,
            Description = "Retrieve Rolls-Royce Ghost (RJ-14-CC-0001) to main porch in 15 mins."
        };

        var postResult = await controller.RequestService(requestInput);
        var redirect = Assert.IsType<RedirectToActionResult>(postResult);
        Assert.Equal(nameof(GuestPortalController.Access), redirect.ActionName);

        var savedRequest = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.Category == GuestRequestCategory.Valet);
        Assert.NotNull(savedRequest);
        Assert.Equal(501, savedRequest.CheckInId);
        Assert.Contains("Rolls-Royce Ghost", savedRequest.Description);
    }

    [Fact]
    public async Task Test32_DataProtection_TokenPersistence_SurvivesKeyProviderReinstantiation()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        // Use persistent directory keys
        var tempKeyDir = Path.Combine(Path.GetTempPath(), "SharannOS_TestKeys_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempKeyDir);

        try
        {
            var dp1 = DataProtectionProvider.Create(new DirectoryInfo(tempKeyDir));
            var (controller1, _) = CreateController(db, dataProtection: dp1);

            var url = controller1.CreateCanonicalRoomAccessUrl(101, "Food");
            var token = url.Split('/').Last();

            // Simulate application restart with new DataProtectionProvider pointing to same key directory
            var dp2 = DataProtectionProvider.Create(new DirectoryInfo(tempKeyDir));
            var (controller2, _) = CreateController(db, dataProtection: dp2);

            var result = await controller2.Access(token);
            var viewResult = Assert.IsType<ViewResult>(result);
            var model = Assert.IsType<GuestPortalPageViewModel>(viewResult.Model);

            Assert.Equal("Food", model.Context);
            Assert.Equal(101, model.Room?.ID);
        }
        finally
        {
            if (Directory.Exists(tempKeyDir))
            {
                try { Directory.Delete(tempKeyDir, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task Test33_TentCardAndTransient_HaveSeparateConfigurableLifetimesAndModes()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var options = new GuestPortalLinkOptions
        {
            PublicBaseUrl = "https://palace.sharannos.com",
            DefaultTokenDays = 7,
            MaximumTokenDays = 30,
            TentCardTokenDays = 3650
        };
        var (controller, _) = CreateController(db, options: options);

        var (tentToken, tentUrl, tentExpiry) = controller.CreateRoomAccess(101, GuestServiceQrRegistry.Food);
        var (transientToken, transientUrl, transientExpiry) = controller.CreateRoomAccess(101, GuestServiceQrRegistry.Food, days: 99, mode: GuestPortalQrModes.Transient);

        var (tentPayload, _) = controller.UnprotectToken(tentToken);
        var (transientPayload, _) = controller.UnprotectToken(transientToken);

        Assert.Equal(GuestPortalQrModes.TentCard, tentPayload!.Mode);
        Assert.Equal(GuestPortalQrModes.Transient, transientPayload!.Mode);
        Assert.Equal(101, tentPayload.RoomId);
        Assert.Equal(1, tentPayload.QrKeyVersion);
        Assert.True((tentExpiry - DateTime.UtcNow).TotalDays > 3600);
        Assert.True((transientExpiry - DateTime.UtcNow).TotalDays <= 31);
        Assert.DoesNotContain("RoomId", tentUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CheckInId", tentUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Gayatri", tentUrl, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(tentUrl, transientUrl);
    }

    [Fact]
    public async Task Test34_SamePrintedTentCardQr_SurvivesGuestTurnoverWithoutExposingPreviousGuest()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var printedUrl = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Room);
        var token = printedUrl.Split('/').Last();

        var guestAResult = await controller.Access(token);
        var guestAModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(guestAResult).Model);
        Assert.True(guestAModel.HasStay);
        Assert.Equal("Maharani Gayatri Devi", guestAModel.Stay!.GuestName);

        db.StayDepartures.Add(new StayDeparture
        {
            CheckInId = 501,
            DepartedAt = DateTime.UtcNow,
            RecordedBy = "FrontDesk"
        });
        await db.SaveChangesAsync();

        var vacantResult = await controller.Access(token);
        var vacantModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(vacantResult).Model);
        Assert.False(vacantModel.HasStay);
        Assert.Null(vacantModel.Stay);
        Assert.Empty(vacantModel.RecentOrders);
        Assert.Empty(vacantModel.RecentRequests);

        db.CheckIns.Add(new CheckIn
        {
            Id = 502,
            PropertyId = 1,
            RoomId = 101,
            GuestName = "Arjun Mehta",
            MobileNo = "9000000000",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            TotalAmount = 56000,
            AdvancePaid = 10000
        });
        await db.SaveChangesAsync();

        var guestBResult = await controller.Access(token);
        var guestBModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(guestBResult).Model);
        Assert.True(guestBModel.HasStay);
        Assert.Equal("Arjun Mehta", guestBModel.Stay!.GuestName);
        Assert.DoesNotContain("Gayatri", guestBModel.Stay.GuestName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test35_PerRoomRotationRejectsOldQrAcceptsNewQrAndLeavesNeighborRoomUnaffected()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var oldRoom101Token = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Food).Split('/').Last();
        var neighborRoom102Token = controller.CreateCanonicalRoomAccessUrl(102, GuestServiceQrRegistry.Room).Split('/').Last();

        var rotateResult = await controller.RotateRoomQr(101);
        Assert.IsType<RedirectToActionResult>(rotateResult);

        var room101 = await db.Room.AsNoTracking().SingleAsync(r => r.ID == 101);
        var room102 = await db.Room.AsNoTracking().SingleAsync(r => r.ID == 102);
        Assert.Equal(2, room101.QrKeyVersion);
        Assert.Equal(1, room102.QrKeyVersion);

        var oldResult = await controller.Access(oldRoom101Token);
        Assert.Equal(StatusCodes.Status403Forbidden, controller.Response.StatusCode);
        Assert.Equal("Invalid", Assert.IsType<ViewResult>(oldResult).ViewName);

        controller.Response.StatusCode = StatusCodes.Status200OK;
        var newRoom101Token = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Food).Split('/').Last();
        var newResult = await controller.Access(newRoom101Token);
        var newModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(newResult).Model);
        Assert.Equal(101, newModel.Room!.ID);
        Assert.Equal(GuestServiceQrRegistry.Food, newModel.Context);

        var neighborResult = await controller.Access(neighborRoom102Token);
        var neighborModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(neighborResult).Model);
        Assert.Equal(102, neighborModel.Room!.ID);

        var audit = await db.HotelAuditLogs.SingleOrDefaultAsync(a => a.EntityName == nameof(Room) && a.EntityId == "101" && a.Action == "RoomQrRotated");
        Assert.NotNull(audit);
        Assert.Contains("PreviousQrKeyVersion", audit!.DetailsJson);
        Assert.Contains("NewQrKeyVersion", audit.DetailsJson);
    }

    [Fact]
    public void Test36_RotateRoomQr_IsPostAntiforgeryAndAuthorizedStaffOnly()
    {
        var method = typeof(GuestPortalController).GetMethod(nameof(GuestPortalController.RotateRoomQr));

        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(HttpPostAttribute), false).FirstOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).FirstOrDefault());

        var auth = method.GetCustomAttributes(typeof(AuthorizeAttribute), false).FirstOrDefault() as AuthorizeAttribute;
        Assert.NotNull(auth);
        Assert.Contains("Admin", auth!.Roles ?? string.Empty);
        Assert.Contains("Manager", auth.Roles ?? string.Empty);
        Assert.Contains("FrontDesk", auth.Roles ?? string.Empty);
    }

    [Fact]
    public async Task Test37_CrossPropertyTentCardToken_IsRejected()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var crossPropertyToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            RoomId = 101,
            PropertyId = 2,
            Mode = GuestPortalQrModes.TentCard,
            QrKeyVersion = 1,
            Context = GuestServiceQrRegistry.Room,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });

        var result = await controller.Access(crossPropertyToken);

        Assert.Equal(StatusCodes.Status404NotFound, controller.Response.StatusCode);
        Assert.Equal("Invalid", Assert.IsType<ViewResult>(result).ViewName);
    }

    [Fact]
    public async Task Test38_BusinessDateActiveStayResolution_UsesHotelBusinessDate()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        var businessDate = new DateTime(2026, 9, 18);
        db.HotelBusinessDates.Add(new HotelBusinessDate
        {
            CurrentBusinessDate = businessDate,
            IsOpen = true,
            OpenedAt = DateTime.UtcNow
        });

        var stay = await db.CheckIns.SingleAsync(c => c.Id == 501);
        stay.CheckInDate = businessDate.AddDays(-2);
        stay.CheckOutDate = businessDate;
        await db.SaveChangesAsync();

        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var (controller, _) = CreateController(db, nightAuditService: nightAudit);
        var token = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Room).Split('/').Last();

        var result = await controller.Access(token);
        var model = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(result).Model);

        Assert.True(model.HasStay);
        Assert.Equal(501, model.Stay!.Id);
    }

    [Fact]
    public async Task Test39_AllTenServiceContexts_RemainServerAuthoritative()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var services = new[]
        {
            GuestServiceQrRegistry.Room,
            GuestServiceQrRegistry.Food,
            GuestServiceQrRegistry.Housekeeping,
            GuestServiceQrRegistry.Concierge,
            GuestServiceQrRegistry.Spa,
            GuestServiceQrRegistry.Transport,
            GuestServiceQrRegistry.Valet,
            GuestServiceQrRegistry.Luggage,
            GuestServiceQrRegistry.WakeUp,
            GuestServiceQrRegistry.Assistance
        };

        foreach (var service in services)
        {
            controller.Response.StatusCode = StatusCodes.Status200OK;
            var token = controller.CreateCanonicalRoomAccessUrl(101, service).Split('/').Last();
            controller.Request.QueryString = new QueryString("?service=Food&roomId=999&checkInId=999");

            var result = await controller.Access(token);
            var model = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(result).Model);

            Assert.Equal(service, model.Context);
            Assert.Equal(101, model.Room!.ID);
            Assert.Equal(501, model.Stay!.Id);
            Assert.Equal(GuestServiceQrRegistry.GetByCode(service)!.TargetAnchor, model.TargetAnchor);
        }
    }

    [Fact]
    public async Task Test40_LaundryVenueTableAndPublicHotelQrContexts_AreOperationalAndScoped()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        var venue = new DiningVenue
        {
            PropertyId = 1,
            Code = "ALLDAY",
            Name = "Saffron All Day Dining",
            VenueType = DiningVenueType.AllDayDining,
            IsActive = true
        };
        db.DiningVenues.Add(venue);
        await db.SaveChangesAsync();

        var table = new DiningTable
        {
            PropertyId = 1,
            DiningVenueId = venue.Id,
            TableCode = "T12",
            DisplayName = "Table 12",
            QrKeyVersion = 3,
            IsEnabled = true
        };
        db.DiningTables.Add(table);
        db.FoodItems.Add(new FoodItem
        {
            Id = 41,
            VenueId = venue.Id,
            Name = "Truffle Mushroom Soup",
            Description = "Wild mushrooms, truffle oil and fresh herbs",
            Price = 650,
            Category = "Starters",
            PrepMinutes = 15,
            IsAvailable = true,
            IsRoomServiceEligible = false,
            IsDineInEligible = true,
            KitchenStation = "Pantry"
        });
        await db.SaveChangesAsync();

        var (controller, _) = CreateController(db);

        var laundryToken = controller.CreateCanonicalRoomAccessUrl(101, GuestServiceQrRegistry.Laundry).Split('/').Last();
        var laundryResult = await controller.Access(laundryToken);
        var laundryModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(laundryResult).Model);
        Assert.Equal(GuestServiceQrRegistry.Laundry, laundryModel.Context);
        Assert.Equal("#laundry", laundryModel.TargetAnchor);
        Assert.False(laundryModel.IsServiceDisabled);

        var venueToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 1,
            Context = GuestServiceQrRegistry.Venue,
            VenueId = venue.Id,
            Mode = GuestPortalQrModes.TentCard,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });
        var venueResult = await controller.Access(venueToken);
        var venueModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(venueResult).Model);
        Assert.True(venueModel.IsVenueDining);
        Assert.True(venueModel.CanOrderFood);
        Assert.Null(venueModel.Room);
        Assert.Equal("#menu", venueModel.TargetAnchor);

        var tableToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 1,
            Context = GuestServiceQrRegistry.Table,
            VenueId = venue.Id,
            TableId = table.Id,
            QrKeyVersion = table.QrKeyVersion,
            Mode = GuestPortalQrModes.TentCard,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });
        var tableResult = await controller.Access(tableToken);
        var tableModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(tableResult).Model);
        Assert.True(tableModel.IsTableDining);
        Assert.Equal("T12", tableModel.DiningTable!.TableCode);
        Assert.Equal("#menu", tableModel.TargetAnchor);

        await controller.OrderFood(new GuestFoodOrderInput
        {
            Token = tableToken,
            Notes = "Table QR smoke test",
            Items = [new GuestFoodItemQuantityInput { FoodItemId = 41, Quantity = 1 }]
        });

        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.DiningTableId == table.Id);
        Assert.Equal("TableDining", order.OrderSource);
        Assert.Equal("T12", order.TableNumber);
        Assert.Equal(venue.Id, order.VenueId);
        Assert.Equal("Pay At Venue", order.PaymentMethod);
        Assert.Equal("Queued", order.Items.Single().KitchenStatus);
        Assert.Equal("Pantry", order.Items.Single().KitchenStationSnapshot);

        var staleToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 1,
            Context = GuestServiceQrRegistry.Table,
            VenueId = venue.Id,
            TableId = table.Id,
            QrKeyVersion = table.QrKeyVersion - 1,
            Mode = GuestPortalQrModes.TentCard,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });
        controller.Response.StatusCode = StatusCodes.Status200OK;
        var staleResult = await controller.Access(staleToken);
        Assert.Equal("Invalid", Assert.IsType<ViewResult>(staleResult).ViewName);
        Assert.Equal(StatusCodes.Status400BadRequest, controller.Response.StatusCode);

        db.CompanyProfiles.Single().Web = "https://palace.sharannos.com";
        await db.SaveChangesAsync();
        controller.Response.StatusCode = StatusCodes.Status200OK;
        var hotelInfoToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 1,
            Context = GuestServiceQrRegistry.HotelInfo,
            Mode = GuestPortalQrModes.TentCard,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });
        var infoResult = await controller.Access(hotelInfoToken);
        var infoModel = Assert.IsType<GuestPortalPageViewModel>(Assert.IsType<ViewResult>(infoResult).Model);
        Assert.True(infoModel.IsPublicHotelInfo);
        Assert.Equal("#hotel-info", infoModel.TargetAnchor);
        Assert.Null(infoModel.Room);

        var websiteToken = controller.CreateToken(new GuestAccessTokenPayload
        {
            PropertyId = 1,
            Context = GuestServiceQrRegistry.HotelWebsite,
            Mode = GuestPortalQrModes.TentCard,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(365)
        });
        var websiteResult = Assert.IsType<RedirectResult>(await controller.Access(websiteToken));
        Assert.Equal("https://palace.sharannos.com", websiteResult.Url);
    }

    [Fact]
    public async Task Test41_QrDirectory_UsesHttpsOnlyWebsiteGatingAndDecodableActiveQrSvgs()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        db.CompanyProfiles.Single().Web = "http://not-secure.example.test";
        await db.SaveChangesAsync();

        var (controller, _) = CreateController(db);
        var directory = Assert.IsType<ViewResult>(await controller.QrDirectory());
        var model = Assert.IsType<RoomQrDirectoryViewModel>(directory.Model);

        Assert.Null(model.HotelWebsiteUrl);
        Assert.DoesNotContain(model.PublicQrs, q => q.Name == "Hotel Website");

        var room = Assert.Single(model.Rooms.Where(r => r.RoomName == "101"));
        Assert.Empty(room.ServiceQrs);
        Assert.False(string.IsNullOrWhiteSpace(room.QrSvg));
        Assert.Contains("<svg", room.QrSvg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("border-radius", room.QrSvg, StringComparison.OrdinalIgnoreCase);

        var decodedUrl = DecodeQrCode(room.AccessUrl);
        Assert.Equal(room.AccessUrl, decodedUrl);
        Assert.DoesNotContain("StayId", room.AccessUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CheckInId", room.AccessUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Maharani", room.AccessUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Gayatri", room.AccessUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("911", room.AccessUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test42_PrintTentCard_UsesPurposeLabelsAndDoesNotExposeTechnicalOrPiiText()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        var (controller, _) = CreateController(db);

        var result = Assert.IsType<ViewResult>(await controller.PrintTentCard(101, GuestServiceQrRegistry.Food));
        var model = Assert.IsType<PrintTentCardViewModel>(result.Model);

        Assert.Equal("ROOM 101", model.ServiceTitle);
        Assert.Equal(GuestServiceQrRegistry.Room, model.ServiceCode);
        Assert.Equal("101", model.RoomName);
        Assert.False(string.IsNullOrWhiteSpace(model.QrSvg));
        Assert.Equal(model.AccessUrl, DecodeQrCode(model.AccessUrl));

        var printableText = $"{model.HotelName} {model.ServiceTitle} Room {model.RoomName} {model.ServiceInstruction} {model.ServiceTagline}";
        Assert.DoesNotContain(model.AccessToken, printableText);
        Assert.DoesNotContain(model.AccessUrl, printableText);
        Assert.DoesNotContain("KEY V", printableText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FIXTURE", printableText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Princess Gayatri", printableText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test43_SmartQrDirectory_ExposesOnlyThreePhysicalFamiliesAndUniqueRoomPayloads()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        db.CompanyProfiles.Single().Web = "https://palace.sharannos.com";
        await db.SaveChangesAsync();

        var (controller, _) = CreateController(db);
        var directory = Assert.IsType<ViewResult>(await controller.QrDirectory());
        var model = Assert.IsType<RoomQrDirectoryViewModel>(directory.Model);

        Assert.Equal(2, model.TotalRooms);
        Assert.Equal(2, model.RoomQrReadyCount);
        Assert.Equal(0, model.RoomQrAttentionCount);
        Assert.Equal(0, model.DuplicatePayloadCount);
        Assert.Single(model.PublicQrs);
        Assert.Equal("Hotel Information", model.PublicQrs.Single().Name);
        Assert.Equal("https://palace.sharannos.com", model.HotelWebsiteUrl);

        var roomPayloads = model.Rooms.Select(r => r.AccessUrl).ToList();
        Assert.Equal(roomPayloads.Count, roomPayloads.Distinct(StringComparer.Ordinal).Count());
        foreach (var room in model.Rooms)
        {
            var token = room.AccessUrl.Split('/').Last();
            var (payload, error) = controller.UnprotectToken(token);
            Assert.Null(error);
            Assert.NotNull(payload);
            Assert.Equal(room.RoomId, payload!.RoomId);
            Assert.Equal(GuestServiceQrRegistry.Room, payload.Context);
            Assert.Equal(room.QrKeyVersion, payload.QrKeyVersion);
            Assert.Equal(GuestPortalQrModes.TentCard, payload.Mode);
        }
    }

    [Fact]
    public async Task Test44_NewActiveRoom_ImmediatelyHasDurableRoomQrWithoutProvisioning()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);
        db.Room.Add(new Room
        {
            ID = 505,
            PropertyId = 1,
            Name = "505",
            RoomType = "Lake Palace Room",
            Floor = 5,
            Status = 1,
            QrKeyVersion = 1
        });
        await db.SaveChangesAsync();

        var (controller, _) = CreateController(db);
        var directory = Assert.IsType<ViewResult>(await controller.QrDirectory());
        var model = Assert.IsType<RoomQrDirectoryViewModel>(directory.Model);
        var room505 = Assert.Single(model.Rooms.Where(r => r.RoomName == "505"));

        Assert.False(string.IsNullOrWhiteSpace(room505.AccessUrl));
        Assert.False(string.IsNullOrWhiteSpace(room505.QrSvg));
        var (payload, error) = controller.UnprotectToken(room505.AccessUrl.Split('/').Last());
        Assert.Null(error);
        Assert.Equal(505, payload!.RoomId);
        Assert.Equal(1, payload.PropertyId);
        Assert.Equal(1, payload.QrKeyVersion);
    }

    [Fact]
    public async Task Test45_RoomDirectoryPreviewAndPrintCard_UseSameDurableTentCardPayload()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedHotelDataAsync(db);

        var (controller, _) = CreateController(db);
        var directory = Assert.IsType<ViewResult>(await controller.QrDirectory());
        var model = Assert.IsType<RoomQrDirectoryViewModel>(directory.Model);
        var room101 = Assert.Single(model.Rooms.Where(r => r.RoomId == 101));

        var printResult = Assert.IsType<ViewResult>(await controller.PrintTentCard(101));
        var printModel = Assert.IsType<PrintTentCardViewModel>(printResult.Model);

        Assert.Equal(room101.AccessUrl, printModel.AccessUrl);
        var (payload, error) = controller.UnprotectToken(printModel.AccessUrl.Split('/').Last());
        Assert.Null(error);
        Assert.Equal(GuestPortalQrModes.TentCard, payload!.Mode);
        Assert.Equal(GuestServiceQrRegistry.Room, payload.Context);
        Assert.Equal(101, payload.RoomId);
    }
}
