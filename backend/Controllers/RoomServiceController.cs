using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Crm;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.CurrentProperty)]
    public class RoomServiceController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly RoomAvailabilityService _availability;
        private readonly CheckInService _checkInService;
        private readonly CheckOutService _checkOutService;
        private readonly BillingService _billing;
        private readonly GuestCrmService _crmService;
        private readonly RoomUpgradeService _upgradeService;
        private readonly ITenantContext? _tenantContext;
        private readonly IDemoBookingLifecycle? _demo;

        public RoomServiceController(ApplicationDbContext? context = null, RoomAvailabilityService? availability = null, CheckInService? checkInService = null, CheckOutService? checkOutService = null, BillingService? billing = null, GuestCrmService? crmService = null, RoomUpgradeService? upgradeService = null, ITenantContext? tenantContext = null, IDemoBookingLifecycle? demo = null) { _context = context!; _availability = availability!; _checkInService = checkInService!; _checkOutService = checkOutService!; _billing = billing!; _crmService = crmService!; _upgradeService = upgradeService!; _tenantContext = tenantContext; _demo = demo; }

        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Booking, "bookingId", OptionalResource = true, RequireCurrentProperty = true)]
        public async Task<IActionResult> CheckIn(int? bookingId = null, string? search = null)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            if (_demo != null)
            {
                if (propertyId != 1) return NotFound();
                var rows = _demo.Reservations(DemoSessions.StaffProperty);
                var rooms = DemoMvcMapper.Rooms(_demo);
                ViewBag.Rooms = rooms; ViewBag.RoomCategories = DemoMvcMapper.Categories(_demo);
                ViewBag.RoomOps = DemoMvcMapper.RoomOperations(_demo); ViewBag.StayRooms = rooms.ToDictionary(r => r.ID);
                ViewBag.InHouseStays = rows.Where(b => b.Status == "Checked in" && (string.IsNullOrWhiteSpace(search) || b.Stay.GuestName.Contains(search, StringComparison.OrdinalIgnoreCase))).Select(b => DemoMvcMapper.ToCheckIn(_demo, b)).ToList();
                ViewBag.ArrivalsToday = rows.Where(b => b.Status == "Confirmed" && b.Stay.CheckIn == _demo.Today()).Select(b => DemoMvcMapper.ToGuestBooking(_demo, b)).ToList();
                var date = _demo.Today().ToDateTime(TimeOnly.MinValue); ViewBag.BusinessDate = date;
                if (bookingId.HasValue)
                {
                    var bid = _demo.ResolveBookingId(bookingId.Value);
                    var record = rows.SingleOrDefault(b => b.Id == bid);
                    if (record == null) return NotFound();
                    if (record.Status != "Confirmed") { TempData["ErrorMessage"] = "Demo check-in requires a confirmed reservation."; return RedirectToAction(nameof(CheckIn)); }
                    ViewBag.LinkedBookingId = bookingId.Value;
                    return View(DemoMvcMapper.ToCheckIn(_demo, record));
                }
                return View(new CheckIn { CheckInDate = date, CheckOutDate = date.AddDays(1), PropertyId = 1 });
            }
            await LoadActiveRoomsAsync(propertyId);
            await LoadInHouseStaysAsync(propertyId, search);
            await LoadArrivalsTodayAsync(propertyId);

            CheckIn? model = null;
            if (bookingId.HasValue)
            {
                var booking = await _context.GuestBookings.FirstOrDefaultAsync(b => b.Id == bookingId.Value && b.PropertyId == propertyId);
                if (booking != null)
                {
                    var nights = Math.Max(1, (booking.CheckOutDate.Date - booking.CheckInDate.Date).Days);
                    var candidateRoomId = booking.AssignedRoomId ?? booking.RoomId ?? 0;
                    decimal totalAmt = 0;
                    if (candidateRoomId > 0)
                    {
                        var rm = await _context.Room.FirstOrDefaultAsync(r => r.ID == candidateRoomId && r.PropertyId == propertyId);
                        if (rm != null)
                        {
                            totalAmt = (decimal)(rm.Price ?? 0) * nights;
                        }
                    }

                    model = new CheckIn
                    {
                        GuestName = booking.GuestName,
                        MobileNo = booking.MobileNo,
                        Email = booking.Email,
                        RoomId = candidateRoomId,
                        CheckInDate = booking.CheckInDate,
                        CheckOutDate = booking.CheckOutDate,
                        Adults = booking.Adults,
                        Children = booking.Children,
                        Remarks = booking.SpecialRequest,
                        BoardPlan = booking.BoardPlan ?? "EP",
                        TotalAmount = totalAmt
                    };
                    ViewBag.LinkedBookingId = booking.Id;
                }
            }

            var businessDate = await ResolveBusinessDateAsync(propertyId);
            ViewBag.BusinessDate = businessDate;
            return View(model ?? new CheckIn { CheckInDate = businessDate, CheckOutDate = businessDate.AddDays(1), PropertyId = propertyId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "model.RoomId", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Booking, "linkedBookingId", OptionalResource = true, RequireCurrentProperty = true)]
        public async Task<IActionResult> CheckIn(CheckIn model, int? linkedBookingId = null)
        {
            if (_demo != null)
            {
                if (await GetCurrentPropertyIdAsync() != 1) return NotFound();
                var bid = linkedBookingId.HasValue ? _demo.ResolveBookingId(linkedBookingId.Value) : null;
                var record = _demo.Reservations(DemoSessions.StaffProperty).SingleOrDefault(b => b.Id == bid);
                if (record == null) { TempData["ErrorMessage"] = "Demo check-in requires a valid reservation in this property."; return RedirectToAction(nameof(CheckIn)); }
                try
                {
                    if (model.AdvancePaid != record.Payments.Sum(p => p.Amount) / 100m)
                        throw new DemoFault(409, "payment", "Check-in does not record demo payments. Record a simulation through the Finance folio workflow.");
                    if (DateOnly.FromDateTime(model.CheckInDate) != record.Stay.CheckIn || DateOnly.FromDateTime(model.CheckOutDate) != record.Stay.CheckOut ||
                        model.Adults != record.Stay.Adults || model.Children != record.Stay.Children || (model.BoardPlan ?? "EP") != record.BoardPlan)
                        throw new DemoFault(409, "stay", "Submitted dates, guests or board plan differ from the authoritative reservation. Edit the reservation first.");
                    var demoRoom = _demo.ResolveRoomId(model.RoomId) ?? throw new DemoFault(404, "room", "Selected demo room was not found.");
                    var checkedIn = _demo.StaffCheckIn(DemoSessions.StaffProperty, record.Id, demoRoom);
                    TempData["CheckedInStayId"] = _demo.NumericKey(checkedIn.Id);
                    TempData["SuccessMessage"] = $"DEMO stay {checkedIn.Id} checked in; no real reservation or payment was created.";
                }
                catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; }
                return RedirectToAction(nameof(CheckIn));
            }
            var propertyId = await GetCurrentPropertyIdAsync();
            model.PropertyId = propertyId;
            var actor = User.Identity?.Name ?? "Staff";
            var errorMessage = await _checkInService.CheckInAsync(model, actor, linkedBookingId);

            if (!string.IsNullOrEmpty(errorMessage))
            {
                ModelState.AddModelError(string.Empty, errorMessage);
            await LoadActiveRoomsAsync(propertyId);
                await LoadInHouseStaysAsync(propertyId);
                await LoadArrivalsTodayAsync(propertyId);
                ViewBag.LinkedBookingId = linkedBookingId;
                return View(model);
            }

            // Sync profile preferences if found or create CRM profile
            if (!string.IsNullOrWhiteSpace(model.MobileNo))
            {
                var tenantContext = _tenantContext == null ? throw new HotelScopeUnavailableException() : await _tenantContext.GetCurrentAsync();
                var profile = await _crmService.GetOrCreateProfileAsync(model.GuestName, model.MobileNo, model.Email, tenantId: tenantContext.TenantId);
                if (!string.IsNullOrWhiteSpace(model.Remarks))
                {
                    await _crmService.UpdatePreferencesAsync(profile.Id, model.Remarks, "", "");
                }
            }

            var room = await _context.Room.FirstOrDefaultAsync(r => r.ID == model.RoomId && r.PropertyId == propertyId);
            var roomName = room?.Name ?? model.RoomId.ToString();

            // Set check-in success metadata for post-checkin action ribbon
            TempData["CheckedInStayId"] = model.Id;
            TempData["CheckedInRoomId"] = model.RoomId;
            TempData["CheckedInRoomName"] = roomName;
            TempData["CheckedInGuestName"] = model.GuestName;
            TempData["SuccessMessage"] = $"Guest '{model.GuestName}' successfully checked into Room #{roomName} under Board Plan '{model.BoardPlan ?? "EP"}'.";

            return RedirectToAction(nameof(CheckIn));
        }

        [HttpGet]
        public async Task<IActionResult> Departures()
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            if (_demo != null) { if (propertyId != 1) return NotFound(); var rows = _demo.Reservations(DemoSessions.StaffProperty); var items = rows.Where(b => b.Status == "Checked in").Select(b => DemoMvcMapper.ToDeparture(_demo, b)).ToList(); ViewBag.BusinessDate = _demo.Today().ToDateTime(TimeOnly.MinValue); ViewBag.Rooms = DemoMvcMapper.Rooms(_demo).ToDictionary(r => r.ID, r => r); ViewBag.Stayovers = new List<CheckIn>(); ViewBag.DepartedTodayCount = rows.Count(b => b.Status == "Checked out"); ViewBag.DepartedList = rows.Where(b => b.Status == "Checked out").Select(b => DemoMvcMapper.ToCheckIn(_demo, b)).ToList(); return View(items); }
            var today = await ResolveBusinessDateAsync(propertyId);
            ViewBag.BusinessDate = today;

            // 1. Expected Departures Today (Active stays scheduled to checkout on or before today)
            var activeStays = await _context.CheckIns
                .AsNoTracking()
                .Where(c => c.PropertyId == propertyId && !_context.StayDepartures.Any(d => d.CheckInId == c.Id))
                .ToListAsync();

            var departuresToday = activeStays
                .Where(s => s.CheckOutDate.Date <= today)
                .OrderBy(s => s.CheckOutDate)
                .ToList();

            var stayovers = activeStays
                .Where(s => s.CheckOutDate.Date > today)
                .OrderBy(s => s.CheckOutDate)
                .ToList();

            // 2. Departed today
            var departedToday = await _context.StayDepartures
                .AsNoTracking()
                .Where(d => d.DepartedAt.Date == DateTime.Today)
                .Join(_context.CheckIns, d => d.CheckInId, c => c.Id, (d, c) => new { Departure = d, Stay = c })
                .Where(x => x.Stay.PropertyId == propertyId)
                .OrderByDescending(x => x.Departure.DepartedAt)
                .ToListAsync();

            // Load rooms and operational statuses
            var roomIds = activeStays.Select(s => s.RoomId).Distinct().ToList();
            var rooms = await _context.Room
                .AsNoTracking()
                .Include(r => r.RoomCategory)
                .Where(r => roomIds.Contains(r.ID))
                .ToDictionaryAsync(r => r.ID);

            var roomOps = await _context.RoomOperations
                .AsNoTracking()
                .Where(o => roomIds.Contains(o.RoomId))
                .ToDictionaryAsync(o => o.RoomId);

            // Compute authoritative checkout readiness & blockers for each departing stay
            var departureItems = new List<DepartureDeskItemViewModel>();
            foreach (var stay in departuresToday)
            {
                rooms.TryGetValue(stay.RoomId, out var rm);
                roomOps.TryGetValue(stay.RoomId, out var rop);

                var folio = await _billing.FolioAsync(stay.Id);
                var outstanding = folio?.OutstandingBalance ?? (stay.TotalAmount - stay.AdvancePaid);
                var isSettled = folio?.IsSettled ?? (outstanding <= 0);

                var hasUnpaidOrders = await _context.FoodOrders.AnyAsync(o =>
                    o.RoomId == stay.RoomId &&
                    o.CreatedAt >= stay.CheckInDate &&
                    o.PaymentStatus != "Paid" &&
                    o.PaymentStatus != "BilledToRoom" &&
                    o.Status != "Cancelled");

                var openRequests = await _context.GuestServiceRequests.CountAsync(r =>
                    r.RoomId == stay.RoomId &&
                    (r.Status == "Pending" || r.Status == "Assigned" || r.Status == "InProgress"));

                var activeLaundryCount = await _context.LaundryOrders.CountAsync(o =>
                    o.CheckInId == stay.Id &&
                    o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Delivered &&
                    o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Cancelled);

                departureItems.Add(new DepartureDeskItemViewModel
                {
                    StayId = stay.Id,
                    GuestName = stay.GuestName,
                    MobileNo = stay.MobileNo,
                    Email = stay.Email ?? string.Empty,
                    Adults = stay.Adults,
                    Children = stay.Children,
                    BoardPlan = stay.BoardPlan ?? "EP",
                    Remarks = stay.Remarks ?? string.Empty,
                    RoomId = stay.RoomId,
                    RoomName = rm?.Name ?? stay.RoomId.ToString(),
                    RoomType = rm?.RoomCategory?.CategoryName ?? rm?.RoomType ?? "Room",
                    CheckInDate = stay.CheckInDate,
                    CheckOutDate = stay.CheckOutDate,
                    Nights = Math.Max(1, (stay.CheckOutDate.Date - stay.CheckInDate.Date).Days),
                    TotalAmount = stay.TotalAmount,
                    AdvancePaid = stay.AdvancePaid,
                    OutstandingBalance = outstanding,
                    IsSettled = isSettled,
                    HasUnpaidDiningOrders = hasUnpaidOrders,
                    OpenGuestRequestsCount = openRequests,
                    HasLaundryInCustody = activeLaundryCount > 0,
                    ActiveLaundryOrdersCount = activeLaundryCount,
                    IsReadyForCheckout = isSettled && !hasUnpaidOrders && activeLaundryCount == 0,
                    CleaningStatus = rop?.CleaningStatus ?? "Occupied"
                });
            }

            ViewBag.Rooms = rooms;
            ViewBag.Stayovers = stayovers;
            ViewBag.DepartedTodayCount = departedToday.Count;
            ViewBag.DepartedList = departedToday.Select(x => x.Stay).ToList();

            return View(departureItems);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Stay, "stayId", RequireCurrentProperty = true)]
        public async Task<IActionResult> ExecuteCheckOut(int stayId)
        {
            if (_demo != null) { if (await GetCurrentPropertyIdAsync() != 1) return NotFound(); if (_demo.ResolveBookingId(stayId) is not string bid) { TempData["ErrorMessage"] = "Demo stay record not found."; return RedirectToAction(nameof(Departures)); } try { var checkedOut = _demo.StaffOperation(DemoSessions.StaffProperty, bid, "checkout", [], "", 0, ""); TempData["SuccessMessage"] = $"Guest '{checkedOut.Stay.GuestName}' checked out of DEMO stay {checkedOut.Id}."; } catch (DemoFault ex) { TempData["ErrorMessage"] = ex.Message; } return RedirectToAction(nameof(Departures)); }
            var propertyId = await GetCurrentPropertyIdAsync();
            var actor = User.Identity?.Name ?? "Staff";
            var stay = await _context.CheckIns.FirstOrDefaultAsync(s => s.Id == stayId && s.PropertyId == propertyId);
            if (stay == null)
            {
                TempData["ErrorMessage"] = "Stay record not found.";
                return RedirectToAction(nameof(Departures));
            }

            var error = await _checkOutService.CheckOutAsync(stayId, actor, propertyId);
            if (!string.IsNullOrEmpty(error))
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction(nameof(Departures));
            }

            var room = await _context.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
            var roomName = room?.Name ?? stay.RoomId.ToString();

            TempData["SuccessMessage"] = $"Guest '{stay.GuestName}' (Room #{roomName}) checked out successfully. Room transitioned to Dirty and Housekeeping turnaround task created.";
            TempData["CheckedOutRoomId"] = stay.RoomId;
            TempData["CheckedOutRoomName"] = roomName;

            return RedirectToAction(nameof(Departures));
        }

        [HttpGet]
        [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.RoomCategory, "categoryId", OptionalResource = true, RequireCurrentProperty = true)]
        public async Task<IActionResult> CandidateRooms(int adults, int children, DateTime checkInDate, DateTime checkOutDate, int? categoryId)
        {
            if (_demo != null)
            {
                if (await GetCurrentPropertyIdAsync() != 1) return NotFound();
                try
                {
                    var demoCandidates = new List<object>();
                    var categories = DemoMvcMapper.Categories(_demo).Where(c => !categoryId.HasValue || c.Id == categoryId).ToArray();
                    if (categories.Length == 0) return NotFound(new { success = false, message = "Demo room category not found in this property." });
                    foreach (var category in categories)
                    {
                        var stay = new DemoStayInput(DemoSessions.StaffProperty, category.ShortCode, DateOnly.FromDateTime(checkInDate), DateOnly.FromDateTime(checkOutDate), 1, adults, children);
                        foreach (var room in _demo.CandidateRooms(stay)) demoCandidates.Add(new { id = _demo.NumericKey(room), name = room, category = category.CategoryName, floor = 1, price = category.BasePrice, occupancy = category.MaxAdults + category.MaxChildren, cleaningStatus = "Demo ready", isClean = true });
                    }
                    return Json(new { success = true, candidates = demoCandidates });
                }
                catch (DemoFault ex) { return BadRequest(new { success = false, message = ex.Message }); }
            }
            var propertyId = await GetCurrentPropertyIdAsync();
            var totalGuests = Math.Max(1, adults + children);
            var query = _context.Room
                .AsNoTracking()
                .Include(r => r.RoomCategory)
                .Where(r => r.PropertyId == propertyId && r.Status == 1 && (r.Occupancy ?? 2) >= totalGuests);

            if (categoryId.HasValue && categoryId.Value > 0)
            {
                query = query.Where(r => r.RoomCategoryId == categoryId.Value);
            }

            var rooms = await query.OrderBy(r => r.Floor).ThenBy(r => r.Name).ToListAsync();
            var roomIds = rooms.Select(r => r.ID).ToList();
            var roomOps = await _context.RoomOperations.AsNoTracking()
                .Where(o => roomIds.Contains(o.RoomId))
                .ToDictionaryAsync(o => o.RoomId);

            var candidates = new List<object>();
            foreach (var r in rooms)
            {
                var avail = await _availability.CheckAsync(r.ID, checkInDate, checkOutDate);
                if (avail.IsAvailable)
                {
                    roomOps.TryGetValue(r.ID, out var rop);
                    var clean = rop?.CleaningStatus ?? CleaningStatus.Uninspected;
                    if (!CleaningStatus.IsReadyForGuest(clean))
                    {
                        continue;
                    }

                    candidates.Add(new
                    {
                        id = r.ID,
                        name = r.Name,
                        category = r.RoomCategory?.CategoryName ?? r.RoomType,
                        floor = r.Floor ?? 1,
                        price = r.Price ?? 0,
                        occupancy = r.Occupancy ?? 2,
                        cleaningStatus = clean,
                        isClean = true
                    });
                }
            }

            return Json(new { success = true, candidates });
        }

        [HttpGet]
        public async Task<IActionResult> LookupGuestProfile(string mobileNo)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            var context = _tenantContext == null ? throw new HotelScopeUnavailableException() : await _tenantContext.GetCurrentAsync();
            if (string.IsNullOrWhiteSpace(mobileNo))
                return Json(new { success = false, message = "Mobile number required." });

            var cleanPhone = mobileNo.Trim();
            var profile = await _context.GuestProfiles
                .FirstOrDefaultAsync(p => p.TenantId == context.TenantId && p.MobileNo == cleanPhone);

            if (profile == null)
                return Json(new { success = false, message = "Guest not found in CRM." });

            // STRICT PRIVACY: Return guest-facing model ONLY (InternalStaffNotes is completely excluded)
            var dossier = await _crmService.GetGuestFacingDossierAsync(profile.Id, context.TenantId);
            return Json(new { success = true, profile = dossier });
        }

        [HttpGet]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Stay, "checkInId", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "newRoomId", RequireCurrentProperty = true)]
        public async Task<IActionResult> QuoteUpgrade(int checkInId, int newRoomId)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            var propertyId = await GetCurrentPropertyIdAsync();
            var (quote, error) = await _upgradeService.QuoteUpgradeAsync(checkInId, newRoomId, propertyId);
            if (error != null)
                return Json(new { success = false, message = error });

            return Json(new { success = true, quote });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Stay, "checkInId", RequireCurrentProperty = true)]
        [HotelScopedEndpoint(HotelPermissions.StaysManage, HotelEndpointTarget.Room, "newRoomId", RequireCurrentProperty = true)]
        public async Task<IActionResult> ExecuteUpgrade(
            int checkInId,
            int newRoomId,
            string upgradeType,
            string reason,
            string? authorizedBy,
            string? clientOperationId)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            var propertyId = await GetCurrentPropertyIdAsync();
            var actor = User.Identity?.Name ?? "Staff";
            var result = await _upgradeService.ExecuteUpgradeAsync(
                checkInId, newRoomId, upgradeType, reason, actor, authorizedBy, clientOperationId, propertyId);

            if (!result.Success)
            {
                TempData["ErrorMessage"] = result.ErrorMessage;
            }
            else
            {
                TempData["SuccessMessage"] = $"Room move successful ({upgradeType}). New Room assigned.";
            }

            return RedirectToAction(nameof(CheckIn));
        }

        private async Task LoadActiveRoomsAsync(int propertyId)
        {
            var availableRooms = await _context.Room
                .Include(r => r.RoomCategory)
                .Where(r => r.PropertyId == propertyId && r.Status == 1)
                .OrderBy(r => r.Floor)
                .ThenBy(r => r.Name)
                .ToListAsync();

            var roomOps = await _context.RoomOperations
                .AsNoTracking()
                .Where(o => availableRooms.Select(r => r.ID).Contains(o.RoomId))
                .ToDictionaryAsync(o => o.RoomId);

            ViewBag.Rooms = availableRooms;
            ViewBag.RoomOps = roomOps;
            ViewBag.RoomCategories = await _context.RoomCategories
                .Where(c => c.PropertyId == propertyId && c.IsActive)
                .OrderBy(c => c.SortOrder)
                .ToListAsync();
        }

        private async Task LoadInHouseStaysAsync(int propertyId, string? search = null)
        {
            var query = _context.CheckIns
                .Where(c => c.PropertyId == propertyId && !_context.StayDepartures.Any(d => d.CheckInId == c.Id));

            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim().ToLower();
                query = query.Where(c => c.GuestName.ToLower().Contains(q) || c.MobileNo.Contains(q));
            }

            var activeStays = await query
                .OrderByDescending(c => c.CheckInDate)
                .ToListAsync();

            var roomIds = activeStays.Select(s => s.RoomId).ToList();
            var stayRooms = await _context.Room
                .Include(r => r.RoomCategory)
                .Where(r => roomIds.Contains(r.ID))
                .ToDictionaryAsync(r => r.ID);

            ViewBag.InHouseStays = activeStays;
            ViewBag.StayRooms = stayRooms;
        }

        private async Task LoadArrivalsTodayAsync(int propertyId)
        {
            var today = await ResolveBusinessDateAsync(propertyId);
            var arrivals = await _context.GuestBookings
                .AsNoTracking()
                .Where(b => b.PropertyId == propertyId && b.CheckInDate.Date == today && (b.Status == "Confirmed" || b.Status == "Pending"))
                .OrderBy(b => b.Status == "Confirmed" ? 0 : 1)
                .ThenBy(b => b.GuestName)
                .ToListAsync();

            ViewBag.ArrivalsToday = arrivals;
        }

        private async Task<DateTime> ResolveBusinessDateAsync(int propertyId)
        {
            var date = await _context.HotelBusinessDates.AsNoTracking()
                .Where(d => d.PropertyId == propertyId && d.IsOpen)
                .OrderByDescending(d => d.CurrentBusinessDate)
                .Select(d => (DateTime?)d.CurrentBusinessDate).FirstOrDefaultAsync();
            return date?.Date ?? DateTime.Today;
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext == null)
            {
                throw new HotelScopeUnavailableException();
            }

            var context = await _tenantContext.GetCurrentAsync();
            return context.PropertyId;
        }
    }

    public class DepartureDeskItemViewModel
    {
        public int StayId { get; set; }
        public string GuestName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public int Adults { get; set; }
        public int Children { get; set; }
        public string BoardPlan { get; set; } = string.Empty;
        public string Remarks { get; set; } = string.Empty;
        public int RoomId { get; set; }
        public string RoomName { get; set; } = string.Empty;
        public string RoomType { get; set; } = string.Empty;
        public DateTime CheckInDate { get; set; }
        public DateTime CheckOutDate { get; set; }
        public int Nights { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal AdvancePaid { get; set; }
        public decimal OutstandingBalance { get; set; }
        public bool IsSettled { get; set; }
        public bool HasUnpaidDiningOrders { get; set; }
        public int OpenGuestRequestsCount { get; set; }
        public bool HasLaundryInCustody { get; set; }
        public int ActiveLaundryOrdersCount { get; set; }
        public bool IsReadyForCheckout { get; set; }
        public string CleaningStatus { get; set; } = string.Empty;
    }
}
