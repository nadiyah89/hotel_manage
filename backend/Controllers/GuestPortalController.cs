using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Dotnetdashboard.ViewModels.GuestPortal;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using QRCoder;

namespace Dotnetdashboard.Controllers;

public class GuestPortalController : Controller
{
    private const string DurableRoomTokenPrefix = DurableRoomQrToken.Prefix;
    private readonly ApplicationDbContext db;
    private readonly IDataProtectionProvider dataProtectionProvider;
    private readonly PropertyConfigurationService propertyConfiguration;
    private readonly GuestRequestService guestRequestService;
    private readonly RoomServiceWorkflowService roomServiceWorkflow;
    private readonly BillingService? billingService;
    private readonly CashfreePaymentService? cashfreePaymentService;
    private readonly GuestPortalLinkOptions linkOptions;
    private readonly IWebHostEnvironment environment;
    private readonly INightAuditService? nightAuditService;
    private readonly ITenantContext? tenantContext;
    private readonly IPropertyServiceCatalogService? catalogService;
    private readonly Dotnetdashboard.Application.Laundry.LaundryService? laundryService;
    private readonly Dotnetdashboard.Application.Wellness.SpaService? spaService;
    private readonly IDataProtector _protector;
    private static readonly JsonSerializerOptions TokenJsonOptions = new(JsonSerializerDefaults.Web);

    public GuestPortalController(
        ApplicationDbContext db,
        IDataProtectionProvider dataProtectionProvider,
        PropertyConfigurationService propertyConfiguration,
        GuestRequestService guestRequestService,
        RoomServiceWorkflowService roomServiceWorkflow,
        BillingService? billingService = null,
        CashfreePaymentService? cashfreePaymentService = null,
        IOptions<GuestPortalLinkOptions>? linkOptions = null,
        IWebHostEnvironment? environment = null,
        INightAuditService? nightAuditService = null,
        ITenantContext? tenantContext = null,
        IPropertyServiceCatalogService? catalogService = null,
        Dotnetdashboard.Application.Laundry.LaundryService? laundryService = null,
        Dotnetdashboard.Application.Wellness.SpaService? spaService = null)
    {
        this.db = db;
        this.dataProtectionProvider = dataProtectionProvider;
        this.propertyConfiguration = propertyConfiguration;
        this.guestRequestService = guestRequestService;
        this.roomServiceWorkflow = roomServiceWorkflow;
        this.billingService = billingService;
        this.cashfreePaymentService = cashfreePaymentService;
        this.linkOptions = linkOptions?.Value ?? new GuestPortalLinkOptions();
        this.environment = environment ?? new FakeGuestPortalEnvironment();
        this.nightAuditService = nightAuditService;
        this.tenantContext = tenantContext;
        this.catalogService = catalogService;
        this.laundryService = laundryService;
        this.spaService = spaService;
        this._protector = dataProtectionProvider.CreateProtector("SharannOS.GuestPortal.AccessToken.v1");
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null) throw new HotelScopeUnavailableException();
        var current = await tenantContext.GetCurrentAsync();
        return current.PropertyId;
    }

    private async Task<bool> CanAccessPropertyAsync(int propertyId)
    {
        if (tenantContext == null) return false;
        return await tenantContext.CanAccessPropertyAsync(propertyId);
    }

    [HttpGet]
    [Route("GuestPortal")]
    [Route("GuestPortal/Index")]
    public IActionResult Index()
    {
        return View("Invalid", "Please scan a valid SharannOS guest QR code.");
    }

    private async Task<(Room? Room, string? Error)> ValidateActiveRoomTokenAsync(GuestAccessTokenPayload payload)
    {
        if (!payload.RoomId.HasValue) return (null, null);

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == payload.RoomId.Value && r.Status == 1);
        var error = HotelGuestRoomCapabilityRules.Validate(payload, room?.ID, room?.PropertyId, room?.Status, room?.QrKeyVersion);
        if (error != null) return (null, error);
        if (!await db.HotelProperties.AnyAsync(p => p.Id == payload.PropertyId && p.Status == "Active" && p.Tenant != null && p.Tenant.Status == "Active"))
            return (null, "Guest services are not available for this property.");

        return (room, null);
    }

    [NonAction]
    public async Task<(Room? Room, CheckIn? Stay)> ValidateResidentCapabilityAsync(string? token, int roomId)
    {
        var (payload, _) = UnprotectToken(token);
        if (payload?.RoomId != roomId) return (null, null);
        var (room, error) = await ValidateActiveRoomTokenAsync(payload);
        if (room == null || error != null || !await db.HotelProperties.AnyAsync(p => p.Id == room.PropertyId &&
            p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active && p.Tenant != null && p.Tenant.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active)) return (null, null);
        var stay = await FindActiveStayAsync(roomId, room.PropertyId);
        return stay?.PropertyId == room.PropertyId && stay.RoomId == roomId ? (room, stay) : (null, null);
    }

    [HttpGet]
    [Route("GuestPortal/Access/{token?}")]
    public async Task<IActionResult> Access(string token)
    {
        var (payload, error) = UnprotectToken(token);
        if (payload == null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Invalid", error ?? "This guest access link is invalid.");
        }
        if (!await db.HotelProperties.AnyAsync(p => p.Id == payload.PropertyId && p.Status == "Active" && p.Tenant != null && p.Tenant.Status == "Active"))
            return NotFound("Guest access is not available for this property.");

        if (payload.Context.Equals(GuestServiceQrRegistry.HotelWebsite, StringComparison.OrdinalIgnoreCase))
        {
            var hotel = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == payload.PropertyId);
            var websiteUrl = hotel?.Web?.Trim();
            if (!IsSafeWebsiteUrl(websiteUrl))
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                return View("Invalid", "The hotel website QR is not configured yet.");
            }

            return Redirect(websiteUrl!);
        }

        var (room, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            if (roomError.Contains("retired or rotated") || roomError.Contains("legacy room QR code"))
            {
                Response.StatusCode = StatusCodes.Status403Forbidden;
            }
            else
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
            }
            return View("Invalid", roomError);
        }

        if (room != null)
            Response.Cookies.Append("SharannOS.ResidentCapability", token, new CookieOptions
            {
                HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/Guest",
                Expires = new DateTimeOffset(DateTime.SpecifyKind(payload.ExpiresAtUtc, DateTimeKind.Utc))
            });

        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (IsPublicOrDiningContext(payload.Context))
        {
            var scopedError = await ValidateScopedQrTokenAsync(payload);
            if (scopedError != null)
            {
                Response.StatusCode = scopedError.Contains("retired", StringComparison.OrdinalIgnoreCase)
                    ? StatusCodes.Status400BadRequest
                    : StatusCodes.Status404NotFound;
                return View("Invalid", scopedError);
            }

            var publicModel = await BuildPortalAsync(payload, token);
            return View(publicModel);
        }

        var serviceDef = GuestServiceQrRegistry.GetByCode(payload.Context) ?? GuestServiceQrRegistry.AllServices[0];

        if (!serviceDef.IsEnabled(settings))
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return View("Invalid", $"{serviceDef.Title} is currently disabled for this property.");
        }

        var model = await BuildPortalAsync(payload, token);
        if (model.Room == null && payload.Context.Equals("Room", StringComparison.OrdinalIgnoreCase))
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("Invalid", "This room QR code no longer points to an active room.");
        }

        return View(model);
    }

    private async Task<string?> ValidateScopedQrTokenAsync(GuestAccessTokenPayload payload)
    {
        if (payload.Context.Equals(GuestServiceQrRegistry.HotelInfo, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (payload.Context.Equals(GuestServiceQrRegistry.Venue, StringComparison.OrdinalIgnoreCase))
        {
            if (!payload.VenueId.HasValue)
            {
                return "This dining venue QR is incomplete.";
            }

            var venueExists = await db.DiningVenues.AsNoTracking()
                .AnyAsync(v => v.Id == payload.VenueId.Value && v.PropertyId == payload.PropertyId && v.IsActive);
            return venueExists ? null : "This dining venue QR no longer points to an active venue.";
        }

        if (payload.Context.Equals(GuestServiceQrRegistry.Table, StringComparison.OrdinalIgnoreCase))
        {
            if (!payload.VenueId.HasValue || !payload.TableId.HasValue)
            {
                return "This restaurant table QR is incomplete.";
            }

            var table = await db.DiningTables.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == payload.TableId.Value
                    && t.DiningVenueId == payload.VenueId.Value
                    && t.PropertyId == payload.PropertyId
                    && t.IsEnabled);

            if (table == null)
            {
                return "This restaurant table QR no longer points to an active table.";
            }

            if (payload.Mode == GuestPortalQrModes.TentCard && payload.QrKeyVersion != table.QrKeyVersion)
            {
                return "This restaurant table QR has been retired or rotated by hotel management.";
            }
        }

        return null;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OrderFood(GuestFoodOrderInput input)
    {
        var (payload, error) = UnprotectToken(input.Token);
        if (payload == null)
        {
            TempData["GuestError"] = error ?? "Your guest access link is invalid.";
            return RedirectToAction(nameof(Index));
        }

        if (payload.Context.Equals(GuestServiceQrRegistry.Venue, StringComparison.OrdinalIgnoreCase) ||
            payload.Context.Equals(GuestServiceQrRegistry.Table, StringComparison.OrdinalIgnoreCase))
        {
            return await OrderVenueFoodAsync(payload, input);
        }

        if (payload.RoomId == null)
        {
            TempData["GuestError"] = "This QR does not support room-service ordering.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var (room, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Index));
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Room-service ordering is available only for an active in-house stay.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (!settings.EnableRoomService)
        {
            TempData["GuestError"] = "In-room dining is not enabled for this property right now.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var items = input.Items
            .Where(i => i.Quantity > 0)
            .Select(i => (i.FoodItemId, i.Quantity))
            .ToArray();

        if (items.Length == 0)
        {
            TempData["GuestError"] = "Please add at least one menu item before placing your order.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var duplicateWindow = DateTime.UtcNow.AddSeconds(-45);
        var requestedIds = items.Select(i => i.FoodItemId).OrderBy(i => i).ToArray();
        var requestedQuantity = items.Sum(i => i.Quantity);
        var recentOrders = await db.FoodOrders
            .Include(o => o.Items)
            .Where(o => o.RoomId == stay.RoomId
                && o.GuestName == stay.GuestName
                && o.CreatedAt >= duplicateWindow)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();
        var duplicateOrder = recentOrders.FirstOrDefault(o =>
            o.Items.Select(i => i.FoodItemId).OrderBy(id => id).SequenceEqual(requestedIds) &&
            o.Items.Sum(i => i.Quantity) == requestedQuantity);

        if (duplicateOrder != null)
        {
            TempData["GuestSuccess"] = $"Order #{duplicateOrder.Id} is already in the kitchen queue. Current status: {duplicateOrder.Status}.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var (createError, order) = await roomServiceWorkflow.CreateRoomServiceOrderAsync(
            stay.RoomId,
            stay.GuestName,
            stay.MobileNo,
            items,
            input.Notes,
            "GuestPortal",
            payload.PropertyId);

        if (createError != null || order == null)
        {
            TempData["GuestError"] = createError ?? "Food order could not be placed.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var paymentMethod = string.IsNullOrWhiteSpace(input.PaymentMethod) ? "Bill To Room" : input.PaymentMethod.Trim();
        if (paymentMethod == "UPI QR")
        {
            order.PaymentMethod = "UPI QR";
            order.PaymentStatus = "Awaiting Verification";
            await db.SaveChangesAsync();
            TempData["PendingPaymentOrderId"] = order.Id;
            TempData["GuestSuccess"] = $"Order #{order.Id} received. Please complete UPI payment using the QR code below.";
        }
        else if (paymentMethod == "Online Gateway")
        {
            if (cashfreePaymentService == null || !cashfreePaymentService.IsConfigured)
            {
                order.PaymentMethod = "Bill To Room";
                order.PaymentStatus = "Pending";
                await db.SaveChangesAsync();
                TempData["GuestError"] = $"Online payment gateway is not configured. Order #{order.Id} was safely placed as Bill To Room.";
                return RedirectToAction(nameof(Access), new { token = input.Token });
            }

            order.PaymentMethod = "Online Gateway";
            order.PaymentStatus = "Awaiting Gateway";
            order.CashfreeOrderId = $"GP-{order.Id}";
            await db.SaveChangesAsync();
            var returnUrl = Url.Action("VerifyPayment", "Guest",
                new { id = order.Id, token = order.PublicToken }, Request.Scheme);
            var gatewayOrder = string.IsNullOrWhiteSpace(returnUrl)
                ? null
                : await cashfreePaymentService.CreateOrderAsync(order, returnUrl);
            if (gatewayOrder == null || string.IsNullOrWhiteSpace(gatewayOrder.PaymentSessionId))
            {
                order.PaymentMethod = "Bill To Room";
                order.PaymentStatus = "Pending";
                await db.SaveChangesAsync();
                TempData["GuestError"] = $"Online checkout could not start. Order #{order.Id} was placed as Bill To Room.";
                return RedirectToAction(nameof(Access), new { token = input.Token });
            }

            order.CashfreePaymentSessionId = gatewayOrder.PaymentSessionId;
            order.CashfreeOrderStatus = gatewayOrder.OrderStatus;
            await db.SaveChangesAsync();
            return RedirectToAction("Pay", "Guest", new { id = order.Id, token = order.PublicToken });
        }
        else
        {
            order.PaymentMethod = "Bill To Room";
            order.PaymentStatus = "Pending";
            await db.SaveChangesAsync();
            TempData["GuestSuccess"] = $"Order #{order.Id} sent to In-Room Dining and Kitchen.";
        }

        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestLaundry([FromForm] GuestLaundryRequestInput input)
    {
        var (payload, error) = UnprotectToken(input.Token);
        if (payload == null || !payload.RoomId.HasValue)
        {
            TempData["GuestError"] = error ?? "Invalid session. Please rescan room QR.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var (_, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (!settings.EnableLaundryService)
        {
            TempData["GuestError"] = "Laundry & Valet service is currently unavailable for this property.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Laundry orders are reserved for checked-in resident guests.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == payload.RoomId.Value && r.PropertyId == payload.PropertyId);
        var roomName = room?.Name ?? payload.RoomId.Value.ToString();

        var order = new LaundryOrder
        {
            CheckInId = stay.Id,
            RoomId = stay.RoomId,
            RoomName = roomName,
            GuestName = stay.GuestName,
            ServiceType = string.IsNullOrWhiteSpace(input.ServiceType) ? "Laundry" : input.ServiceType,
            ItemCount = Math.Max(1, input.ItemCount),
            ItemDetails = input.ItemDetails ?? string.Empty,
            Amount = input.EstimatedAmount > 0 ? input.EstimatedAmount : 150m * Math.Max(1, input.ItemCount),
            TaxAmount = decimal.Round((input.EstimatedAmount > 0 ? input.EstimatedAmount : 150m * Math.Max(1, input.ItemCount)) * 0.18m, 2, MidpointRounding.AwayFromZero)
        };

        if (laundryService != null)
        {
            await laundryService.CreateOrderAsync(order, "Guest Portal", payload.PropertyId);
        }
        else
        {
            order.Status = LaundryOrderStatus.PickupRequested;
            order.CreatedAt = DateTime.UtcNow;
            order.TotalAmount = order.Amount + order.TaxAmount;
            db.LaundryOrders.Add(order);
            await db.SaveChangesAsync();
        }

        TempData["GuestSuccess"] = $"Laundry pickup request #{order.Id} submitted. Housekeeping will arrive at Room #{roomName} shortly.";
        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BookSpaTreatment([FromForm] GuestSpaBookingInput input)
    {
        var (payload, error) = UnprotectToken(input.Token);
        if (payload == null || !payload.RoomId.HasValue)
        {
            TempData["GuestError"] = error ?? "Invalid session. Please rescan room QR.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var (_, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (!settings.EnableSpaModule)
        {
            TempData["GuestError"] = "Spa & Wellness treatments are currently unavailable for this property.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Spa bookings via room QR require an active resident stay.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var service = await db.SpaServiceItems.FirstOrDefaultAsync(s => s.Id == input.ServiceItemId && s.PropertyId == payload.PropertyId && s.IsActive);
        if (service == null)
        {
            TempData["GuestError"] = "Selected wellness treatment is unavailable.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == payload.RoomId.Value && r.PropertyId == payload.PropertyId);
        var roomName = room?.Name ?? payload.RoomId.Value.ToString();

        // Assign first available therapist and treatment room for property
        var therapist = await db.SpaTherapists.FirstOrDefaultAsync(t => t.PropertyId == payload.PropertyId && t.IsActive);
        var treatmentRoom = service.RequiresTreatmentRoom
            ? await db.SpaTreatmentRooms.FirstOrDefaultAsync(r => r.PropertyId == payload.PropertyId && r.Status == "Active")
            : null;

        var scheduledTime = input.PreferredTime > DateTime.UtcNow ? input.PreferredTime : DateTime.UtcNow.AddHours(2);

        var booking = new Dotnetdashboard.Domain.Wellness.SpaBooking
        {
            PropertyId = payload.PropertyId,
            CheckInId = stay.Id,
            RoomId = stay.RoomId,
            RoomName = roomName,
            GuestName = stay.GuestName,
            MobileNo = stay.MobileNo ?? string.Empty,
            ServiceItemId = service.Id,
            ServiceName = service.Name,
            TherapistId = therapist?.Id,
            TherapistName = therapist?.Name ?? "Spa Specialist",
            TreatmentRoomId = treatmentRoom?.Id,
            TreatmentRoomName = treatmentRoom?.RoomName ?? "Spa Treatment Suite",
            ScheduledStartTime = scheduledTime,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? "Booked via Room QR Portal" : input.Notes,
            Status = "Requested"
        };

        if (spaService != null)
        {
            var (bookErr, createdBooking) = await spaService.BookTreatmentAsync(booking, "Guest Portal", payload.PropertyId);
            if (!string.IsNullOrEmpty(bookErr))
            {
                TempData["GuestError"] = $"Unable to schedule appointment: {bookErr}";
                return RedirectToAction(nameof(Access), new { token = input.Token });
            }
        }
        else
        {
            booking.CreatedAt = DateTime.UtcNow;
            db.SpaBookings.Add(booking);
            await db.SaveChangesAsync();
        }

        TempData["GuestSuccess"] = $"Your {service.Name} treatment has been requested for {scheduledTime:dd-MMM HH:mm}. The Spa Desk will confirm your appointment.";
        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    private async Task<IActionResult> OrderVenueFoodAsync(GuestAccessTokenPayload payload, GuestFoodOrderInput input)
    {
        var scopeError = await ValidateScopedQrTokenAsync(payload);
        if (scopeError != null)
        {
            TempData["GuestError"] = scopeError;
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (!settings.EnableRestaurantPos)
        {
            TempData["GuestError"] = "Restaurant ordering is not enabled for this property right now.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var venue = payload.VenueId.HasValue
            ? await db.DiningVenues.AsNoTracking().FirstOrDefaultAsync(v => v.Id == payload.VenueId.Value && v.PropertyId == payload.PropertyId && v.IsActive)
            : null;
        if (venue == null)
        {
            TempData["GuestError"] = "This dining venue QR is no longer active.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        Dotnetdashboard.Domain.Dining.DiningTable? table = null;
        if (payload.Context.Equals(GuestServiceQrRegistry.Table, StringComparison.OrdinalIgnoreCase))
        {
            table = payload.TableId.HasValue
                ? await db.DiningTables.AsNoTracking().FirstOrDefaultAsync(t => t.Id == payload.TableId.Value && t.DiningVenueId == venue.Id && t.PropertyId == payload.PropertyId && t.IsEnabled)
                : null;
            if (table == null || table.QrKeyVersion != payload.QrKeyVersion)
            {
                TempData["GuestError"] = "This restaurant table QR is invalid or has been retired.";
                return RedirectToAction(nameof(Access), new { token = input.Token });
            }
        }

        var requested = input.Items.Where(i => i.Quantity > 0).ToArray();
        if (requested.Length == 0)
        {
            TempData["GuestError"] = "Please add at least one menu item before placing your order.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var itemIds = requested.Select(i => i.FoodItemId).ToArray();
        var menuItems = await db.FoodItems
            .Where(i => itemIds.Contains(i.Id) && i.IsAvailable && !i.IsSoldOut && !i.IsArchived && i.IsDineInEligible && i.VenueId == venue.Id)
            .ToDictionaryAsync(i => i.Id);
        if (menuItems.Count == 0)
        {
            TempData["GuestError"] = "Selected menu items are not available for this venue.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var order = new FoodOrder
        {
            PropertyId = payload.PropertyId,
            VenueId = venue.Id,
            DiningTableId = table?.Id,
            TableNumber = table?.TableCode ?? string.Empty,
            OrderSource = table != null ? "TableDining" : "VenueDining",
            RoomName = string.Empty,
            GuestName = table != null ? $"Guest at {(string.IsNullOrWhiteSpace(table.DisplayName) ? table.TableCode : table.DisplayName)}" : $"Guest at {venue.Name}",
            MobileNo = string.Empty,
            Notes = input.Notes ?? string.Empty,
            Status = "New",
            PaymentMethod = "Pay At Venue",
            PaymentStatus = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        foreach (var request in requested)
        {
            if (!menuItems.TryGetValue(request.FoodItemId, out var item)) continue;
            var amount = item.Price * request.Quantity;
            order.Items.Add(new FoodOrderItem
            {
                FoodItemId = item.Id,
                ItemName = item.Name,
                Price = item.Price,
                BasePrice = item.Price,
                Quantity = request.Quantity,
                Amount = amount,
                KitchenStationSnapshot = item.KitchenStation,
                CourseType = string.IsNullOrWhiteSpace(item.Category) ? "Main" : item.Category,
                KitchenStatus = "Queued"
            });
            order.SubTotal += amount;
        }

        if (!order.Items.Any())
        {
            TempData["GuestError"] = "Selected menu items are not available for this venue.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        order.TotalAmount = order.SubTotal + order.ServiceCharge;
        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();

        TempData["GuestSuccess"] = table != null
            ? $"Order #{order.Id} sent to kitchen for {venue.Name}, Table {table.TableCode}."
            : $"Order #{order.Id} sent to kitchen for {venue.Name}.";
        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyPayment(GuestPaymentVerificationInput input)
    {
        var (payload, error) = UnprotectToken(input.Token);
        if (payload == null || payload.RoomId == null)
        {
            TempData["GuestError"] = error ?? "Your guest access link is invalid.";
            return RedirectToAction(nameof(Index));
        }

        var (room, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Index));
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Payment verification is available only for an active in-house stay.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        if (input.OrderId <= 0)
        {
            TempData["GuestError"] = "A valid Order ID is required for verification.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var order = await db.FoodOrders.FirstOrDefaultAsync(o => o.Id == input.OrderId && o.RoomId == stay.RoomId);
        if (order == null)
        {
            TempData["GuestError"] = $"Order #{input.OrderId} was not found for Room {stay.RoomId}.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        if (order.PaymentStatus == "Paid")
        {
            TempData["GuestSuccess"] = $"Order #{order.Id} payment has already been verified and settled.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        TempData["GuestError"] = order.PaymentMethod == "Online Gateway"
            ? "Gateway payment is still being verified. Please check the order status shortly."
            : "UPI QR payments require staff ledger verification before an order is marked paid.";
        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestTrayPickup(string token, int orderId)
    {
        var (payload, error) = UnprotectToken(token);
        if (payload == null || payload.RoomId == null)
        {
            TempData["GuestError"] = error ?? "Your guest access link is invalid.";
            return RedirectToAction(nameof(Index));
        }

        var (room, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Index));
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Tray pickup is available only for an active in-house stay.";
            return RedirectToAction(nameof(Access), new { token });
        }

        var order = await db.FoodOrders.FirstOrDefaultAsync(o => o.Id == orderId && o.RoomId == stay.RoomId);
        if (order == null)
        {
            TempData["GuestError"] = "Order not found for this room.";
            return RedirectToAction(nameof(Access), new { token });
        }

        var pickupError = await roomServiceWorkflow.RequestTrayPickupAsync(orderId, $"Guest:Room{stay.RoomId}");
        if (pickupError != null)
        {
            TempData["GuestError"] = pickupError;
        }
        else
        {
            TempData["GuestSuccess"] = $"Tray clearance request sent for Order #{orderId}. Floor service has been notified.";
        }

        return RedirectToAction(nameof(Access), new { token });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestService(GuestServiceRequestInput input)
    {
        var (payload, error) = UnprotectToken(input.Token);
        if (payload == null || payload.RoomId == null)
        {
            TempData["GuestError"] = error ?? "Your guest access link is invalid.";
            return RedirectToAction(nameof(Index));
        }

        var (room, roomError) = await ValidateActiveRoomTokenAsync(payload);
        if (roomError != null)
        {
            TempData["GuestError"] = roomError;
            return RedirectToAction(nameof(Index));
        }

        var stay = await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId);
        if (stay == null)
        {
            TempData["GuestError"] = "Guest requests are available only for an active in-house stay.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var category = NormalizeCategory(input.Category);
        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        if (catalogService != null)
        {
            var (isAllowed, reason, catalogItem) = await catalogService.CanGuestRequestServiceAsync(payload.PropertyId, input.Category, requireGuestPortalVisibility: true);
            if (!isAllowed)
            {
                TempData["GuestError"] = reason ?? "That guest service is not enabled for this property right now.";
                return RedirectToAction(nameof(Access), new { token = input.Token });
            }
            if (catalogItem != null)
            {
                category = catalogItem.ServiceCategory;
            }
        }
        else if (!IsServiceAllowedForGuest(category, settings))
        {
            TempData["GuestError"] = "That guest service is not enabled for this property right now.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var description = BuildGuestDescription(category, input.Description);

        var duplicate = await db.GuestServiceRequests
            .Where(r => r.CheckInId == stay.Id
                && r.RoomId == stay.RoomId
                && r.Category == category
                && GuestRequestStatus.ActiveStatuses.Contains(r.Status)
                && r.CreatedAt >= DateTime.UtcNow.AddMinutes(-5))
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync();

        if (duplicate != null)
        {
            TempData["GuestSuccess"] = $"Request #{duplicate.Id} is already open. Current status: {duplicate.Status}.";
            return RedirectToAction(nameof(Access), new { token = input.Token });
        }

        var request = await guestRequestService.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = stay.RoomId,
            RoomName = await db.Room.Where(r => r.ID == stay.RoomId).Select(r => r.Name).FirstOrDefaultAsync() ?? stay.RoomId.ToString(),
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            Category = category,
            Description = description,
            Priority = category is GuestRequestCategory.Maintenance ? "High" : "Normal",
            CreatedBy = "GuestPortal"
        }, payload.PropertyId);

        TempData["GuestSuccess"] = $"Request #{request.Id} received. Current status: {request.Status}.";
        return RedirectToAction(nameof(Access), new { token = input.Token });
    }

    private bool CanAccessProperty(int propertyId)
    {
        if (tenantContext == null) return false;
        try
        {
            return tenantContext.CanAccessPropertyAsync(propertyId).GetAwaiter().GetResult();
        }
        catch
        {
            return false;
        }
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "roomId")]
    public IActionResult RoomQr(int roomId, string context = "Room", int days = 0, string mode = GuestPortalQrModes.TentCard)
    {
        if (roomId <= 0) return BadRequest("A valid roomId is required.");
        var room = db.Room.AsNoTracking().FirstOrDefault(r => r.ID == roomId && r.Status == 1);
        if (room == null || !CanAccessProperty(room.PropertyId)) return NotFound("Active room not found.");

        var (token, url, expiresAtUtc) = CreateRoomAccess(roomId, context, days, mode, room.QrKeyVersion, room.PropertyId);

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        var qrCode = new SvgQRCode(data);
        Response.Headers["X-SharannOS-QR-URL"] = url;
        return Content(CreateQrSvg(data, 8), "image/svg+xml");
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "roomId")]
    public IActionResult RoomAccessLink(int roomId, string context = "Room", int days = 30)
    {
        if (roomId <= 0) return BadRequest(new { error = "A valid roomId is required." });
        var room = db.Room.AsNoTracking().FirstOrDefault(r => r.ID == roomId && r.Status == 1);
        if (room == null || !CanAccessProperty(room.PropertyId)) return NotFound(new { error = "Active room not found." });

        var (token, url, expiresAtUtc) = CreateRoomAccess(roomId, context, days, GuestPortalQrModes.Transient, room.QrKeyVersion, room.PropertyId);
        return Json(new
        {
            url,
            token,
            mode = GuestPortalQrModes.Transient,
            context = string.IsNullOrWhiteSpace(context) ? "Room" : context.Trim(),
            expiresAtUtc,
            expiresInDays = NormalizeTokenDays(days),
            publicBaseUrl = ResolvePublicBaseUrl()
        });
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "roomId")]
    public async Task<IActionResult> RotateRoomQr(int roomId, string? returnUrl = null)
    {
        if (roomId <= 0) return BadRequest("A valid roomId is required.");

        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1);
        if (room == null || !await CanAccessPropertyAsync(room.PropertyId)) return NotFound("Active room not found.");

        var previousVersion = room.QrKeyVersion;
        room.QrKeyVersion++;
        room.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var actor = User?.Identity?.Name ?? "Staff";
        var auditEntry = new HotelAuditLog
        {
            EntityName = nameof(Room),
            EntityId = room.ID.ToString(),
            Action = "RoomQrRotated",
            Actor = actor,
            Timestamp = DateTime.UtcNow,
            Channel = AuditChannel.WebAdmin,
            DetailsJson = JsonSerializer.Serialize(new
            {
                RoomId = room.ID,
                RoomName = room.Name,
                PropertyId = room.PropertyId,
                PreviousQrKeyVersion = previousVersion,
                NewQrKeyVersion = room.QrKeyVersion,
                RotatedBy = actor,
                TimestampUtc = DateTime.UtcNow
            })
        };
        db.HotelAuditLogs.Add(auditEntry);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room {room.Name} QR key rotated to Version {room.QrKeyVersion}. All previously printed physical tent cards and service QR passes for Room {room.Name} are now revoked. Please reprint and replace physical cards.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction(nameof(QrDirectory));
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> QrDirectory()
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var today = await ResolveBusinessDateAsync();
        var departedIds = await db.StayDepartures.Select(d => d.CheckInId).ToListAsync();
        var activeStaysList = await db.CheckIns
            .AsNoTracking()
            .Where(c => c.PropertyId == currentPropertyId && c.CheckInDate.Date <= today && c.CheckOutDate.Date >= today && !departedIds.Contains(c.Id))
            .OrderByDescending(c => c.CheckInDate)
            .ToListAsync();
        var activeStays = activeStaysList
            .GroupBy(c => c.RoomId)
            .ToDictionary(g => g.Key, g => g.First());

        var rooms = await db.Room
            .AsNoTracking()
            .Where(r => r.Status == 1 && r.PropertyId == currentPropertyId)
            .OrderBy(r => r.Name)
            .ToListAsync();

        var settings = await propertyConfiguration.GetSettingsAsync(currentPropertyId);

        var items = new List<RoomQrPassItemViewModel>();
        var venueQrItems = new List<VenueQrItemViewModel>();
        var publicQrItems = new List<PublicQrItemViewModel>();
        using var generator = new QRCodeGenerator();

        foreach (var r in rooms)
        {
            var (primaryToken, primaryUrl, primaryExpiresAt) = CreateRoomAccess(r.ID, GuestServiceQrRegistry.Room, mode: GuestPortalQrModes.TentCard, qrKeyVersion: r.QrKeyVersion, propertyId: r.PropertyId);
            using var data = generator.CreateQrCode(primaryUrl, QRCodeGenerator.ECCLevel.Q);
            var qrSvg = CreateQrSvg(data, 6);

            activeStays.TryGetValue(r.ID, out var stay);

            var roomItem = new RoomQrPassItemViewModel
            {
                RoomId = r.ID,
                RoomName = r.Name,
                RoomType = r.RoomType ?? string.Empty,
                Floor = r.Floor,
                Price = r.Price,
                IsOccupied = stay != null,
                CurrentGuestName = stay?.GuestName,
                StayId = stay?.Id,
                QrKeyVersion = r.QrKeyVersion,
                AccessToken = primaryToken,
                AccessUrl = primaryUrl,
                QrSvg = qrSvg,
                GeneratedAtUtc = DateTime.UtcNow,
                ExpiresAtUtc = primaryExpiresAt
            };

            items.Add(roomItem);
        }

        var hotel = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == currentPropertyId) ?? await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync();
        var websiteUrl = hotel?.Web?.Trim();
        var hasWebsite = !string.IsNullOrWhiteSpace(websiteUrl) &&
            Uri.TryCreate(websiteUrl, UriKind.Absolute, out var websiteUri) &&
            websiteUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var venues = await db.DiningVenues.AsNoTracking().Where(v => v.IsActive && v.PropertyId == currentPropertyId).OrderBy(v => v.SortOrder).ThenBy(v => v.Name).ToListAsync();
        foreach (var venue in venues)
        {
            var (venueToken, venueUrl, _) = CreateScopedAccess(GuestServiceQrRegistry.Venue, venueId: venue.Id, propertyId: venue.PropertyId);
            using var venueData = generator.CreateQrCode(venueUrl, QRCodeGenerator.ECCLevel.Q);
            venueQrItems.Add(new VenueQrItemViewModel
            {
                Name = $"Venue Menu - {venue.Name}",
                Context = GuestServiceQrRegistry.Venue,
                Status = "ACTIVE",
                VenueId = venue.Id,
                AccessUrl = venueUrl,
                QrSvg = CreateQrSvg(venueData, 6)
            });
        }

        var tables = await db.DiningTables
            .Include(t => t.DiningVenue)
            .AsNoTracking()
            .Where(t => t.IsEnabled && t.PropertyId == currentPropertyId && t.DiningVenue != null && t.DiningVenue.IsActive)
            .OrderBy(t => t.DiningVenue!.SortOrder)
            .ThenBy(t => t.TableCode)
            .ToListAsync();
        foreach (var table in tables)
        {
            var (tableToken, tableUrl, _) = CreateScopedAccess(GuestServiceQrRegistry.Table, venueId: table.DiningVenueId, tableId: table.Id, qrKeyVersion: table.QrKeyVersion, propertyId: table.PropertyId);
            using var tableData = generator.CreateQrCode(tableUrl, QRCodeGenerator.ECCLevel.Q);
            venueQrItems.Add(new VenueQrItemViewModel
            {
                Name = $"{table.DiningVenue?.Name ?? "Restaurant"} - Table {table.TableCode}",
                Context = GuestServiceQrRegistry.Table,
                Status = "ACTIVE",
                VenueId = table.DiningVenueId,
                TableId = table.Id,
                AccessUrl = tableUrl,
                QrSvg = CreateQrSvg(tableData, 6)
            });
        }

        var (hotelInfoToken, hotelInfoUrl, _) = CreateScopedAccess(GuestServiceQrRegistry.HotelInfo, propertyId: currentPropertyId);
        using var infoData = generator.CreateQrCode(hotelInfoUrl, QRCodeGenerator.ECCLevel.Q);
        publicQrItems.Add(new PublicQrItemViewModel
        {
            Name = "Hotel Information",
            Status = "ACTIVE",
            AccessUrl = hotelInfoUrl,
            QrSvg = CreateQrSvg(infoData, 6)
        });

        var vm = new RoomQrDirectoryViewModel
        {
            HotelName = hotel?.HotelName ?? "Sharann Luxury Palace & Resorts",
            HotelWebsiteUrl = hasWebsite ? websiteUrl : null,
            ActiveVenueCount = venues.Count,
            ActiveTableCount = tables.Count,
            HasVenueQrDestination = venues.Any(),
            HasTableQrDestination = tables.Any(),
            VenueQrs = venueQrItems,
            PublicQrs = publicQrItems,
            GeneratedAtUtc = DateTime.UtcNow,
            TotalRooms = rooms.Count,
            OccupiedRooms = activeStays.Count,
            Items = items
        };

        return View(vm);
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> PrintRoomQrBatch(int? floor = null, int? categoryId = null, string? rooms = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var query = db.Room.AsNoTracking().Where(r => r.Status == 1 && r.PropertyId == currentPropertyId);
        if (floor.HasValue)
        {
            query = query.Where(r => r.Floor == floor.Value);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(r => r.RoomCategoryId == categoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(rooms))
        {
            var selected = rooms.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(v => int.TryParse(v, out var id) ? id : 0)
                .Where(id => id > 0)
                .ToHashSet();
            query = query.Where(r => selected.Contains(r.ID));
        }

        var roomList = await query.OrderBy(r => r.Floor).ThenBy(r => r.Name).ToListAsync();
        var hotel = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == currentPropertyId) ?? await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync();
        using var generator = new QRCodeGenerator();
        var cards = new List<PrintTentCardViewModel>();

        foreach (var room in roomList)
        {
            var (token, accessUrl, expiresAtUtc) = CreateRoomAccess(room.ID, GuestServiceQrRegistry.Room, mode: GuestPortalQrModes.TentCard, qrKeyVersion: room.QrKeyVersion, propertyId: room.PropertyId);
            using var data = generator.CreateQrCode(accessUrl, QRCodeGenerator.ECCLevel.Q);
            cards.Add(new PrintTentCardViewModel
            {
                HotelName = hotel?.HotelName ?? "Sharann Luxury Palace & Resorts",
                RoomId = room.ID,
                RoomName = room.Name,
                RoomType = room.RoomType ?? string.Empty,
                Floor = room.Floor,
                QrKeyVersion = room.QrKeyVersion,
                ServiceCode = GuestServiceQrRegistry.Room,
                ServiceTitle = $"ROOM {room.Name}",
                ServiceTagline = "Your stay, at your fingertips.",
                ServiceInstruction = "Scan for available hotel services, dining and stay assistance.",
                AccessToken = token,
                AccessUrl = accessUrl,
                QrSvg = CreateQrSvg(data, 10),
                ConciergePhone = hotel?.ContactNo ?? string.Empty,
                ExpiresAtUtc = expiresAtUtc
            });
        }

        return View(cards);
    }

    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "roomId")]
    public async Task<IActionResult> PrintTentCard(int roomId, string service = "Room")
    {
        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1);
        if (room == null || !await CanAccessPropertyAsync(room.PropertyId)) return NotFound("Active room not found.");

        var targetService = string.IsNullOrWhiteSpace(service) ? GuestServiceQrRegistry.Room : service;
        var serviceDef = GuestServiceQrRegistry.GetByCode(GuestServiceQrRegistry.Room) ?? GuestServiceQrRegistry.AllServices[0];
        var settings = await propertyConfiguration.GetSettingsAsync(room.PropertyId);

        var (token, accessUrl, expiresAtUtc) = CreateRoomAccess(room.ID, GuestServiceQrRegistry.Room, mode: GuestPortalQrModes.TentCard, qrKeyVersion: room.QrKeyVersion, propertyId: room.PropertyId);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(accessUrl, QRCodeGenerator.ECCLevel.Q);
        var qrSvg = CreateQrSvg(data, 10);

        var hotel = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == room.PropertyId) ?? await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync();

        var vm = new PrintTentCardViewModel
        {
            HotelName = hotel?.HotelName ?? "Sharann Luxury Palace & Resorts",
            RoomId = room.ID,
            RoomName = room.Name,
            RoomType = room.RoomType ?? string.Empty,
            Floor = room.Floor,
            QrKeyVersion = room.QrKeyVersion,
            QrMode = GuestPortalQrModes.TentCard,
            ServiceCode = GuestServiceQrRegistry.Room,
            ServiceTitle = $"ROOM {room.Name}",
            ServiceTagline = "Your stay, at your fingertips.",
            ServiceInstruction = "Scan for available hotel services, dining and stay assistance.",
            ServiceIcon = serviceDef.Icon,
            AccessToken = token,
            AccessUrl = accessUrl,
            QrSvg = qrSvg,
            ConciergePhone = hotel?.ContactNo ?? string.Empty,
            WifiNetwork = string.Empty,
            WifiPassword = string.Empty,
            ExpiresAtUtc = expiresAtUtc
        };

        return View(vm);
    }

    [NonAction]
    public string CreateToken(GuestAccessTokenPayload payload)
    {
        payload.IssuedAtUtc = payload.IssuedAtUtc == default ? DateTime.UtcNow : payload.IssuedAtUtc;
        payload.TokenVersion = payload.TokenVersion <= 0 ? 2 : payload.TokenVersion;
        if (string.IsNullOrWhiteSpace(payload.Mode))
        {
            payload.Mode = GuestPortalQrModes.TentCard;
        }
        var json = JsonSerializer.Serialize(payload, TokenJsonOptions);
        var protectedBytes = _protector.Protect(System.Text.Encoding.UTF8.GetBytes(json));
        return WebEncoders.Base64UrlEncode(protectedBytes);
    }

    [NonAction]
    public (GuestAccessTokenPayload? Payload, string? Error) UnprotectToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return (null, "Missing guest access token.");
        if (token.StartsWith(DurableRoomTokenPrefix + ".", StringComparison.Ordinal))
        {
            return ResolveDurableRoomTentCardToken(token);
        }

        try
        {
            var protectedBytes = WebEncoders.Base64UrlDecode(token);
            var json = System.Text.Encoding.UTF8.GetString(_protector.Unprotect(protectedBytes));
            var payload = JsonSerializer.Deserialize<GuestAccessTokenPayload>(json, TokenJsonOptions);
            if (payload == null) return (null, "Invalid guest access token.");
            if (payload.ExpiresAtUtc < DateTime.UtcNow) return (null, "This guest access link has expired.");
            return (payload, null);
        }
        catch
        {
            return (null, "This guest access link is invalid or has been tampered with.");
        }
    }

    private (GuestAccessTokenPayload? Payload, string? Error) ResolveDurableRoomTentCardToken(string token)
    {
        if (!GuestPortalLinkOptions.IsSigningKeyValid(linkOptions.DurableQrSigningKey))
            return (null, "Room QR signing is not securely configured. Please contact the hotel.");
        if (!DurableRoomQrToken.TryRead(token, DateTime.UtcNow, out var tokenExpiry, out var signature))
        {
            return (null, "This guest access link is invalid or has been tampered with.");
        }

        var rooms = db.Room.AsNoTracking()
            .Where(r => r.Status == 1)
            .Select(r => new { r.ID, r.PropertyId, r.QrKeyVersion })
            .ToList();

        foreach (var room in rooms)
        {
            var currentVersion = room.QrKeyVersion <= 0 ? 1 : room.QrKeyVersion;
            foreach (var service in GuestServiceQrRegistry.AllServices)
            {
                for (var version = 1; version <= currentVersion; version++)
                {
                    // Old signature-only cards retain their existing same-day compatibility.
                    // They carry no issuance/expiry date and must be reprinted for stable expiry.
                    var expiry = tokenExpiry ?? DateTime.UtcNow.Date.AddDays(linkOptions.TentCardTokenDays > 0 ? linkOptions.TentCardTokenDays : 1825);
                    var payload = CreateDurableRoomPayload(room.ID, service.Code, room.PropertyId, version, expiry);
                    if (DurableRoomQrToken.Matches(payload, signature, linkOptions.DurableQrSigningKey))
                    {
                        if (payload.ExpiresAtUtc <= DateTime.UtcNow)
                        {
                            return (null, "This guest access link has expired.");
                        }

                        return (payload, null);
                    }
                }
            }
        }

        return (null, "This guest access link is invalid or has been tampered with.");
    }

    private GuestAccessTokenPayload CreateDurableRoomPayload(int roomId, string context, int propertyId, int qrKeyVersion, DateTime expiresAtUtc)
    {
        return new GuestAccessTokenPayload
        {
            TokenVersion = 2,
            Context = GuestServiceQrRegistry.NormalizeServiceCode(context),
            PropertyId = propertyId,
            RoomId = roomId,
            QrKeyVersion = qrKeyVersion <= 0 ? 1 : qrKeyVersion,
            Mode = GuestPortalQrModes.TentCard,
            IssuedAtUtc = DateTime.UnixEpoch,
            ExpiresAtUtc = expiresAtUtc
        };
    }

    private string CreateDurableRoomToken(GuestAccessTokenPayload payload)
    {
        return DurableRoomQrToken.Issue(payload, linkOptions.DurableQrSigningKey);
    }

    [NonAction]
    public string CreateCanonicalRoomAccessUrl(int roomId, string context = "Room", int days = 0, string mode = GuestPortalQrModes.TentCard)
    {
        var (_, url, _) = CreateRoomAccess(roomId, context, days, mode);
        return url;
    }

    [NonAction]
    public string CreateCanonicalRoomServiceQrSvg(int roomId, string context = "Room", int days = 0, int pixelsPerModule = 6, string mode = GuestPortalQrModes.TentCard)
    {
        var (_, url, _) = CreateRoomAccess(roomId, context, days, mode);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        return CreateQrSvg(data, pixelsPerModule);
    }

    [NonAction]
    public string ResolveCanonicalPublicBaseUrl() => ResolvePublicBaseUrl();

    private static string CreateQrSvg(QRCodeData data, int pixelsPerModule)
    {
        var svg = new SvgQRCode(data).GetGraphic(pixelsPerModule);
        return NormalizeQrSvg(svg);
    }

    private static string NormalizeQrSvg(string svg)
    {
        if (string.IsNullOrWhiteSpace(svg) || svg.Contains("viewBox=", StringComparison.OrdinalIgnoreCase))
        {
            return svg;
        }

        var widthMatch = Regex.Match(svg, "width=\"(?<value>[0-9]+)\"");
        var heightMatch = Regex.Match(svg, "height=\"(?<value>[0-9]+)\"");
        if (!widthMatch.Success || !heightMatch.Success)
        {
            return svg;
        }

        var width = widthMatch.Groups["value"].Value;
        var height = heightMatch.Groups["value"].Value;
        return svg.Replace("<svg ", $"<svg viewBox=\"0 0 {width} {height}\" preserveAspectRatio=\"xMidYMid meet\" shape-rendering=\"crispEdges\" ", StringComparison.Ordinal);
    }

    [NonAction]
    public (string Token, string Url, DateTime ExpiresAtUtc) CreateRoomAccess(
        int roomId, 
        string context = "Room", 
        int days = 0, 
        string mode = GuestPortalQrModes.TentCard, 
        int? qrKeyVersion = null, 
        int propertyId = 1)
    {
        var normalizedContext = GuestServiceQrRegistry.NormalizeServiceCode(context);
        DateTime expiresAtUtc;
        if (mode == GuestPortalQrModes.TentCard)
        {
            var tentDays = linkOptions.TentCardTokenDays > 0 ? linkOptions.TentCardTokenDays : 1825;
            expiresAtUtc = DateTime.UtcNow.Date.AddDays(tentDays);
        }
        else
        {
            expiresAtUtc = DateTime.UtcNow.AddDays(NormalizeTokenDays(days <= 0 ? linkOptions.DefaultTokenDays : days));
        }

        var version = qrKeyVersion ?? db.Room.AsNoTracking().Where(r => r.ID == roomId).Select(r => r.QrKeyVersion).FirstOrDefault();
        if (version <= 0) version = 1;

        var payload = new GuestAccessTokenPayload
        {
            TokenVersion = 2,
            Context = normalizedContext,
            PropertyId = propertyId,
            RoomId = roomId,
            QrKeyVersion = version,
            Mode = mode,
            ExpiresAtUtc = expiresAtUtc
        };
        var token = mode == GuestPortalQrModes.TentCard
            ? CreateDurableRoomToken(payload)
            : CreateToken(payload);
        return (token, ResolveAccessUrl(token), expiresAtUtc);
    }

    [NonAction]
    public (string Token, string Url, DateTime ExpiresAtUtc) CreateScopedAccess(
        string context,
        int? venueId = null,
        int? tableId = null,
        int qrKeyVersion = 1,
        int propertyId = 1,
        int days = 0)
    {
        var expiresAtUtc = DateTime.UtcNow.AddDays(NormalizeTokenDays(days <= 0 ? linkOptions.DefaultTokenDays : days));
        var token = CreateToken(new GuestAccessTokenPayload
        {
            TokenVersion = 2,
            Context = context,
            PropertyId = propertyId,
            VenueId = venueId,
            TableId = tableId,
            QrKeyVersion = qrKeyVersion <= 0 ? 1 : qrKeyVersion,
            Mode = GuestPortalQrModes.Transient,
            ExpiresAtUtc = expiresAtUtc
        });
        return (token, ResolveAccessUrl(token), expiresAtUtc);
    }

    private int NormalizeTokenDays(int days)
    {
        var maxDays = linkOptions.MaximumTokenDays > 0 ? linkOptions.MaximumTokenDays : 90;
        return Math.Clamp(days <= 0 ? linkOptions.DefaultTokenDays : days, 1, maxDays);
    }

    private string ResolveAccessUrl(string token)
    {
        var baseUrl = ResolvePublicBaseUrl().TrimEnd('/');
        return $"{baseUrl}/GuestPortal/Access/{Uri.EscapeDataString(token)}";
    }

    private string ResolvePublicBaseUrl()
    {
        if (!string.IsNullOrWhiteSpace(linkOptions.PublicBaseUrl))
        {
            return NormalizeBaseUrl(linkOptions.PublicBaseUrl);
        }

        var isLoopback = Request == null ||
            Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            Request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);

        if (isLoopback && linkOptions.AllowDevelopmentLanFallback)
        {
            var port = Request?.Host.Port ?? 5068;
            var lanIp = GetLanIpv4Address();
            if (!string.IsNullOrWhiteSpace(lanIp))
            {
                var scheme = Request?.Scheme ?? "http";
                return $"{scheme}://{lanIp}:{port}";
            }
        }

        if (Request != null)
        {
            return NormalizeBaseUrl($"{Request.Scheme}://{Request.Host}{Request.PathBase}");
        }

        return "http://localhost:5068";
    }

    private static string NormalizeBaseUrl(string value)
    {
        var clean = value.Trim().TrimEnd('/');
        if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new InvalidOperationException("GuestPortal:PublicBaseUrl must be an absolute URL such as https://hotel.example.com.");
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    private static string? GetLanIpv4Address()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                    && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(a.Address)
                    && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString())
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private async Task<GuestPortalPageViewModel> BuildPortalAsync(GuestAccessTokenPayload payload, string token)
    {
        var settings = await propertyConfiguration.GetSettingsAsync(payload.PropertyId);
        var hotel = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync()
            ?? new CompanyProfile { HotelName = settings.PropertyName };
        var room = payload.RoomId.HasValue
            ? await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == payload.RoomId.Value && r.PropertyId == payload.PropertyId && r.Status == 1)
            : null;
        var stay = payload.RoomId.HasValue ? await FindActiveStayAsync(payload.RoomId.Value, payload.PropertyId) : null;

        var venue = payload.VenueId.HasValue
            ? await db.DiningVenues.AsNoTracking().FirstOrDefaultAsync(v => v.Id == payload.VenueId.Value && v.PropertyId == payload.PropertyId && v.IsActive)
            : null;
        var diningTable = payload.TableId.HasValue
            ? await db.DiningTables.AsNoTracking().FirstOrDefaultAsync(t => t.Id == payload.TableId.Value && t.PropertyId == payload.PropertyId && t.IsEnabled)
            : null;

        var serviceDef = GuestServiceQrRegistry.GetByCode(payload.Context) ?? GuestServiceQrRegistry.AllServices[0];

        var model = new GuestPortalPageViewModel
        {
            Token = token,
            Context = IsPublicOrDiningContext(payload.Context) ? payload.Context : serviceDef.Code,
            TargetAnchor = payload.Context switch
            {
                GuestServiceQrRegistry.Venue or GuestServiceQrRegistry.Table => "#menu",
                GuestServiceQrRegistry.HotelInfo => "#hotel-info",
                _ => serviceDef.TargetAnchor
            },
            Hotel = hotel,
            Settings = settings,
            Room = room,
            Venue = venue,
            DiningTable = diningTable,
            Stay = stay,
            IsPublicHotelInfo = payload.Context.Equals(GuestServiceQrRegistry.HotelInfo, StringComparison.OrdinalIgnoreCase),
            AlertSuccess = TempData["GuestSuccess"] as string,
            AlertError = TempData["GuestError"] as string,
            Services = catalogService != null
                ? await BuildDynamicServiceCardsAsync(payload.PropertyId, settings)
                : BuildServiceCards(settings),
            IsGatewayConfigured = cashfreePaymentService?.IsConfigured == true
        };

        if (venue != null ? settings.EnableRestaurantPos : settings.EnableRoomService)
        {
            var menuQuery = db.FoodItems
                .Include(i => i.MenuCategory)
                .Where(i => i.IsAvailable && !i.IsSoldOut && !i.IsArchived &&
                    ((i.VenueId.HasValue && db.DiningVenues.Any(v => v.Id == i.VenueId.Value && v.PropertyId == payload.PropertyId)) ||
                     (i.MenuId.HasValue && db.DiningMenus.Any(m => m.Id == i.MenuId.Value && m.Venue != null && m.Venue.PropertyId == payload.PropertyId)) ||
                     (i.CategoryId.HasValue && db.MenuCategories.Any(c => c.Id == i.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == payload.PropertyId))));
            if (venue != null)
            {
                menuQuery = menuQuery.Where(i => i.VenueId == venue.Id && i.IsDineInEligible);
            }
            else
            {
                menuQuery = menuQuery.Where(i => i.IsRoomServiceEligible);
            }

            var menuItems = await menuQuery
                .OrderBy(i => i.MenuCategory != null ? i.MenuCategory.SortOrder : 999)
                .ThenBy(i => i.Category)
                .ThenBy(i => i.SortOrder)
                .ThenBy(i => i.Name)
                .ToListAsync();

            model.MenuSections = menuItems
                .GroupBy(i => i.MenuCategory?.Name ?? i.Category)
                .Select(g => new GuestMenuSectionViewModel { Name = g.Key, Items = g.ToList() })
                .ToList();
        }

        if (settings.EnableSpaModule)
        {
            model.SpaServices = await db.SpaServiceItems
                .AsNoTracking()
                .Where(s => s.PropertyId == payload.PropertyId && s.IsActive)
                .OrderBy(s => s.Category)
                .ThenBy(s => s.Name)
                .ToListAsync();

            if (model.SpaServices.Count == 0 && spaService != null)
            {
                model.SpaServices = await spaService.GetCatalogServicesAsync(payload.PropertyId);
            }
        }

        if (settings.EnableLaundryService)
        {
            model.LaundryItems = await db.PropertyLaundryItems
                .AsNoTracking()
                .Where(i => i.PropertyId == payload.PropertyId && i.IsActive)
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.DisplayName)
                .ToListAsync();

            if (model.LaundryItems.Count == 0 && laundryService != null)
            {
                model.LaundryItems = await laundryService.GetCatalogItemsAsync(payload.PropertyId);
            }
        }

        if (stay != null)
        {
            model.GuestLaundryOrders = await db.LaundryOrders
                .AsNoTracking()
                .Where(o => o.CheckInId == stay.Id)
                .OrderByDescending(o => o.CreatedAt)
                .ToListAsync();

            if (settings.EnableSpaModule)
            {
                model.GuestSpaAppointments = await db.SpaBookings
                    .AsNoTracking()
                    .Where(b => b.CheckInId == stay.Id && b.PropertyId == payload.PropertyId)
                    .OrderByDescending(b => b.ScheduledStartTime)
                    .ToListAsync();
            }
            model.RecentOrders = await db.FoodOrders
                .Include(o => o.Items)
                .AsNoTracking()
                .Where(o => o.RoomId == stay.RoomId && o.GuestName == stay.GuestName)
                .OrderByDescending(o => o.CreatedAt)
                .Take(5)
                .ToListAsync();

            model.RecentRequests = await db.GuestServiceRequests
                .AsNoTracking()
                .Where(r => r.CheckInId == stay.Id || (r.RoomId == stay.RoomId && r.GuestName == stay.GuestName))
                .OrderByDescending(r => r.CreatedAt)
                .Take(8)
                .ToListAsync();

            if (settings.EnableValetParking)
            {
                model.ActiveValetRecords = await db.ValetParkingRecords
                    .AsNoTracking()
                    .Where(v => v.CheckInId == stay.Id && v.Status != "DeliveredToPorch")
                    .OrderByDescending(v => v.ReceivedTime)
                    .ToListAsync();
            }

            // Check if there is an order awaiting payment
            var pendingOrder = model.RecentOrders.FirstOrDefault(o =>
                o.PaymentStatus == "Awaiting Verification" ||
                o.PaymentStatus == "Awaiting Gateway");

            if (pendingOrder != null)
            {
                model.PendingPaymentOrder = pendingOrder;
                var upiString = $"upi://pay?pa=palace.billing@icici&pn={Uri.EscapeDataString(hotel.HotelName ?? "Sharann Luxury Palace")}&tr=ORD-{pendingOrder.Id}&am={pendingOrder.TotalAmount:0.00}&cu=INR&tn=Dining%20Order%20{pendingOrder.Id}";
                model.UpiPaymentString = upiString;

                using var generator = new QRCodeGenerator();
                using var data = generator.CreateQrCode(upiString, QRCodeGenerator.ECCLevel.M);
                model.UpiQrSvg = CreateQrSvg(data, 6);
            }
        }

        return model;
    }

    private async Task<CheckIn?> FindActiveStayAsync(int roomId, int propertyId = 1)
    {
        var today = await ResolveBusinessDateAsync();
        var departedIds = await db.StayDepartures.Select(d => d.CheckInId).ToListAsync();
        return await db.CheckIns
            .AsNoTracking()
            .Where(c => c.RoomId == roomId
                && c.PropertyId == propertyId
                && c.CheckInDate.Date <= today
                && c.CheckOutDate.Date >= today
                && !departedIds.Contains(c.Id))
            .OrderByDescending(c => c.CheckInDate)
            .FirstOrDefaultAsync();
    }

    private async Task<DateTime> ResolveBusinessDateAsync()
    {
        if (nightAuditService != null)
        {
            var businessDate = await nightAuditService.GetCurrentBusinessDateAsync();
            return businessDate.CurrentBusinessDate.Date;
        }

        return DateTime.Today;
    }

    private async Task<List<GuestServiceCardViewModel>> BuildDynamicServiceCardsAsync(int propertyId, Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings settings)
    {
        if (catalogService == null)
            return BuildServiceCards(settings);

        var catalogItems = await catalogService.GetActiveGuestPortalServicesAsync(propertyId);
        var cards = new List<GuestServiceCardViewModel>();

        foreach (var item in catalogItems)
        {
            var icon = item.Code switch
            {
                "HOUSEKEEPING_TOWELS" => "fa-bath",
                "HOUSEKEEPING_CLEANING" => "fa-check-square-o",
                "HOUSEKEEPING_TOILETRIES" => "fa-leaf",
                "HOUSEKEEPING_LINEN" => "fa-bed",
                "LAUNDRY_SERVICE" => "fa-shopping-bag",
                "CONCIERGE_ASSISTANCE" => "fa-bell-o",
                "TRANSPORT_AIRPORT" => "fa-car",
                "VALET_RETRIEVAL" => "fa-key",
                "BELLDESK_LUGGAGE" => "fa-suitcase",
                "FRONTDESK_WAKEUP" => "fa-clock-o",
                "DINING_ASSISTANCE" => "fa-cutlery",
                "SPA_WELLNESS" => "fa-heartbeat",
                "MAINTENANCE_REPAIR" => "fa-wrench",
                _ => item.ServiceCategory switch
                {
                    GuestRequestCategory.ExtraTowels => "fa-bath",
                    GuestRequestCategory.Toiletries => "fa-leaf",
                    GuestRequestCategory.Housekeeping => "fa-check-square-o",
                    GuestRequestCategory.Laundry => "fa-shopping-bag",
                    GuestRequestCategory.Concierge => "fa-bell-o",
                    GuestRequestCategory.Transport => "fa-car",
                    GuestRequestCategory.Valet => "fa-key",
                    GuestRequestCategory.Luggage => "fa-suitcase",
                    GuestRequestCategory.WakeUpCall => "fa-clock-o",
                    GuestRequestCategory.DiningAssistance => "fa-cutlery",
                    GuestRequestCategory.Maintenance => "fa-wrench",
                    _ => "fa-bell-o"
                }
            };

            var requiresDetails = item.Code switch
            {
                "HOUSEKEEPING_CLEANING" or "LAUNDRY_SERVICE" or "CONCIERGE_ASSISTANCE" or
                "TRANSPORT_AIRPORT" or "VALET_RETRIEVAL" or "FRONTDESK_WAKEUP" or
                "DINING_ASSISTANCE" or "SPA_WELLNESS" or "MAINTENANCE_REPAIR" => true,
                _ => false
            };

            var placeholder = item.Code switch
            {
                "HOUSEKEEPING_CLEANING" => "Preferred timing or instructions",
                "TRANSPORT_AIRPORT" => "Pickup/drop location and time",
                "VALET_RETRIEVAL" => "Token or ticket number / timing",
                "FRONTDESK_WAKEUP" => "Wake-up time",
                "SPA_WELLNESS" => "Preferred therapy or timing",
                "MAINTENANCE_REPAIR" => "Describe the room issue",
                _ => "Anything we should know?"
            };

            cards.Add(new GuestServiceCardViewModel
            {
                Code = item.Code,
                Title = item.DisplayName,
                Description = item.Description,
                Category = item.ServiceCategory,
                Icon = icon,
                RequiresDetails = requiresDetails,
                Placeholder = placeholder
            });
        }

        return cards;
    }

    private static List<GuestServiceCardViewModel> BuildServiceCards(Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings settings)
    {
        var services = new List<GuestServiceCardViewModel>();
        if (!settings.EnableGuestRequests)
            return services;
        if (settings.EnableHousekeeping)
        {
            services.Add(new() { Code = "towels", Title = "Extra Towels", Description = "Fresh towels delivered to your room.", Category = GuestRequestCategory.ExtraTowels, Icon = "fa-bath" });
            services.Add(new() { Code = "toiletries", Title = "Toiletries", Description = "Dental kit, shaving kit or bath amenities.", Category = GuestRequestCategory.Toiletries, Icon = "fa-leaf" });
            services.Add(new() { Code = "cleaning", Title = "Room Cleaning", Description = "Request cleaning or turndown service.", Category = GuestRequestCategory.Housekeeping, Icon = "fa-check-square-o", RequiresDetails = true, Placeholder = "Preferred timing or instructions" });
        }
        if (settings.EnableLaundryService)
            services.Add(new() { Code = "laundry", Title = "Laundry", Description = "Collection, pressing or laundry assistance.", Category = GuestRequestCategory.Laundry, Icon = "fa-shopping-bag", RequiresDetails = true });
        if (settings.EnableConcierge)
            services.Add(new() { Code = "concierge", Title = "Concierge", Description = "Dining, local recommendations or itinerary support.", Category = GuestRequestCategory.Concierge, Icon = "fa-bell-o", RequiresDetails = true });
        if (settings.EnableTransportService)
            services.Add(new() { Code = "transport", Title = "Airport / Local Transfer", Description = "Pickup, drop or chauffeur request.", Category = GuestRequestCategory.Transport, Icon = "fa-car", RequiresDetails = true, Placeholder = "Pickup/drop location and time" });
        if (settings.EnableValetParking)
            services.Add(new() { Code = "valet", Title = "Valet Retrieval", Description = "Request your vehicle brought to the portico.", Category = GuestRequestCategory.Valet, Icon = "fa-key", RequiresDetails = true, Placeholder = "Token or ticket number / timing" });
        if (settings.EnableWakeUpCalls)
            services.Add(new() { Code = "wake", Title = "Wake-Up Call", Description = "Schedule a wake-up call.", Category = GuestRequestCategory.WakeUpCall, Icon = "fa-clock-o", RequiresDetails = true, Placeholder = "Wake-up time" });
        if (settings.EnableBellDesk)
            services.Add(new() { Code = "luggage", Title = "Luggage Assistance", Description = "Bell desk support for luggage.", Category = GuestRequestCategory.Luggage, Icon = "fa-suitcase" });
        if (settings.EnableRoomService)
            services.Add(new() { Code = "dining-help", Title = "Dining Assistance", Description = "Ask IRD for special meal support.", Category = GuestRequestCategory.DiningAssistance, Icon = "fa-cutlery", RequiresDetails = true });
        if (settings.EnableSpaModule)
            services.Add(new() { Code = "spa", Title = "Spa & Wellness", Description = "Inquire or reserve therapeutic treatments.", Category = GuestRequestCategory.Concierge, Icon = "fa-heartbeat", RequiresDetails = true, Placeholder = "Preferred therapy or timing" });

        services.Add(new() { Code = "maintenance", Title = "Maintenance", Description = "Report AC, lights, plumbing or room issues.", Category = GuestRequestCategory.Maintenance, Icon = "fa-wrench", RequiresDetails = true, Placeholder = "Describe the room issue" });
        return services;
    }

    private static string NormalizeCategory(string category)
    {
        return GuestRequestCategory.All.Contains(category) ? category : GuestRequestCategory.Other;
    }

    private static string BuildGuestDescription(string category, string details)
    {
        var cleanDetails = string.IsNullOrWhiteSpace(details) ? string.Empty : details.Trim();
        var title = category switch
        {
            GuestRequestCategory.ExtraTowels => "Guest requested extra towels.",
            GuestRequestCategory.Toiletries => "Guest requested toiletries.",
            GuestRequestCategory.Housekeeping => "Guest requested room cleaning/housekeeping.",
            GuestRequestCategory.Laundry => "Guest requested laundry assistance.",
            GuestRequestCategory.Concierge => "Guest requested concierge assistance.",
            GuestRequestCategory.Transport => "Guest requested transport assistance.",
            GuestRequestCategory.Valet => "Guest requested valet vehicle retrieval.",
            GuestRequestCategory.WakeUpCall => "Guest requested a wake-up call.",
            GuestRequestCategory.Luggage => "Guest requested luggage assistance.",
            GuestRequestCategory.DiningAssistance => "Guest requested dining assistance.",
            GuestRequestCategory.Maintenance => "Guest reported a maintenance issue.",
            _ => "Guest requested hotel assistance."
        };
        return string.IsNullOrWhiteSpace(cleanDetails) ? title : $"{title} Details: {cleanDetails}";
    }

    private static bool IsServiceAllowedForGuest(string category, Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings settings)
    {
        return category switch
        {
            GuestRequestCategory.ExtraTowels or GuestRequestCategory.Toiletries or GuestRequestCategory.Housekeeping => settings.EnableHousekeeping,
            GuestRequestCategory.Laundry => settings.EnableLaundryService,
            GuestRequestCategory.Concierge => settings.EnableConcierge,
            GuestRequestCategory.Transport => settings.EnableTransportService,
            GuestRequestCategory.Valet => settings.EnableValetParking,
            GuestRequestCategory.WakeUpCall => settings.EnableWakeUpCalls,
            GuestRequestCategory.Luggage => settings.EnableBellDesk,
            GuestRequestCategory.DiningAssistance => settings.EnableRoomService,
            GuestRequestCategory.Maintenance => true,
            _ => settings.EnableGuestRequests
        };
    }

    private static bool IsPublicOrDiningContext(string context)
    {
        return context.Equals(GuestServiceQrRegistry.HotelInfo, StringComparison.OrdinalIgnoreCase)
            || context.Equals(GuestServiceQrRegistry.Venue, StringComparison.OrdinalIgnoreCase)
            || context.Equals(GuestServiceQrRegistry.Table, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSafeWebsiteUrl(string? url)
    {
        return PropertyWebsiteUrlValidator.IsSafe(url);
    }

    private sealed class FakeGuestPortalEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SharannOS.Tests";
        public string WebRootPath { get; set; } = Directory.GetCurrentDirectory();
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = default!;
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = default!;
    }
}
