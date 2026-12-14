using Dotnetdashboard.Application.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace Dotnetdashboard.Controllers
{
    public class GuestController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly CashfreePaymentService _cashfreePaymentService;
        private readonly Dotnetdashboard.Application.Availability.RoomAvailabilityService _availability;

        public GuestController(
            ApplicationDbContext context,
            CashfreePaymentService cashfreePaymentService,
            Dotnetdashboard.Application.Availability.RoomAvailabilityService availability)
        {
            _context = context;
            _cashfreePaymentService = cashfreePaymentService;
            _availability = availability;
        }

        [HttpGet]
        public async Task<IActionResult> Room(int id)
        {
            var room = await _context.Room.FirstOrDefaultAsync(item => item.ID == id && item.Status == 1);
            if (room == null)
            {
                return NotFound();
            }

            var propertyActive = await _context.HotelProperties.AnyAsync(p => p.Id == room.PropertyId && p.Status == "Active" && p.Tenant != null && p.Tenant.Status == "Active");
            if (!propertyActive) return NotFound();
            TempData["LegacyGuestBookingSelection"] = HttpContext.RequestServices.GetRequiredService<HotelGuestSelection>().Issue(room.ID, room.PropertyId);

            var model = new GuestPortalViewModel
            {
                Room = room,
                Hotel = await _context.CompanyProfiles.FirstOrDefaultAsync(p => p.PropertyId == room.PropertyId) ?? new CompanyProfile { HotelName = "SharannOS" },
                Booking = new GuestBooking
                {
                    RoomId = room.ID,
                    RoomName = room.Name,
                    CheckInDate = DateTime.Today,
                    CheckOutDate = DateTime.Today.AddDays(1),
                    Adults = 1
                },
                Order = new FoodOrder
                {
                    RoomId = room.ID,
                    RoomName = room.Name
                },
                FoodItems = await _context.FoodItems
                    .Where(item => item.IsAvailable && ((!item.VenueId.HasValue && !item.MenuId.HasValue && !item.CategoryId.HasValue && room.PropertyId == 1) || (item.VenueId.HasValue && _context.DiningVenues.Any(v => v.Id == item.VenueId && v.PropertyId == room.PropertyId))))
                    .OrderByDescending(item => item.IsFeatured)
                    .ThenBy(item => item.Category)
                    .ThenBy(item => item.SortOrder)
                    .ThenBy(item => item.Name)
                    .ToListAsync()
            };

            var property = await _context.HotelProperties.AsNoTracking().FirstAsync(p => p.Id == room.PropertyId);
            var owned = HttpContext.RequestServices.GetRequiredService<HotelOwnedResources>();
            var visibleItems = new List<FoodItem>();
            foreach (var item in model.FoodItems)
                if (await owned.ValidateAsync([new("FoodItem", item.Id)], HotelAuthorizationScope.Property(property.TenantId, property.Id))) visibleItems.Add(item);
            model.FoodItems = visibleItems;
            return View(model);
        }

        [HttpGet]
        public IActionResult Qr(int id)
        {
            var guestUrl = Url.Action(nameof(Room), "Guest", new { id }, Request.Scheme) ?? $"/Guest/Room/{id}";
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(guestUrl, QRCodeGenerator.ECCLevel.Q);
            var qrCode = new SvgQRCode(data);
            var svg = qrCode.GetGraphic(8);

            return Content(svg, "image/svg+xml");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BookRoom(GuestBooking booking)
        {
            var selectedRoom = booking.RoomId.HasValue ? await _context.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == booking.RoomId && r.Status == 1) : null;
            if (selectedRoom == null || !await _context.HotelProperties.AnyAsync(p => p.Id == selectedRoom.PropertyId && p.Status == "Active" && p.Tenant != null && p.Tenant.Status == "Active") ||
                !HttpContext.RequestServices.GetRequiredService<HotelGuestSelection>().Allows(TempData.Peek("LegacyGuestBookingSelection") as string, selectedRoom.ID, selectedRoom.PropertyId))
                return NotFound("Please open the room booking page again.");
            booking = HotelGuestSelection.Booking(booking, selectedRoom.ID, selectedRoom.PropertyId, selectedRoom.Name);
            if (!booking.RoomId.HasValue)
            {
                ModelState.AddModelError(string.Empty, "Room selection is required.");
            }
            else
            {
                var availResult = await _availability.CheckAsync(
                    booking.RoomId.Value,
                    booking.CheckInDate,
                    booking.CheckOutDate);

                if (!availResult.IsAvailable)
                {
                    ModelState.AddModelError(string.Empty, availResult.Reason ?? "Room is not available.");
                }
            }

            if (!ModelState.IsValid)
            {
                var error = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage;
                TempData["GuestError"] = error ?? "Please check booking details and try again.";
                return RedirectToAction(nameof(Room), new { id = booking.RoomId });
            }

            var room = await _context.Room.FindAsync(booking.RoomId!.Value);
            booking.RoomName = room?.Name ?? booking.RoomName;
            booking.PropertyId = room?.PropertyId ?? booking.PropertyId;
            booking.Source = ReservationSource.GuestRoomRequest;
            booking.Status = "Pending";
            booking.CreatedAt = DateTime.Now;
            _context.GuestBookings.Add(booking);
            await _context.SaveChangesAsync();

            TempData["GuestSuccess"] = "Booking request sent. Our team will confirm it shortly.";
            return RedirectToAction(nameof(Room), new { id = booking.RoomId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> OrderFood(FoodOrder order, List<FoodItemQuantityInput> quantities)
        {
            var guestPortal = ActivatorUtilities.CreateInstance<GuestPortalController>(HttpContext.RequestServices);
            var (room, stay) = await guestPortal.ValidateResidentCapabilityAsync(Request.Cookies["SharannOS.ResidentCapability"], order.RoomId ?? 0);
            if (room == null || stay == null) return NotFound("Scan the current room QR code before placing an order.");
            if (order.PaymentMethod is not ("Pay At Hotel" or "Online Gateway") && !string.IsNullOrWhiteSpace(order.PaymentMethod))
                return BadRequest("Choose a supported payment method.");
            order = HotelGuestSelection.Order(order, room.ID, room.PropertyId, room.Name, stay.GuestName, stay.MobileNo);
            var selected = quantities
                .Where(item => item.Quantity > 0)
                .GroupBy(item => item.FoodItemId).ToDictionary(g => g.Key, g => g.Sum(item => item.Quantity));

            var menuItems = await _context.FoodItems
                .Where(item => item.IsAvailable && item.IsRoomServiceEligible && !item.IsArchived && !item.IsSoldOut && selected.Keys.Contains(item.Id) &&
                    ((!item.VenueId.HasValue && !item.MenuId.HasValue && !item.CategoryId.HasValue && room.PropertyId == 1) ||
                     (item.VenueId.HasValue && _context.DiningVenues.Any(v => v.Id == item.VenueId && v.PropertyId == room.PropertyId))))
                .ToListAsync();

            var owned = HttpContext.RequestServices.GetRequiredService<HotelOwnedResources>();
            var actualProperty = await _context.HotelProperties.AsNoTracking().FirstAsync(p => p.Id == room.PropertyId);
            foreach (var item in menuItems)
                if (!await owned.ValidateAsync([new("FoodItem", item.Id)], HotelAuthorizationScope.Property(actualProperty.TenantId, actualProperty.Id))) return NotFound();
            if (menuItems.Count != selected.Count) return BadRequest("One or more dishes are unavailable.");

            if (!menuItems.Any())
            {
                TempData["GuestError"] = "Please select at least one food item.";
                return RedirectToAction(nameof(Room), new { id = order.RoomId });
            }

            order.RoomName = room.Name;
            order.Status = "New";
            order.PaymentMethod = string.IsNullOrWhiteSpace(order.PaymentMethod) ? "Pay At Hotel" : order.PaymentMethod.Trim();
            order.PaymentStatus = order.PaymentMethod == "Pay At Hotel" ? "Pending" : "Awaiting Verification";

            order.CashfreeOrderId = $"FOOD-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..31];
            order.CreatedAt = DateTime.Now;

            foreach (var item in menuItems)
            {
                var quantity = selected[item.Id];
                order.Items.Add(new FoodOrderItem
                {
                    FoodItemId = item.Id,
                    ItemName = item.Name,
                    Price = item.Price,
                    Quantity = quantity,
                    Amount = item.Price * quantity
                });
            }

            order.SubTotal = order.Items.Sum(item => item.Amount);
            order.ServiceCharge = Math.Round(order.SubTotal * 0.05m, 2);
            order.TotalAmount = order.SubTotal + order.ServiceCharge;
            _context.FoodOrders.Add(order);
            await _context.SaveChangesAsync();

            if (order.PaymentMethod == "Online Gateway")
            {
                var returnUrl = Url.Action(nameof(VerifyPayment), "Guest", new { id = order.Id, token = order.PublicToken }, Request.Scheme)
                    ?? Url.Action(nameof(Room), "Guest", new { id = order.RoomId }, Request.Scheme)
                    ?? "/";

                var cashfreeOrder = await _cashfreePaymentService.CreateOrderAsync(order, returnUrl);
                if (cashfreeOrder == null || string.IsNullOrWhiteSpace(cashfreeOrder.PaymentSessionId))
                {
                    order.PaymentStatus = _cashfreePaymentService.IsConfigured ? "Gateway Error" : "Gateway Not Configured";
                    await _context.SaveChangesAsync();
                    TempData["GuestError"] = "Online payment is not available right now. Your order was saved for staff follow-up.";
                    return RedirectToAction(nameof(Room), new { id = order.RoomId });
                }

                order.CashfreePaymentSessionId = cashfreeOrder.PaymentSessionId;
                order.CashfreeOrderStatus = cashfreeOrder.OrderStatus;
                await _context.SaveChangesAsync();

                return RedirectToAction(nameof(Pay), new { id = order.Id, token = order.PublicToken });
            }

            TempData["GuestSuccess"] = "Food order placed. Room service will contact you shortly.";
            return RedirectToAction(nameof(Room), new { id = order.RoomId });
        }

        [HttpGet]
        public async Task<IActionResult> Pay(int id, string token)
        {
            var order = await _context.FoodOrders
                .Include(item => item.Items)
                .FirstOrDefaultAsync(item => item.Id == id && item.PublicToken == token);

            if (order == null)
            {
                return NotFound();
            }

            ViewBag.CashfreeMode = _cashfreePaymentService.CheckoutMode;
            return View(order);
        }

        [HttpGet]
        public async Task<IActionResult> VerifyPayment(int id, string token)
        {
            var order = await _context.FoodOrders
                .FirstOrDefaultAsync(item => item.Id == id && item.PublicToken == token);

            if (order == null)
            {
                return NotFound();
            }

            if (order.PaymentStatus == "Paid")
            {
                TempData["GuestSuccess"] = "Payment received and food order placed.";
            }
            else
            {
                TempData["GuestError"] = "Payment confirmation is pending. The order will update after the gateway verifies it.";
            }

            return RedirectToAction(nameof(Room), new { id = order.RoomId });
        }
    }
}
