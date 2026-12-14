using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using System.Text.Json;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Booking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Controllers;

/// <summary>
/// Authoritative controller for the guest premium booking stepper journey.
/// Generic across all SharannOS properties (Zero-Code per property).
/// Steps:
/// 1. /Booking?propertyId=X (Dates & Occupancy)
/// 2. /Booking/Rooms (Room Category Availability)
/// 3. /Booking/Enhancements (Property-scoped Add-on Catalog)
/// 4. /Booking/GuestDetails (Guest Details & Preferences)
/// 5. /Booking/Review (Price Breakdown, Taxes & Payment Guarantee)
/// 6. POST /Booking/CreateBooking (Atomic reservation creation & snapshotting)
/// 7. /Booking/Confirmation/{id} (Luxury Booking Confirmation)
/// </summary>
public class BookingController : Controller
{
    private const string BookingCancellationTerms = "Free cancellation up to 48 hours prior to arrival. Cancellations made within 48 hours may be subject to one night's room charge.";
    private readonly ApplicationDbContext _db;
    private readonly RoomAvailabilityService _availabilityService;
    private readonly InventoryHoldService _inventoryHoldService;
    private readonly PropertyBookingEnhancementService _enhancementService;
    private readonly BookingHandoffService _handoffService;
    private readonly TaxService _taxService;
    private readonly Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? _automationEngine;
    private readonly Dotnetdashboard.Application.Automation.Documents.IDocumentService? _documentService;
    private readonly ILogger<BookingController>? _logger;
    private readonly ReservationPaymentService? _reservationPayments;

    public BookingController(
        ApplicationDbContext db,
        RoomAvailabilityService availabilityService,
        PropertyBookingEnhancementService enhancementService,
        BookingHandoffService handoffService,
        TaxService taxService,
        Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null,
        Dotnetdashboard.Application.Automation.Documents.IDocumentService? documentService = null,
        ILogger<BookingController>? logger = null,
        ReservationPaymentService? reservationPayments = null)
    {
        _db = db;
        _availabilityService = availabilityService;
        _inventoryHoldService = new InventoryHoldService(db, availabilityService);
        _enhancementService = enhancementService;
        _handoffService = handoffService;
        _taxService = taxService;
        _automationEngine = automationEngine;
        _documentService = documentService;
        _logger = logger;
        _reservationPayments = reservationPayments;
    }

    [HttpGet]
    [Route("Booking")]
    [Route("Booking/Index")]
    public async Task<IActionResult> Index(int? propertyId, DateTime? checkIn, DateTime? checkOut, int adults = 1, int children = 0)
    {
        var targetPropertyId = await ResolvePropertyIdAsync(propertyId);
        var property = await _db.HotelProperties
            .Include(p => p.Tenant)
            .FirstOrDefaultAsync(p => p.Id == targetPropertyId && p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active);

        if (property == null) return NotFound("Property not found or inactive.");

        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == targetPropertyId);

        var checkInDate = checkIn ?? DateTime.Today;
        var checkOutDate = checkOut ?? DateTime.Today.AddDays(1);
        if (checkOutDate <= checkInDate) checkOutDate = checkInDate.AddDays(1);

        var model = new BookingSearchViewModel
        {
            PropertyId = targetPropertyId,
            PropertyName = company?.HotelName ?? property.Name,
            PropertyCity = company?.City ?? "India",
            CheckInDate = checkInDate,
            CheckOutDate = checkOutDate,
            Adults = Math.Max(1, adults),
            Children = Math.Max(0, children)
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Rooms(int propertyId, DateTime checkIn, DateTime checkOut, int adults = 1, int children = 0)
    {
        if (checkOut <= checkIn)
        {
            TempData["ErrorMessage"] = "Check-out date must be after check-in date.";
            return RedirectToAction(nameof(Index), new { propertyId });
        }

        var property = await _db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId && p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active);
        if (property == null) return NotFound("Property not found.");

        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);

        var search = new BookingSearchViewModel
        {
            PropertyId = propertyId,
            PropertyName = company?.HotelName ?? property.Name,
            PropertyCity = company?.City ?? "India",
            CheckInDate = checkIn,
            CheckOutDate = checkOut,
            Adults = Math.Max(1, adults),
            Children = Math.Max(0, children)
        };

        var available = await _availabilityService.GetAvailableCategoriesAsync(
            propertyId,
            checkIn,
            checkOut,
            search.Adults,
            search.Children);

        var model = new BookingCategorySelectionViewModel
        {
            Search = search,
            AvailableCategories = available
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Enhancements(
        int propertyId,
        int categoryId,
        DateTime checkIn,
        DateTime checkOut,
        int adults = 1,
        int children = 0)
    {
        var category = await _db.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId && c.IsActive);
        if (category == null) return NotFound("Room category not found for this property.");

        var property = await _db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId);
        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);

        var search = new BookingSearchViewModel
        {
            PropertyId = propertyId,
            PropertyName = company?.HotelName ?? property?.Name ?? "SharannOS",
            PropertyCity = company?.City ?? "India",
            CheckInDate = checkIn,
            CheckOutDate = checkOut,
            Adults = Math.Max(1, adults),
            Children = Math.Max(0, children)
        };

        var availableEnhancements = await _enhancementService.GetAvailableForBookingAsync(propertyId);

        var model = new BookingEnhancementSelectionViewModel
        {
            Search = search,
            RoomCategoryId = categoryId,
            CategoryName = category.CategoryName,
            RoomBasePricePerNight = category.BasePrice,
            RoomTotalAmount = category.BasePrice * search.Nights,
            AvailableEnhancements = availableEnhancements
        };

        return View(model);
    }

    [HttpPost]
    public IActionResult ProceedToGuestDetails(
        int propertyId,
        int categoryId,
        DateTime checkIn,
        DateTime checkOut,
        int adults,
        int children,
        string selectedEnhancementsJson)
    {
        var selectedList = new List<SelectedEnhancementItemInput>();
        if (!string.IsNullOrWhiteSpace(selectedEnhancementsJson))
        {
            try
            {
                selectedList = JsonSerializer.Deserialize<List<SelectedEnhancementItemInput>>(selectedEnhancementsJson) ?? [];
            }
            catch { }
        }

        TempData["Booking_PropertyId"] = propertyId;
        TempData["Booking_CategoryId"] = categoryId;
        TempData["Booking_CheckIn"] = checkIn.ToString("yyyy-MM-dd");
        TempData["Booking_CheckOut"] = checkOut.ToString("yyyy-MM-dd");
        TempData["Booking_Adults"] = adults;
        TempData["Booking_Children"] = children;
        TempData["Booking_Enhancements"] = selectedEnhancementsJson;

        return RedirectToAction(nameof(GuestDetails));
    }

    [HttpGet]
    public async Task<IActionResult> GuestDetails()
    {
        if (TempData["Booking_PropertyId"] == null)
        {
            return RedirectToAction(nameof(Index));
        }

        var propertyId = Convert.ToInt32(TempData["Booking_PropertyId"]);
        var categoryId = Convert.ToInt32(TempData["Booking_CategoryId"]);
        var checkIn = DateTime.Parse(TempData["Booking_CheckIn"]!.ToString()!);
        var checkOut = DateTime.Parse(TempData["Booking_CheckOut"]!.ToString()!);
        var adults = Convert.ToInt32(TempData["Booking_Adults"]);
        var children = Convert.ToInt32(TempData["Booking_Children"]);
        var enhJson = TempData["Booking_Enhancements"]?.ToString() ?? "[]";

        // Keep TempData alive for post or back navigation
        TempData.Keep();

        var category = await _db.RoomCategories.FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId);
        var property = await _db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId);
        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);

        var search = new BookingSearchViewModel
        {
            PropertyId = propertyId,
            PropertyName = company?.HotelName ?? property?.Name ?? "SharannOS",
            PropertyCity = company?.City ?? "India",
            CheckInDate = checkIn,
            CheckOutDate = checkOut,
            Adults = adults,
            Children = children
        };

        var selectedEnhancements = JsonSerializer.Deserialize<List<SelectedEnhancementItemInput>>(enhJson) ?? [];

        var model = new BookingGuestDetailsViewModel
        {
            ReviewKey = Guid.NewGuid().ToString("N"),
            Search = search,
            RoomCategoryId = categoryId,
            CategoryName = category?.CategoryName ?? "Deluxe",
            RoomBasePricePerNight = category?.BasePrice ?? 0m,
            SelectedEnhancements = selectedEnhancements
        };

        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Review(BookingGuestDetailsViewModel input, string selectedEnhancementsJson)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var propertyId = input.Search.PropertyId;
        var categoryId = input.RoomCategoryId;
        var checkIn = input.Search.CheckInDate;
        var checkOut = input.Search.CheckOutDate;

        var property = await _db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId);
        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        var category = await _db.RoomCategories.FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId);

        if (property == null || property.Status != Dotnetdashboard.Domain.Tenancy.TenantStatus.Active ||
            category == null || !category.IsActive)
            return NotFound("Property or Room category not found.");

        if (input.Search.Adults < 1 || input.Search.Children < 0 || input.Search.Adults > category.MaxAdults ||
            input.Search.Children > category.MaxChildren)
            return BadRequest("Guest counts exceed category capacity.");

        if (checkIn.Date < DateTime.Today || checkOut.Date <= checkIn.Date)
            return BadRequest("Please choose valid future stay dates.");

        var nights = Math.Max(1, (checkOut.Date - checkIn.Date).Days);
        var guests = input.Search.Adults + input.Search.Children;

        // Authoritative Room Pricing & Tax calculation
        var roomBaseTariff = category.BasePrice;
        var roomSubTotal = roomBaseTariff * nights;
        var roomTax = _taxService.CalculateRoomTax(roomBaseTariff, roomSubTotal);

        // Authoritative Enhancement Pricing & Tax calculation
        var selectedItems = new List<SelectedEnhancementItemInput>();
        if (!string.IsNullOrWhiteSpace(selectedEnhancementsJson))
        {
            try
            {
                selectedItems = JsonSerializer.Deserialize<List<SelectedEnhancementItemInput>>(selectedEnhancementsJson) ?? [];
            }
            catch { }
        }
        if (selectedItems.Any(item => item.Quantity is < 1 or > 10 || item.GuestNotes?.Length > 500))
            return BadRequest("Choose a quantity from 1 to 10 and keep request notes under 500 characters.");

        var confirmedLines = new List<BookingEnhancementLineItemViewModel>();
        var requestedLines = new List<BookingEnhancementLineItemViewModel>();
        var quotedEnhancements = new List<BookingQuoteEnhancement>();

        decimal enhSubTotal = 0m;
        decimal enhTaxTotal = 0m;

        if (selectedItems.Count > 0)
        {
            var catalogItems = await _enhancementService.GetAvailableForBookingAsync(propertyId);

            foreach (var sel in selectedItems.DistinctBy(item => item.EnhancementId))
            {
                var catalogItem = catalogItems.FirstOrDefault(e => e.Id == sel.EnhancementId);
                if (catalogItem == null) continue; // Skip unknown or foreign enhancement

                var calc = PropertyBookingEnhancementService.CalculateEnhancementPrice(catalogItem, nights, guests, sel.Quantity);
                var quantity = Math.Max(1, sel.Quantity);

                var line = new BookingEnhancementLineItemViewModel
                {
                    EnhancementId = catalogItem.Id,
                    Code = catalogItem.Code,
                    DisplayName = catalogItem.DisplayName,
                    Category = catalogItem.Category,
                    PricingType = catalogItem.PricingType,
                    UnitPrice = catalogItem.Price,
                    Quantity = quantity,
                    BasePrice = calc.BasePrice,
                    TaxAmount = calc.TaxAmount,
                    GrandTotal = calc.GrandTotal,
                    IsGuaranteed = catalogItem.IsGuaranteed,
                    Notes = sel.GuestNotes
                };

                quotedEnhancements.Add(new BookingQuoteEnhancement
                {
                    PropertyBookingEnhancementId = catalogItem.Id,
                    Code = catalogItem.Code,
                    DisplayName = catalogItem.DisplayName,
                    Category = catalogItem.Category,
                    PricingType = catalogItem.PricingType,
                    UnitPrice = catalogItem.Price,
                    Quantity = quantity,
                    NightsCount = nights,
                    GuestsCount = Math.Max(1, guests),
                    BasePrice = calc.BasePrice,
                    TaxRate = catalogItem.TaxRate,
                    TaxAmount = calc.TaxAmount,
                    GrandTotal = calc.GrandTotal,
                    IsGuaranteed = catalogItem.IsGuaranteed,
                    OperationalHandoffType = catalogItem.OperationalHandoffType,
                    GuestNotes = sel.GuestNotes
                });

                if (catalogItem.IsGuaranteed)
                {
                    confirmedLines.Add(line);
                    enhSubTotal += calc.BasePrice;
                    enhTaxTotal += calc.TaxAmount;
                }
                else
                {
                    requestedLines.Add(line);
                }
            }
        }

        var totalSubTotal = roomSubTotal + enhSubTotal;
        var grandTax = roomTax.TotalTax + enhTaxTotal;
        var grandTotal = totalSubTotal + grandTax;
        var quote = new BookingQuoteSnapshot
        {
            PropertyId = propertyId,
            RoomCategoryId = categoryId,
            CategoryName = category.CategoryName,
            CheckInDate = checkIn.Date,
            CheckOutDate = checkOut.Date,
            Adults = input.Search.Adults,
            Children = input.Search.Children,
            NightlyRoomTariff = roomBaseTariff,
            RoomSubTotal = roomSubTotal,
            RoomTaxAmount = roomTax.TotalTax,
            EnhancementsSubTotal = enhSubTotal,
            EnhancementsTaxAmount = enhTaxTotal,
            SubTotal = totalSubTotal,
            TaxAmount = grandTax,
            GrandTotal = grandTotal,
            CancellationTerms = BookingCancellationTerms,
            Enhancements = quotedEnhancements
        };
        var quoteJson = JsonSerializer.Serialize(quote);

        var prefBuilder = new List<string>();
        if (!string.IsNullOrWhiteSpace(input.BedPreference)) prefBuilder.Add($"Bed: {input.BedPreference}");
        if (!string.IsNullOrWhiteSpace(input.FloorPreference)) prefBuilder.Add($"Floor: {input.FloorPreference}");
        if (!string.IsNullOrWhiteSpace(input.ArrivalEstimatedTime)) prefBuilder.Add($"ETA: {input.ArrivalEstimatedTime}");

        var model = new BookingReviewViewModel
        {
            PropertyId = propertyId,
            PropertyName = company?.HotelName ?? property.Name,
            PropertyAddress = company?.Address ?? "",
            PropertyCity = company?.City ?? "India",
            CheckInDate = checkIn,
            CheckOutDate = checkOut,
            Nights = nights,
            Adults = input.Search.Adults,
            Children = input.Search.Children,
            RoomCategoryId = categoryId,
            CategoryName = category.CategoryName,
            NightlyRoomTariff = roomBaseTariff,
            RoomSubTotal = roomSubTotal,
            RoomTaxAmount = roomTax.TotalTax,
            ConfirmedEnhancements = confirmedLines,
            RequestedEnhancements = requestedLines,
            EnhancementsSubTotal = enhSubTotal,
            EnhancementsTaxAmount = enhTaxTotal,
            SubTotal = totalSubTotal,
            TotalTaxAmount = grandTax,
            GrandTotal = grandTotal,
            GuestName = input.GuestName.Trim(),
            MobileNo = input.MobileNo.Trim(),
            Email = input.Email?.Trim() ?? string.Empty,
            SpecialRequest = input.SpecialRequest?.Trim(),
            PreferencesSummary = prefBuilder.Count > 0 ? string.Join(" | ", prefBuilder) : null,
            PaymentGuaranteeType = "PayAtHotel"
        };
        model.CancellationTerms = quote.CancellationTerms;

        string? previousHoldId = null;
        if (TempData.Peek("FinalBookingSubmission") is string previousJson)
        {
            try { previousHoldId = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(previousJson)?.InventoryHoldId; }
            catch (JsonException) { }
        }

        InventoryHold? hold;
        try
        {
            hold = await _inventoryHoldService.TryCreateAsync(
                propertyId, categoryId, checkIn, checkOut, grandTotal, previousHoldId, input.ReviewKey, quoteJson);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not hold room inventory for property {PropertyId} and category {CategoryId}.", propertyId, categoryId);
            TempData["ErrorMessage"] = "This room could not be held right now. Please try selecting it again.";
            return RedirectToAction(nameof(Index), new { propertyId });
        }
        if (hold == null)
        {
            TempData["ErrorMessage"] = "This room category is no longer available for your dates. Please choose another one.";
            return RedirectToAction(nameof(Rooms), new
            {
                propertyId,
                checkIn = checkIn.ToString("yyyy-MM-dd"),
                checkOut = checkOut.ToString("yyyy-MM-dd"),
                adults = input.Search.Adults,
                children = input.Search.Children
            });
        }

        // The signed TempData submission carries the hold identifier to confirmation.
        TempData["FinalBookingSubmission"] = JsonSerializer.Serialize(new CreateBookingSubmissionModel
        {
            InventoryHoldId = hold.Id,
            PropertyId = propertyId,
            RoomCategoryId = categoryId,
            CheckInDate = checkIn,
            CheckOutDate = checkOut,
            Adults = input.Search.Adults,
            Children = input.Search.Children,
            GuestName = input.GuestName.Trim(),
            MobileNo = input.MobileNo.Trim(),
            Email = input.Email?.Trim() ?? string.Empty,
            SpecialRequest = input.SpecialRequest?.Trim(),
            ArrivalEstimatedTime = input.ArrivalEstimatedTime,
            BedPreference = input.BedPreference,
            FloorPreference = input.FloorPreference,
            PaymentGuaranteeType = "PayAtHotel"
        });

        ViewBag.OnlinePaymentAvailable = _reservationPayments?.IsAvailable == true;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBooking(string paymentMode)
    {
        if (string.Equals(paymentMode, "CashfreePayNow", StringComparison.Ordinal))
            return await StartOnlineCheckoutAsync();

        if (!string.Equals(paymentMode, "PayAtHotel", StringComparison.Ordinal))
            return BadRequest("Online prepayment is not available for reservations yet.");

        var json = TempData["FinalBookingSubmission"]?.ToString();
        if (string.IsNullOrWhiteSpace(json))
        {
            TempData["ErrorMessage"] = "Session expired or invalid booking submission. Please restart search.";
            return RedirectToAction(nameof(Index));
        }

        var submission = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(json);
        if (submission == null) return RedirectToAction(nameof(Index));

        var startedPayment = await _db.ReservationPaymentIntents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.InventoryHoldId == submission.InventoryHoldId);
        if (startedPayment != null)
        {
            if (startedPayment.PropertyId != submission.PropertyId ||
                startedPayment.SubmissionJson != JsonSerializer.Serialize(submission) ||
                !GrantCheckoutAccess(startedPayment))
                return NotFound("Checkout access is unavailable or expired.");
            TempData.Keep("FinalBookingSubmission");
            TempData["ErrorMessage"] = "Online payment was started for this room hold. Please check its status before booking again.";
            return RedirectToAction(nameof(Pay), new { id = startedPayment.Id });
        }

        // 1. Resolve Authoritative Property & Tenant
        var property = await _db.HotelProperties
            .Include(p => p.Tenant)
            .FirstOrDefaultAsync(p => p.Id == submission.PropertyId && p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active);
        if (property == null) return BadRequest("Selected property is invalid or inactive.");

        var category = await _db.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == submission.RoomCategoryId && c.PropertyId == submission.PropertyId && c.IsActive);
        if (category == null) return BadRequest("Selected room category is invalid for this property.");

        if (submission.CheckInDate.Date < DateTime.Today || submission.CheckOutDate.Date <= submission.CheckInDate.Date ||
            submission.Adults < 1 || submission.Children < 0 || submission.Adults > category.MaxAdults || submission.Children > category.MaxChildren ||
            string.IsNullOrWhiteSpace(submission.GuestName) || string.IsNullOrWhiteSpace(submission.MobileNo) ||
            !new System.ComponentModel.DataAnnotations.PhoneAttribute().IsValid(submission.MobileNo) ||
            (!string.IsNullOrEmpty(submission.Email) && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(submission.Email)))
            return BadRequest("Invalid dates, guest information or category occupancy. Review the booking again.");

        // Revalidate capacity in the same serializable transaction that writes the booking.
        using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            var hold = await _db.InventoryHolds.FirstOrDefaultAsync(h => h.Id == submission.InventoryHoldId);
            if (hold?.Status == InventoryHold.Consumed && hold.GuestBookingId.HasValue)
            {
                await transaction.RollbackAsync();
                return await CreateConfirmationRedirectAsync(hold.GuestBookingId.Value, submission.InventoryHoldId);
            }

            if (hold == null || hold.Status != InventoryHold.Active ||
                hold.ExpiresAtUtc <= DateTime.UtcNow ||
                hold.PropertyId != submission.PropertyId ||
                hold.RoomCategoryId != submission.RoomCategoryId ||
                hold.CheckInDate != submission.CheckInDate.Date ||
                hold.CheckOutDate != submission.CheckOutDate.Date)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "Your room hold expired. Please select a room again.";
                return RedirectToAction(nameof(Index), new { propertyId = submission.PropertyId });
            }

            var quote = string.IsNullOrWhiteSpace(hold.QuoteSnapshotJson)
                ? null
                : JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson);
            if (quote == null || quote.PropertyId != submission.PropertyId ||
                quote.RoomCategoryId != submission.RoomCategoryId ||
                quote.CheckInDate != submission.CheckInDate.Date ||
                quote.CheckOutDate != submission.CheckOutDate.Date ||
                quote.Adults != submission.Adults || quote.Children != submission.Children ||
                quote.Currency != "INR" || quote.GrandTotal != hold.QuotedTotal ||
                string.IsNullOrWhiteSpace(quote.CategoryName) ||
                string.IsNullOrWhiteSpace(quote.CancellationTerms) ||
                quote.Enhancements == null ||
                quote.SubTotal != quote.RoomSubTotal + quote.EnhancementsSubTotal ||
                quote.TaxAmount != quote.RoomTaxAmount + quote.EnhancementsTaxAmount ||
                quote.GrandTotal != quote.SubTotal + quote.TaxAmount ||
                quote.EnhancementsSubTotal != quote.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.BasePrice) ||
                quote.EnhancementsTaxAmount != quote.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.TaxAmount))
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "Your booking quote is no longer valid. Please review the current price again.";
                return RedirectToAction(nameof(Index), new { propertyId = submission.PropertyId });
            }

            var availability = await _availabilityService.CheckCategoryAvailabilityAsync(
                submission.RoomCategoryId,
                submission.PropertyId,
                submission.CheckInDate,
                submission.CheckOutDate,
                excludeHoldId: hold.Id);

            if (!availability.IsAvailable || availability.AvailableRoomsCount <= 0)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "The last room in this category was just reserved by another guest. Please select another room category.";
                return RedirectToAction(nameof(Rooms), new
                {
                    propertyId = submission.PropertyId,
                    checkIn = submission.CheckInDate.ToString("yyyy-MM-dd"),
                    checkOut = submission.CheckOutDate.ToString("yyyy-MM-dd"),
                    adults = submission.Adults,
                    children = submission.Children
                });
            }

            // 3. Find or safely create tenant-scoped GuestProfile
            var guestProfile = await _db.GuestProfiles
                .FirstOrDefaultAsync(g => g.TenantId == property.TenantId && g.MobileNo == submission.MobileNo);

            if (guestProfile == null)
            {
                guestProfile = new GuestProfile
                {
                    TenantId = property.TenantId,
                    FullName = submission.GuestName,
                    MobileNo = submission.MobileNo,
                    Email = submission.Email,
                    VipTier = GuestVipTier.Standard,
                    RoomPreferences = string.Join(", ", new[] { submission.BedPreference, submission.FloorPreference }.Where(s => !string.IsNullOrWhiteSpace(s)))
                };
                _db.GuestProfiles.Add(guestProfile);
                await _db.SaveChangesAsync();
            }

            // 4. Create Authoritative GuestBooking
            var booking = new GuestBooking
            {
                PropertyId = submission.PropertyId,
                RoomCategoryId = category.Id,
                RoomName = quote.CategoryName,
                GuestName = submission.GuestName,
                MobileNo = submission.MobileNo,
                Email = submission.Email,
                CheckInDate = submission.CheckInDate,
                CheckOutDate = submission.CheckOutDate,
                Adults = submission.Adults,
                Children = submission.Children,
                SpecialRequest = submission.SpecialRequest ?? string.Empty,
                Status = BookingStatus.Confirmed,
                Source = ReservationSource.DirectWeb,
                CreatedAt = DateTime.UtcNow,
                GuestProfileId = guestProfile.Id,
                PaymentGuaranteeType = "PayAtHotel",
                PaymentStatus = "PendingGuarantee",
                ArrivalEstimatedTime = submission.ArrivalEstimatedTime,
                GuestPreferences = $"Bed: {submission.BedPreference ?? "Standard"} | Floor: {submission.FloorPreference ?? "Any"}"
            };

            _db.GuestBookings.Add(booking);
            await _db.SaveChangesAsync(); // Generates booking.Id

            // 5. Create Historical Snapshots for Enhancements
            foreach (var line in quote.Enhancements)
                _db.BookingEnhancementSnapshots.Add(line.ToBookingSnapshot(booking.Id));

            // 6. Update Booking Totals
            booking.SubTotal = quote.SubTotal;
            booking.TaxAmount = quote.TaxAmount;
            booking.EnhancementsTotal = quote.EnhancementsSubTotal + quote.EnhancementsTaxAmount;
            booking.GrandTotal = quote.GrandTotal;

            hold.Status = InventoryHold.Consumed;
            hold.GuestBookingId = booking.Id;

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger?.LogInformation("[SharannOS Booking] Successfully created Booking #{Id} for {Guest} at Property #{PropertyId}. Total: {Total}",
                booking.Id, booking.GuestName, booking.PropertyId, booking.GrandTotal);

            // 7. Pre-Arrival Departmental Operational Handoffs (Idempotent)
            try
            {
                await _handoffService.ProcessHandoffsForBookingAsync(booking.Id);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "[SharannOS Booking] Operational handoff error for Booking #{Id}", booking.Id);
            }

            // 8. Publish Automation Event
            if (_automationEngine != null)
            {
                try
                {
                    await _automationEngine.PublishAsync(
                        AutomationEventTypes.ReservationConfirmed,
                        nameof(GuestBooking),
                        booking.Id.ToString(),
                        new
                        {
                            GuestName = booking.GuestName,
                            Email = booking.Email,
                            MobileNo = booking.MobileNo,
                            BookingNumber = $"SH-BK-{booking.Id:D5}",
                            RoomCategory = category.CategoryName,
                            CheckInDate = booking.CheckInDate.ToString("dd MMM yyyy"),
                            CheckOutDate = booking.CheckOutDate.ToString("dd MMM yyyy"),
                            Adults = booking.Adults.ToString(),
                            Children = booking.Children.ToString(),
                            GrandTotal = booking.GrandTotal.ToString("F2")
                        },
                        booking.PropertyId,
                        "GuestBookingEngine");
                }
                catch { }
            }

            // 9. Generate Document Artifact
            if (_documentService != null)
            {
                try
                {
                    await _documentService.GenerateBookingConfirmationAsync(booking.Id, "GuestBookingEngine", booking.PropertyId);
                }
                catch { }
            }

            return await CreateConfirmationRedirectAsync(booking.Id, submission.InventoryHoldId);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger?.LogError(ex, "[SharannOS Booking] Transaction failed during booking creation.");
            TempData["ErrorMessage"] = "An unexpected error occurred while confirming your reservation. Please try again.";
            return RedirectToAction(nameof(Index), new { propertyId = submission.PropertyId });
        }
    }

    private async Task<IActionResult> StartOnlineCheckoutAsync()
    {
        if (_reservationPayments?.IsAvailable != true)
            return BadRequest("Online reservation payment is unavailable.");
        if (!HttpContext.RequestServices.GetRequiredService<HotelCheckoutCapabilityCodec>().IsConfigured)
            return StatusCode(503, "Checkout access lifecycle is not configured.");

        var json = TempData["FinalBookingSubmission"]?.ToString();
        if (string.IsNullOrWhiteSpace(json))
        {
            TempData["ErrorMessage"] = "Your room hold expired. Please start your search again.";
            return RedirectToAction(nameof(Index));
        }

        CreateBookingSubmissionModel? submission;
        try { submission = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(json); }
        catch (JsonException) { submission = null; }
        if (submission == null) return BadRequest("Invalid booking details.");

        TempData.Keep("FinalBookingSubmission");

        var returnUrl = Url.Action(nameof(PaymentReturn), "Booking", new { id = submission.InventoryHoldId }, Request.Scheme);
        var notifyUrl = Url.Action("HandleCashfreeWebhook", "PaymentWebhook", null, Request.Scheme);
        if (string.IsNullOrWhiteSpace(returnUrl) || string.IsNullOrWhiteSpace(notifyUrl))
            return StatusCode(503, "Payment checkout could not be prepared.");

        ReservationPaymentIntent? intent;
        try
        {
            intent = await _reservationPayments.CreateCheckoutAsync(submission, returnUrl, notifyUrl);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Reservation checkout could not start for hold {HoldId}.", submission.InventoryHoldId);
            intent = null;
        }

        if (intent == null)
        {
            var savedIntent = await _db.ReservationPaymentIntents.AsNoTracking()
                .FirstOrDefaultAsync(i => i.InventoryHoldId == submission.InventoryHoldId);
            if (savedIntent != null && savedIntent.PropertyId == submission.PropertyId &&
                savedIntent.SubmissionJson == JsonSerializer.Serialize(submission) && GrantCheckoutAccess(savedIntent))
                return RedirectToAction(nameof(Pay), new { id = savedIntent.Id });
            TempData["ErrorMessage"] = "Online checkout could not start. No payment was requested. Please select your room again.";
            return RedirectToAction(nameof(Index), new { propertyId = submission.PropertyId });
        }

        if (!GrantCheckoutAccess(intent)) return StatusCode(503, "Checkout access is unavailable.");
        return RedirectToAction(nameof(Pay), new { id = intent.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Pay(string id)
    {
        var intent = await _db.ReservationPaymentIntents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id);
        if (intent == null) return NotFound();
        if (!HasCheckoutAccess(intent)) return NotFound("Checkout access is unavailable or expired.");
        if (intent.Status == ReservationPaymentIntent.Paid && intent.GuestBookingId.HasValue)
            return await CreatePaymentConfirmationRedirectAsync(intent);
        ViewBag.HoldExpired = !await _db.InventoryHolds.AsNoTracking().AnyAsync(h =>
            h.Id == intent.InventoryHoldId && h.Status == InventoryHold.Active && h.ExpiresAtUtc > DateTime.UtcNow);
        ViewBag.CashfreeMode = _reservationPayments?.CheckoutMode ?? "sandbox";
        ViewBag.PaymentReturned = false;
        return View(intent);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RetryPayment(string id)
    {
        if (_reservationPayments?.IsAvailable != true) return BadRequest();
        var intent = await _db.ReservationPaymentIntents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id && i.Status == ReservationPaymentIntent.Created);
        if (intent == null) return RedirectToAction(nameof(Pay), new { id });
        if (!HasCheckoutAccess(intent)) return NotFound("Checkout access is unavailable or expired.");
        CreateBookingSubmissionModel? submission;
        try { submission = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(intent.SubmissionJson); }
        catch (JsonException) { submission = null; }
        if (submission == null) return BadRequest();
        var returnUrl = Url.Action(nameof(PaymentReturn), "Booking", new { id = intent.InventoryHoldId }, Request.Scheme);
        var notifyUrl = Url.Action("HandleCashfreeWebhook", "PaymentWebhook", null, Request.Scheme);
        if (string.IsNullOrWhiteSpace(returnUrl) || string.IsNullOrWhiteSpace(notifyUrl))
            return StatusCode(503);
        await _reservationPayments.CreateCheckoutAsync(submission, returnUrl, notifyUrl);
        return RedirectToAction(nameof(Pay), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> PaymentReturn(string id)
    {
        var intent = await _db.ReservationPaymentIntents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.InventoryHoldId == id);
        if (intent == null) return NotFound();
        if (!HasCheckoutAccess(intent)) return NotFound("Checkout access is unavailable or expired.");
        if (intent.Status == ReservationPaymentIntent.Paid && intent.GuestBookingId.HasValue)
            return await CreatePaymentConfirmationRedirectAsync(intent);
        ViewBag.HoldExpired = !await _db.InventoryHolds.AsNoTracking().AnyAsync(h =>
            h.Id == intent.InventoryHoldId && h.Status == InventoryHold.Active && h.ExpiresAtUtc > DateTime.UtcNow);
        ViewBag.CashfreeMode = _reservationPayments?.CheckoutMode ?? "sandbox";
        ViewBag.PaymentReturned = true;
        return View(nameof(Pay), intent);
    }

    private bool HasCheckoutAccess(ReservationPaymentIntent intent) =>
        HttpContext.RequestServices.GetRequiredService<HotelCheckoutCapabilityCodec>().Allows(intent,
            Request.Cookies[HotelCheckoutCapabilityCodec.AccessCookie(intent.Id)],
            Request.Cookies[HotelCheckoutCapabilityCodec.SessionCookie]);

    private bool GrantCheckoutAccess(ReservationPaymentIntent intent)
    {
        var codec = HttpContext.RequestServices.GetRequiredService<HotelCheckoutCapabilityCodec>();
        var session = Request.Cookies[HotelCheckoutCapabilityCodec.SessionCookie];
        if (string.IsNullOrWhiteSpace(session))
            session = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        string token;
        try { token = codec.Issue(intent, session); }
        catch (InvalidOperationException) { return false; }
        var options = new CookieOptions { HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/Booking" };
        Response.Cookies.Append(HotelCheckoutCapabilityCodec.SessionCookie, session, options);
        Response.Cookies.Append(HotelCheckoutCapabilityCodec.AccessCookie(intent.Id), token, options);
        return true;
    }

    [HttpGet]
    public async Task<IActionResult> Confirmation(int id, string? token = null)
    {
        var parent = await _db.GuestBookings.AsNoTracking().Where(b => b.Id == id)
            .Select(b => new { b.Id, b.PropertyId }).FirstOrDefaultAsync();
        if (parent == null) return NotFound("Booking not found.");
        var property = await _db.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == parent.PropertyId);
        if (property == null) return NotFound();
        var doc = await FindConfirmationDocumentAsync(id, parent.PropertyId);
        var capabilities = HttpContext.RequestServices.GetRequiredService<HotelBookingCapabilityCodec>();
        var guestAuthorized = doc != null && (capabilities.Allows(token, doc, id) || capabilities.AllowsLegacy(token, doc));
        var staffAuthorized = false;
        if (!guestAuthorized && HotelAuthorizationRules.TryActor(User, out _))
            staffAuthorized = await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
                .HasAsync(User, HotelPermissions.ReservationsRead, HotelAuthorizationScope.Property(property.TenantId, property.Id));
        if (!guestAuthorized && !staffAuthorized) return NotFound("Booking not found or confirmation access expired.");
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        var booking = await _db.GuestBookings.Include(b => b.EnhancementSnapshots).FirstAsync(b => b.Id == id);
        var company = await _db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == booking.PropertyId);

        var quoteJson = await _db.InventoryHolds.AsNoTracking()
            .Where(h => h.GuestBookingId == booking.Id && h.Status == InventoryHold.Consumed)
            .OrderByDescending(h => h.CreatedAtUtc)
            .Select(h => h.QuoteSnapshotJson)
            .FirstOrDefaultAsync();
        BookingQuoteSnapshot? quote = null;
        if (!string.IsNullOrWhiteSpace(quoteJson))
        {
            try { quote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(quoteJson); }
            catch (JsonException) { }
        }

        var model = new BookingConfirmationViewModel
        {
            BookingId = booking.Id,
            BookingReference = $"SH-BK-{booking.Id:D5}",
            Status = booking.Status,
            PropertyName = company?.HotelName ?? property?.Name ?? "SharannOS Luxury Hotel",
            PropertyAddress = company?.Address ?? "",
            PropertyCity = company?.City ?? "India",
            PropertyPhone = company?.ContactNo ?? "+91 800-SHARANN",
            CheckInDate = booking.CheckInDate,
            CheckOutDate = booking.CheckOutDate,
            Nights = Math.Max(1, (booking.CheckOutDate.Date - booking.CheckInDate.Date).Days),
            Adults = booking.Adults,
            Children = booking.Children,
            RoomCategoryName = booking.RoomName,
            GuestName = booking.GuestName,
            MobileNo = booking.MobileNo,
            Email = booking.Email,
            SubTotal = booking.SubTotal,
            TaxAmount = booking.TaxAmount,
            EnhancementsTotal = booking.EnhancementsTotal,
            GrandTotal = booking.GrandTotal,
            PaymentGuaranteeType = booking.PaymentGuaranteeType,
            PaymentStatus = booking.PaymentStatus,
            CancellationTerms = quote?.CancellationTerms,
            ConfirmedEnhancements = booking.EnhancementSnapshots.Where(s => s.IsGuaranteed).ToList(),
            RequestedEnhancements = booking.EnhancementSnapshots.Where(s => !s.IsGuaranteed).ToList(),
            DocumentSecureToken = doc != null && capabilities.IsBookingDocument(doc, out _) ?
                (staffAuthorized ? capabilities.Issue(doc) : capabilities.ForGuestDocument(token, doc, id)) : null
        };

        return View(model);
    }

    private Task<Dotnetdashboard.Domain.Automation.DocumentArtifact?> FindConfirmationDocumentAsync(int bookingId, int propertyId) =>
        _db.DocumentArtifacts.Where(d => d.DocumentType == DocumentTypes.BookingConfirmation &&
            d.EntityName == nameof(GuestBooking) && d.EntityId == bookingId.ToString() && d.PropertyId == propertyId && !d.IsVoided)
            .OrderBy(d => d.Id).FirstOrDefaultAsync();

    private async Task<IActionResult> CreateConfirmationRedirectAsync(int bookingId, string? ownedHoldId)
    {
        // Callers supply only a hold from the protected FinalBookingSubmission, never a request ID alone.
        var propertyId = await _db.InventoryHolds.AsNoTracking().Where(h => h.Id == ownedHoldId &&
            h.Status == InventoryHold.Consumed && h.GuestBookingId == bookingId)
            .Select(h => (int?)h.PropertyId).FirstOrDefaultAsync();
        if (!propertyId.HasValue || !await _db.GuestBookings.AnyAsync(b => b.Id == bookingId && b.PropertyId == propertyId))
            return NotFound("Confirmation access could not be verified.");
        var document = await FindConfirmationDocumentAsync(bookingId, propertyId.Value);
        if (document == null) return StatusCode(503, "Booking saved; please contact the hotel for your confirmation link.");
        var token = HttpContext.RequestServices.GetRequiredService<HotelBookingCapabilityCodec>().Issue(document);
        return RedirectToAction(nameof(Confirmation), new { id = bookingId, token });
    }

    private async Task<IActionResult> CreatePaymentConfirmationRedirectAsync(ReservationPaymentIntent intent)
    {
        CreateBookingSubmissionModel? owned = null;
        if (TempData.Peek("FinalBookingSubmission") is string json)
        {
            try { owned = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(json); }
            catch (JsonException) { }
        }
        if (owned == null || owned.InventoryHoldId != intent.InventoryHoldId || !intent.GuestBookingId.HasValue)
            return NotFound("Please use your confirmation link or contact the hotel.");
        return await CreateConfirmationRedirectAsync(intent.GuestBookingId.Value, owned.InventoryHoldId);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id")]
    public async Task<IActionResult> ReissueConfirmation(int id)
    {
        var booking = await _db.GuestBookings.AsNoTracking().FirstAsync(b => b.Id == id);
        var document = await FindConfirmationDocumentAsync(id, booking.PropertyId);
        if (document == null) return NotFound("A live confirmation document is required.");
        RecordCapabilityAudit(id, "ConfirmationCapabilityReissued");
        await _db.SaveChangesAsync();
        var token = HttpContext.RequestServices.GetRequiredService<HotelBookingCapabilityCodec>().Issue(document);
        Response.Headers.CacheControl = "no-store";
        return Json(new { url = Url.Action(nameof(Confirmation), "Booking", new { id, token }), expiresInSeconds = (int)HotelBookingCapabilityCodec.Lifetime.TotalSeconds });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.ReservationsManage, HotelEndpointTarget.Booking, "id")]
    public async Task<IActionResult> RevokeConfirmation(int id)
    {
        var booking = await _db.GuestBookings.AsNoTracking().FirstAsync(b => b.Id == id);
        var documents = await _db.DocumentArtifacts.Where(d => d.DocumentType == DocumentTypes.BookingConfirmation &&
            d.EntityName == nameof(GuestBooking) && d.EntityId == id.ToString() && d.PropertyId == booking.PropertyId).ToListAsync();
        foreach (var document in documents) document.SecureToken = HotelBookingCapabilityCodec.NewNonce();
        RecordCapabilityAudit(id, "ConfirmationCapabilityRevoked");
        await _db.SaveChangesAsync();
        return Json(new { success = true });
    }

    private void RecordCapabilityAudit(int bookingId, string action)
    {
        HotelAuthorizationRules.TryActor(User, out var actor);
        _db.HotelAuditLogs.Add(new Dotnetdashboard.Domain.Operations.HotelAuditLog
        {
            EntityName = nameof(GuestBooking), EntityId = bookingId.ToString(), Action = action,
            Actor = actor, Timestamp = DateTime.UtcNow, Channel = "WebAdmin"
        });
    }

    private async Task<int> ResolvePropertyIdAsync(int? propertyId)
    {
        if (propertyId.HasValue && propertyId.Value > 0)
        {
            var exists = await _db.HotelProperties.AnyAsync(p => p.Id == propertyId.Value && p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active);
            if (exists) return propertyId.Value;
        }

        var defaultProp = await _db.HotelProperties
            .Where(p => p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active)
            .OrderBy(p => p.Id)
            .Select(p => p.Id)
            .FirstOrDefaultAsync();

        return defaultProp > 0 ? defaultProp : 1;
    }
}
