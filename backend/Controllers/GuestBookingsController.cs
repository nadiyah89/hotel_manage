using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Booking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.ReservationsRead, HotelEndpointTarget.CurrentProperty)]
    public class GuestBookingsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly RoomAvailabilityService? _availability;
        private readonly Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? _automationEngine;
        private readonly ITenantContext? _tenantContext;
        private readonly ReservationService _reservations;
        private readonly ReservationAmendmentQuoteService _amendmentQuotes;
        private readonly ReservationAmendmentRequestService? _amendmentRequests;
        private readonly IDemoBookingLifecycle? _demo;

        public GuestBookingsController(
            ApplicationDbContext? context = null,
            RoomAvailabilityService? availability = null,
            Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null,
            ITenantContext? tenantContext = null,
            ReservationService? reservations = null,
            ReservationAmendmentQuoteService? amendmentQuotes = null,
            ReservationAmendmentRequestService? amendmentRequests = null,
            IDemoBookingLifecycle? demo = null)
        {
            _context = context;
            _availability = availability;
            _automationEngine = automationEngine;
            _tenantContext = tenantContext;
            _demo = demo;
            _reservations = demo != null ? null! : (reservations ?? new ReservationService(context!, availability));
            _amendmentQuotes = demo != null ? null! : (amendmentQuotes ?? new ReservationAmendmentQuoteService(
                context!, availability ?? new RoomAvailabilityService(context!), new TaxService()));
            _amendmentRequests = amendmentRequests;
        }

        [HttpGet]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> AmendmentQuote(int id)
        {
            if (_demo != null) return await UnsupportedDemoAmendmentAsync(id);
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null) return NotFound();
            return View(await BuildAmendmentQuotePageAsync(booking));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "input.BookingId", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.RoomCategory, "input.RoomCategoryId", RequireCurrentProperty = true)]
        public async Task<IActionResult> PreviewAmendmentQuote(ReservationAmendmentQuotePage input)
        {
            if (_demo != null) return await UnsupportedDemoAmendmentAsync(input.BookingId);
            var booking = await FindCurrentPropertyBookingAsync(input.BookingId);
            if (booking == null) return NotFound();
            var page = await BuildAmendmentQuotePageAsync(booking);
            page.CheckInDate = input.CheckInDate;
            page.CheckOutDate = input.CheckOutDate;
            page.RoomCategoryId = input.RoomCategoryId;
            page.Adults = input.Adults;
            page.Children = input.Children;
            (page.Quote, page.Error) = await _amendmentQuotes.PreviewAsync(
                booking.PropertyId, booking.Id, input.CheckInDate, input.CheckOutDate,
                input.RoomCategoryId, input.Adults, input.Children);
            return View("AmendmentQuote", page);
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "bookingId", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.RoomCategory, "roomCategoryId", RequireCurrentProperty = true)]
        public async Task<IActionResult> RequestAmendmentReview(
            int bookingId, DateTime checkInDate, DateTime checkOutDate,
            int roomCategoryId, int adults, int children, decimal expectedTotal)
        {
            if (_demo != null) return await UnsupportedDemoAmendmentAsync(bookingId);
            var booking = await FindCurrentPropertyBookingAsync(bookingId);
            if (booking == null) return NotFound();
            if (_amendmentRequests == null) return StatusCode(503);
            var (request, error) = await _amendmentRequests.CreateAsync(
                booking.PropertyId, booking.Id, checkInDate, checkOutDate,
                roomCategoryId, adults, children, expectedTotal, User.Identity?.Name ?? string.Empty);
            if (request != null)
            {
                TempData["AmendmentMessage"] = "Price change sent to Finance for review. The reservation is unchanged.";
                return RedirectToAction(nameof(AmendmentQuote), new { id = booking.Id });
            }
            var page = await BuildAmendmentQuotePageAsync(booking);
            page.CheckInDate = checkInDate;
            page.CheckOutDate = checkOutDate;
            page.RoomCategoryId = roomCategoryId;
            page.Adults = adults;
            page.Children = children;
            page.Error = error;
            return View("AmendmentQuote", page);
        }

        private async Task<ReservationAmendmentQuotePage> BuildAmendmentQuotePageAsync(GuestBooking booking)
        {
            return new ReservationAmendmentQuotePage
            {
                BookingId = booking.Id,
                GuestName = booking.GuestName,
                CheckInDate = booking.CheckInDate,
                CheckOutDate = booking.CheckOutDate,
                RoomCategoryId = booking.RoomCategoryId ?? 0,
                Adults = booking.Adults,
                Children = booking.Children,
                Categories = await _context.RoomCategories.AsNoTracking()
                    .Where(c => c.PropertyId == booking.PropertyId && c.IsActive)
                    .OrderBy(c => c.CategoryName).ToListAsync(),
                PendingRequest = await _context.ReservationAmendmentRequests.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.PropertyId == booking.PropertyId &&
                        r.BookingId == booking.Id &&
                        r.Status == Dotnetdashboard.Domain.Reservations.ReservationAmendmentRequest.PendingFinance)
            };
        }

        public async Task<IActionResult> Index(
            string? search,
            string? status,
            DateTime? arrivalDate,
            DateTime? departureDate,
            int? categoryId,
            string? assignment,
            string? source = null)
        {
            var propertyId = _demo != null ? 1 : await GetCurrentPropertyIdAsync();
            if (_demo != null)
            {
                var demoRows = _demo.Reservations(DemoSessions.StaffProperty)
                    .Where(b => string.IsNullOrWhiteSpace(search) ||
                        b.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                        b.Stay.GuestName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                        b.Stay.Phone.Contains(search, StringComparison.OrdinalIgnoreCase))
                    .Where(b => string.IsNullOrWhiteSpace(status) || status.Equals("all", StringComparison.OrdinalIgnoreCase) || b.Status == status)
                    .Where(b => !arrivalDate.HasValue || b.Stay.CheckIn == DateOnly.FromDateTime(arrivalDate.Value.Date))
                    .Where(b => !departureDate.HasValue || b.Stay.CheckOut == DateOnly.FromDateTime(departureDate.Value.Date))
                    .Select(b => DemoMvcMapper.ToGuestBooking(_demo, b))
                    .ToList();
                ViewBag.ActiveRooms = DemoMvcMapper.Rooms(_demo);
                ViewBag.RoomOps = new Dictionary<int, RoomOperation>();
                ViewBag.Categories = DemoMvcMapper.Categories(_demo);
                ViewBag.CurrentSearch = search;
                ViewBag.CurrentStatus = status ?? "all";
                ViewBag.CurrentArrival = arrivalDate?.ToString("yyyy-MM-dd");
                ViewBag.CurrentDeparture = departureDate?.ToString("yyyy-MM-dd");
                ViewBag.CurrentCategory = categoryId;
                ViewBag.CurrentAssignment = assignment ?? "all";
                ViewBag.CurrentSource = source ?? "all";
                return View(demoRows);
            }
            var query = _context.GuestBookings.AsNoTracking().Where(b => b.PropertyId == propertyId).AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim().ToLower();
                query = query.Where(b =>
                    b.GuestName.ToLower().Contains(q) ||
                    b.MobileNo.Contains(q) ||
                    b.Email.ToLower().Contains(q) ||
                    b.RoomName.ToLower().Contains(q) ||
                    b.Id.ToString().Contains(q));
            }

            if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(b => b.Status == status);
            }

            if (arrivalDate.HasValue)
            {
                var arr = arrivalDate.Value.Date;
                query = query.Where(b => b.CheckInDate.Date == arr);
            }

            if (departureDate.HasValue)
            {
                var dep = departureDate.Value.Date;
                query = query.Where(b => b.CheckOutDate.Date == dep);
            }

            if (categoryId.HasValue && categoryId.Value > 0)
            {
                var catRooms = await _context.Room
                    .Where(r => r.PropertyId == propertyId && r.RoomCategoryId == categoryId.Value)
                    .Select(r => r.ID)
                    .ToListAsync();
                query = query.Where(b => (b.AssignedRoomId.HasValue && catRooms.Contains(b.AssignedRoomId.Value)) ||
                                         (b.RoomId.HasValue && catRooms.Contains(b.RoomId.Value)));
            }

            if (!string.IsNullOrWhiteSpace(assignment))
            {
                if (assignment.Equals("assigned", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(b => b.AssignedRoomId.HasValue || b.RoomId.HasValue);
                }
                else if (assignment.Equals("unassigned", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(b => !b.AssignedRoomId.HasValue && !b.RoomId.HasValue);
                }
            }

            if (!string.IsNullOrWhiteSpace(source) &&
                !source.Equals("all", StringComparison.OrdinalIgnoreCase))
                query = query.Where(b => b.Source == source);

            var bookings = await query
                .OrderByDescending(b => b.CheckInDate)
                .ThenByDescending(b => b.CreatedAt)
                .ToListAsync();

            // Load candidate active rooms and room categories for filters & assignment
            var activeRooms = await _context.Room
                .AsNoTracking()
                .Include(r => r.RoomCategory)
                .Where(r => r.PropertyId == propertyId && r.Status == 1)
                .OrderBy(r => r.Floor)
                .ThenBy(r => r.Name)
                .ToListAsync();

            var roomOps = await _context.RoomOperations
                .AsNoTracking()
                .ToDictionaryAsync(o => o.RoomId);

            var categories = await _context.RoomCategories
                .AsNoTracking()
                .Where(c => c.PropertyId == propertyId && c.IsActive)
                .OrderBy(c => c.SortOrder)
                .ToListAsync();

            ViewBag.ActiveRooms = activeRooms;
            ViewBag.RoomOps = roomOps;
            ViewBag.Categories = categories;
            ViewBag.CurrentSearch = search;
            ViewBag.CurrentStatus = status ?? "all";
            ViewBag.CurrentArrival = arrivalDate?.ToString("yyyy-MM-dd");
            ViewBag.CurrentDeparture = departureDate?.ToString("yyyy-MM-dd");
            ViewBag.CurrentCategory = categoryId;
            ViewBag.CurrentAssignment = assignment ?? "all";
            ViewBag.CurrentSource = source ?? "all";

            return View(bookings);
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.CurrentProperty)]
        public async Task<IActionResult> CreateBooking(GuestBooking model)
        {
            NormalizeBooking(model);
            model.PropertyId = await GetCurrentPropertyIdAsync();
            model.Source = string.IsNullOrWhiteSpace(model.Source) || model.Source == ReservationSource.Unknown
                ? ReservationSource.FrontDesk
                : model.Source.Trim();
            if (!ReservationSource.StaffSelectable.Contains(model.Source, StringComparer.Ordinal))
            {
                TempData["ErrorMessage"] = "Choose a valid reservation source.";
                return RedirectToAction(nameof(Index));
            }

            if (!ValidateReservationDates(model))
            {
                return RedirectToAction(nameof(Index));
            }

            if (_demo != null)
            {
                try
                {
                    if (model.PropertyId != 1) throw new DemoFault(404, "property", "Reservation is outside the demo staff property.");
                    var property = _demo.Properties().Single(p => p.Id == DemoSessions.StaffProperty);
                    var roomId = model.AssignedRoomId.HasValue && model.AssignedRoomId > 0
                        ? _demo.ResolveRoomId(model.AssignedRoomId.Value) ?? throw new DemoFault(404, "room", "Selected demo room was not found.") : null;
                    var category = roomId != null ? property.Rooms.SingleOrDefault(c => c.RoomIds.Contains(roomId)) :
                        property.Rooms.Length == 1 ? property.Rooms[0] : null;
                    if (category == null) throw new DemoFault(400, "category", "Select a room in the staff property to identify the reservation category.");
                    if (model.Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
                        throw new DemoFault(400, "status", "Choose Pending or Confirmed.");
                    var stay = new DemoStayInput(property.Id, category.Id, DateOnly.FromDateTime(model.CheckInDate), DateOnly.FromDateTime(model.CheckOutDate),
                        1, model.Adults, model.Children, model.GuestName, model.MobileNo, model.Email ?? "", model.SpecialRequest ?? "");
                    var created = _demo.StaffCreate(property.Id, stay, roomId, model.Status == BookingStatus.Confirmed);
                    TempData["SuccessMessage"] = $"DEMO reservation {created.Id} created for {created.Stay.GuestName}.";
                }
                catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
                return RedirectToAction(nameof(Index));
            }

            model.RoomId = null;
            model.RoomName = string.Empty;
            model.AssignedRoomName = string.Empty;
            model.RoomCategoryId = null;
            model.EnhancementSnapshots = [];
            if (model.AssignedRoomId.HasValue && model.AssignedRoomId.Value > 0)
            {
                var roomOk = await ApplyRoomAssignmentAsync(model, model.AssignedRoomId.Value, excludeBookingId: null);
                if (!roomOk) return RedirectToAction(nameof(Index));
            }

            var confirmOnCreate = model.Status == BookingStatus.Confirmed;
            model.Id = 0;
            model.Status = BookingStatus.Pending;
            model.PaymentGuaranteeType = "PayAtHotel";
            model.PaymentStatus = "Pending";
            model.SubTotal = 0;
            model.TaxAmount = 0;
            model.EnhancementsTotal = 0;
            model.GrandTotal = 0;
            model.CancellationReason = null;
            model.CancelledAt = null;
            model.CancelledBy = null;
            model.GuestProfileId = null;
            model.CreatedAt = DateTime.UtcNow;
            _context.GuestBookings.Add(model);
            await _context.SaveChangesAsync();
            if (confirmOnCreate)
                await _reservations.ConfirmAsync(model.Id, User.Identity?.Name ?? "Staff");

            TempData["SuccessMessage"] = $"Reservation #{model.Id} created for {model.GuestName}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "model.Id", RequireCurrentProperty = true)]
        public async Task<IActionResult> EditBooking(GuestBooking model)
        {
            if (_demo != null)
            {
                var record = await FindDemoReservationAsync(model.Id);
                if (record == null) return NotFound();
                try
                {
                    if (!string.IsNullOrWhiteSpace(model.Status) && model.Status != record.Status)
                        throw new DemoFault(409, "status", "Use reservation actions to change status.");
                    var room = model.AssignedRoomId.HasValue && model.AssignedRoomId > 0
                        ? _demo.ResolveRoomId(model.AssignedRoomId.Value) ?? throw new DemoFault(404, "room", "Selected demo room not found.") : null;
                    var stay = record.Stay with { GuestName = model.GuestName?.Trim() ?? "", Phone = model.MobileNo?.Trim() ?? "",
                        Email = model.Email?.Trim() ?? "", CheckIn = DateOnly.FromDateTime(model.CheckInDate), CheckOut = DateOnly.FromDateTime(model.CheckOutDate),
                        Adults = model.Adults, Children = model.Children, Requests = model.SpecialRequest?.Trim() ?? "" };
                    var updated = _demo.StaffEdit(record.Stay.PropertyId, record.Id, stay, room, model.BoardPlan ?? "EP");
                    TempData["SuccessMessage"] = $"DEMO reservation {updated.Id} updated.";
                }
                catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
                return RedirectToAction(nameof(Index));
            }
            var booking = await FindCurrentPropertyBookingAsync(model.Id);
            if (booking == null) return NotFound();

            if (!string.IsNullOrWhiteSpace(model.Status) && model.Status != booking.Status)
            {
                TempData["ErrorMessage"] = "Use the reservation actions to change status.";
                return RedirectToAction(nameof(Index));
            }

            if (booking.Status != BookingStatus.Pending && booking.Status != BookingStatus.Confirmed)
            {
                TempData["ErrorMessage"] = "This reservation can no longer be edited.";
                return RedirectToAction(nameof(Index));
            }

            var error = await _reservations.AmendAsync(new ReservationAmendment(
                booking.Id, booking.PropertyId, model.GuestName, model.MobileNo,
                model.Email, model.CheckInDate, model.CheckOutDate,
                model.AssignedRoomId, model.Adults, model.Children,
                model.BoardPlan ?? "EP", model.SpecialRequest),
                User.Identity?.Name ?? "Staff");
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Index));
            }

            TempData["SuccessMessage"] = $"Reservation #{booking.Id} updated for {booking.GuestName}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Room, "roomId", RequireCurrentProperty = true)]
        public async Task<IActionResult> AssignRoom(int id, int roomId)
        {
            if (_demo != null)
            {
                var bid = _demo.ResolveBookingId(id);
                var rid = _demo.ResolveRoomId(roomId);
                if (bid == null || rid == null) return NotFound();
                try
                {
                    var updated = _demo.StaffOperation(DemoSessions.StaffProperty, bid, "assign", [rid], "", 0, "");
                    TempData["SuccessMessage"] = $"DEMO Room {rid} assigned to {updated.Id} ({updated.Stay.GuestName}).";
                }
                catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
                return RedirectToAction(nameof(Index));
            }
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null) return NotFound();

            var error = await _reservations.AssignRoomAsync(
                booking.Id, roomId, User.Identity?.Name ?? "Staff");
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Index));
            }

            TempData["SuccessMessage"] = $"Room #{booking.AssignedRoomName} successfully assigned to booking #{booking.Id} ({booking.GuestName}).";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> ConfirmBooking(int id)
        {
            if (_demo != null) return await DemoReservationActionAsync(id, "confirm");
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null) return NotFound();
            if (booking.Status == BookingStatus.Confirmed)
                return RedirectToAction(nameof(Index));

            var error = await _reservations.ConfirmAsync(booking.Id, User.Identity?.Name ?? "Staff");
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Index));
            }

            if (_automationEngine != null)
            {
                try
                {
                    await _automationEngine.PublishAsync(
                        Dotnetdashboard.Domain.Automation.AutomationEventTypes.ReservationConfirmed,
                        nameof(GuestBooking),
                        booking.Id.ToString(),
                        new
                        {
                            GuestName = booking.GuestName,
                            Email = booking.Email,
                            MobileNo = booking.MobileNo,
                            BookingNumber = $"SH-BK-{booking.Id:D5}",
                            RoomCategory = string.IsNullOrWhiteSpace(booking.AssignedRoomName) ? booking.RoomName : booking.AssignedRoomName,
                            CheckInDate = booking.CheckInDate.ToString("dd MMM yyyy"),
                            CheckOutDate = booking.CheckOutDate.ToString("dd MMM yyyy"),
                            Adults = booking.Adults.ToString(),
                            Children = booking.Children.ToString()
                        },
                        booking.PropertyId,
                        User.Identity?.Name ?? "Staff");
                }
                catch
                {
                    // Isolate from controller
                }
            }

            TempData["SuccessMessage"] = $"Booking #{booking.Id} for {booking.GuestName} is now Confirmed.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> CancelBooking(int id, string? reason)
        {
            if (_demo != null)
            {
                var bid = _demo.ResolveBookingId(id);
                if (bid == null) return NotFound();
                try
                {
                    var updated = _demo.StaffOperation(DemoSessions.StaffProperty, bid, "cancel", [], "", 0, reason ?? "");
                    TempData["SuccessMessage"] = $"DEMO Booking {updated.Id} cancelled.";
                }
                catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
                return RedirectToAction(nameof(Index));
            }
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null) return NotFound();

            var error = await _reservations.CancelAsync(
                booking.Id, reason ?? string.Empty, User.Identity?.Name ?? "Staff");
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Index));
            }

            if (_automationEngine != null)
            {
                try
                {
                    await _automationEngine.PublishAsync(
                        Dotnetdashboard.Domain.Automation.AutomationEventTypes.ReservationCancelled,
                        nameof(GuestBooking),
                        booking.Id.ToString(),
                        new
                        {
                            GuestName = booking.GuestName,
                            Email = booking.Email,
                            MobileNo = booking.MobileNo,
                            BookingNumber = $"SH-BK-{booking.Id:D5}",
                            Reason = booking.CancellationReason
                        },
                        booking.PropertyId,
                        User.Identity?.Name ?? "Staff");
                }
                catch
                {
                    // Isolate from controller
                }
            }

            TempData["SuccessMessage"] = $"Booking #{booking.Id} has been cancelled.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> NoShowBooking(int id)
        {
            if (_demo != null) return await DemoReservationActionAsync(id, "noshow");
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null) return NotFound();

            var error = await _reservations.NoShowAsync(booking.Id, User.Identity?.Name ?? "Staff");
            TempData[error == null ? "SuccessMessage" : "ErrorMessage"] = error ??
                $"Booking #{booking.Id} marked as No-Show. Inventory is available for resale.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        [HotelScopedEndpoint(HotelPermissions.ReservationsRead, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> QuickView(int id)
        {
            if (_demo != null)
            {
                var bid = _demo.ResolveBookingId(id);
                var rec = bid == null ? null : _demo.Reservations(DemoSessions.StaffProperty).SingleOrDefault(x => x.Id == bid);
                if (rec == null) return NotFound();
                if (await GetCurrentPropertyIdAsync() != 1) return NotFound();
                return Json(DemoMvcMapper.ToReservationQuickView(_demo, rec));
            }
            var propertyId = await GetCurrentPropertyIdAsync();
            var booking = await _context.GuestBookings
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);

            if (booking == null) return NotFound();

            var assignedId = booking.AssignedRoomId ?? booking.RoomId;
            Dotnetdashboard.Models.Room.Room? room = null;
            RoomOperation? roomOp = null;

            if (assignedId.HasValue)
            {
                room = await _context.Room
                    .AsNoTracking()
                    .Include(r => r.RoomCategory)
                    .FirstOrDefaultAsync(r => r.ID == assignedId.Value && r.PropertyId == booking.PropertyId);

                roomOp = await _context.RoomOperations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(o => o.RoomId == assignedId.Value);
            }

            var bookingTenantId = await _context.HotelProperties
                .AsNoTracking()
                .Where(p => p.Id == booking.PropertyId)
                .Select(p => p.TenantId)
                .FirstOrDefaultAsync();
            if (bookingTenantId <= 0)
            {
                throw new HotelScopeUnavailableException();
            }

            var guestProfile = await _context.GuestProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == bookingTenantId && p.MobileNo == booking.MobileNo);

            var linkedTransport = await _context.TransportBookings
                .AsNoTracking()
                .FirstOrDefaultAsync(t =>
                    t.GuestName == booking.GuestName &&
                    t.ScheduledDateTime.Date == booking.CheckInDate.Date &&
                    (!t.RoomId.HasValue || t.RoomId == assignedId));

            var nights = Math.Max(1, (booking.CheckOutDate.Date - booking.CheckInDate.Date).Days);
            var isRoomReady = CleaningStatus.IsReadyForGuest(roomOp?.CleaningStatus);

            var enhancements = await _context.BookingEnhancementSnapshots
                .AsNoTracking()
                .Where(s => s.GuestBookingId == booking.Id)
                .Select(s => new
                {
                    id = s.Id,
                    displayName = s.DisplayName,
                    category = s.Category,
                    quantity = s.Quantity,
                    grandTotal = s.GrandTotal,
                    isGuaranteed = s.IsGuaranteed,
                    handoffType = s.OperationalHandoffType,
                    handoffStatus = s.HandoffStatus
                })
                .ToListAsync();

            return Json(new
            {
                id = booking.Id,
                guestName = booking.GuestName,
                mobileNo = booking.MobileNo,
                email = booking.Email,
                status = booking.Status,
                source = booking.Source,
                sourceLabel = ReservationSource.Label(booking.Source),
                checkInDate = booking.CheckInDate.ToString("yyyy-MM-dd"),
                checkOutDate = booking.CheckOutDate.ToString("yyyy-MM-dd"),
                nights,
                adults = booking.Adults,
                children = booking.Children,
                boardPlan = booking.BoardPlan ?? "EP",
                specialRequest = booking.SpecialRequest,
                guestPreferences = booking.GuestPreferences,
                arrivalEstimatedTime = booking.ArrivalEstimatedTime,
                subTotal = booking.SubTotal,
                taxAmount = booking.TaxAmount,
                grandTotal = booking.GrandTotal,
                paymentGuaranteeType = booking.PaymentGuaranteeType,
                paymentStatus = booking.PaymentStatus,
                roomCategoryId = booking.RoomCategoryId,
                enhancements = enhancements,
                assignedRoomId = assignedId,
                assignedRoomName = room?.Name ?? booking.RoomName,
                roomCategory = room?.RoomCategory?.CategoryName ?? booking.RoomName,
                roomCleanliness = roomOp?.CleaningStatus ?? "Unassigned",
                isRoomReady,
                vipTier = guestProfile?.VipTier.ToString() ?? "Standard",
                hasTransport = linkedTransport != null,
                transportStatus = linkedTransport?.Status,
                canCheckIn = booking.Status == BookingStatus.Confirmed && assignedId.HasValue && isRoomReady
            });
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id", RequireCurrentProperty = true)]
        public async Task<IActionResult> UpdateStatus(int id, string status)
        {
            if (_demo != null)
            {
                if (status == BookingStatus.Confirmed) return await DemoReservationActionAsync(id, "confirm");
                TempData["ErrorMessage"] = "Use reservation actions to cancel or mark No-Show.";
                return RedirectToAction(nameof(Index));
            }
            var booking = await FindCurrentPropertyBookingAsync(id);
            if (booking == null)
            {
                return NotFound();
            }

            if (status != BookingStatus.Confirmed)
            {
                TempData["ErrorMessage"] = "Use the reservation actions to cancel or mark No-Show.";
                return RedirectToAction(nameof(Index));
            }
            var error = await _reservations.ConfirmAsync(booking.Id, User.Identity?.Name ?? "Staff");
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Index));
            }

            TempData["SuccessMessage"] = "Booking status updated.";
            return RedirectToAction(nameof(Index));
        }

        private async Task<DemoBookingRecord?> FindDemoReservationAsync(int id)
        {
            if (_demo == null || await GetCurrentPropertyIdAsync() != 1) return null;
            var bid = _demo.ResolveBookingId(id);
            return bid == null ? null : _demo.Reservations(DemoSessions.StaffProperty).SingleOrDefault(b => b.Id == bid);
        }
        private async Task<IActionResult> UnsupportedDemoAmendmentAsync(int id)
        {
            if (await FindDemoReservationAsync(id) == null) return NotFound();
            return Problem(statusCode: 409, title: "Demo financial amendment unavailable",
                detail: "Financial amendment quotes and Finance review are unsupported in this demo workspace. The reservation is unchanged.");
        }
        private async Task<IActionResult> DemoReservationActionAsync(int id, string operation)
        {
            var record = await FindDemoReservationAsync(id);
            if (record == null) return NotFound();
            try
            {
                var updated = _demo!.StaffOperation(record.Stay.PropertyId, record.Id, operation, [], "", 0, "");
                TempData["SuccessMessage"] = $"DEMO reservation {updated.Id}: {updated.Status}.";
            }
            catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        private static void NormalizeBooking(GuestBooking model)
        {
            model.GuestName = model.GuestName?.Trim() ?? string.Empty;
            model.MobileNo = model.MobileNo?.Trim() ?? string.Empty;
            model.Email = model.Email?.Trim() ?? string.Empty;
            model.SpecialRequest = model.SpecialRequest?.Trim() ?? string.Empty;
            model.BoardPlan = string.IsNullOrWhiteSpace(model.BoardPlan) ? "EP" : model.BoardPlan.Trim();
            model.CheckInDate = model.CheckInDate.Date;
            model.CheckOutDate = model.CheckOutDate.Date;
            model.Adults = Math.Max(1, model.Adults);
            model.Children = Math.Max(0, model.Children);
        }

        private bool ValidateReservationDates(GuestBooking model)
        {
            if (string.IsNullOrWhiteSpace(model.GuestName) || string.IsNullOrWhiteSpace(model.MobileNo))
            {
                TempData["ErrorMessage"] = "Guest name and mobile number are required.";
                return false;
            }

            if (model.CheckOutDate.Date <= model.CheckInDate.Date)
            {
                TempData["ErrorMessage"] = "Departure date must be after arrival date.";
                return false;
            }

            return true;
        }

        private async Task<bool> ApplyRoomAssignmentAsync(GuestBooking booking, int roomId, int? excludeBookingId)
        {
            var room = await _context.Room.FirstOrDefaultAsync(r => r.ID == roomId && r.PropertyId == booking.PropertyId);
            if (room == null || room.Status != 1)
            {
                TempData["ErrorMessage"] = "Selected room is not active or available.";
                return false;
            }
            if (booking.PaymentGuaranteeType == "CashfreePayNow" && booking.PaymentStatus == "Paid" &&
                room.RoomCategoryId != booking.RoomCategoryId)
            {
                TempData["ErrorMessage"] = "A prepaid booking can only be assigned a room in its paid category.";
                return false;
            }

            if (booking.Adults + booking.Children > (room.Occupancy ?? 2))
            {
                TempData["ErrorMessage"] = $"Room #{room.Name} maximum occupancy is {room.Occupancy}. Booking has {booking.Adults + booking.Children} guests.";
                return false;
            }

            if (_availability != null)
            {
                var avail = await _availability.CheckAsync(roomId, booking.CheckInDate, booking.CheckOutDate, excludeBookingId: excludeBookingId);
                if (!avail.IsAvailable)
                {
                    TempData["ErrorMessage"] = $"Room #{room.Name} is unavailable: {avail.Reason}";
                    return false;
                }
            }

            booking.AssignedRoomId = room.ID;
            booking.AssignedRoomName = room.Name;
            booking.RoomId = room.ID;
            booking.RoomName = room.Name;
            booking.RoomCategoryId = room.RoomCategoryId;
            return true;
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            return _tenantContext == null ? throw new HotelScopeUnavailableException() : (await _tenantContext.GetCurrentAsync()).PropertyId;
        }

        private async Task<GuestBooking?> FindCurrentPropertyBookingAsync(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            return await _context.GuestBookings.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);
        }
    }
}
