using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Application.Wellness;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Wellness;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,Spa,OrganizationAdmin,HotelManager")]
public class SpaController(
    ApplicationDbContext db,
    SpaService spaService,
    PropertyConfigurationService propertyConfig,
    ILogger<SpaController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    [HttpGet]
    [Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,Spa,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index([FromQuery] string? date, [FromQuery] string? tab)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var isEnabled = await propertyConfig.IsFeatureEnabledAsync(p => p.EnableSpaModule, propertyId);
        
        // If disabled, FrontDesk/Concierge must not receive operational access (Correction #2)
        if (!isEnabled && !User.IsInRole("Admin") && !User.IsInRole("Manager"))
        {
            return Forbid();
        }

        var bizDateRecord = await db.HotelBusinessDates
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.PropertyId == propertyId && b.IsOpen);
        var authoritativeBizDate = bizDateRecord?.CurrentBusinessDate.Date ?? DateTime.Today;

        DateTime targetDate = authoritativeBizDate;
        if (!string.IsNullOrWhiteSpace(date) && DateTime.TryParse(date, out var parsedDate))
        {
            targetDate = parsedDate.Date;
        }

        var model = new SpaDeskViewModel
        {
            IsSpaModuleEnabled = isEnabled,
            CanManageMasterData = User.IsInRole("Admin"),
            CanPerformTreatmentActions = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("Spa"),
            CanBook = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("FrontDesk") || User.IsInRole("Concierge") || User.IsInRole("Spa"),
            CanCancel = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("Concierge") || User.IsInRole("Spa"),
            SelectedDate = targetDate,
            ActiveTab = string.IsNullOrWhiteSpace(tab) ? "timeline" : tab.ToLowerInvariant()
        };

        if (TempData["ErrorMessage"] != null)
            model.ErrorMessage = TempData["ErrorMessage"]?.ToString();
        if (TempData["SuccessMessage"] != null)
            model.SuccessMessage = TempData["SuccessMessage"]?.ToString();

        // If module is disabled, return model with IsSpaModuleEnabled = false for Admin/Manager prompt
        if (!isEnabled)
        {
            return View(model);
        }

        // Query appointments for selected date
        var nextDate = targetDate.AddDays(1);
        var bookings = await db.SpaBookings
            .AsNoTracking()
            .Where(b => b.PropertyId == propertyId && b.ScheduledStartTime >= targetDate && b.ScheduledStartTime < nextDate)
            .OrderBy(b => b.ScheduledStartTime)
            .ToListAsync();

        model.Appointments = bookings.Select(b => new SpaBookingItemViewModel
        {
            Id = b.Id,
            CheckInId = b.CheckInId,
            RoomId = b.RoomId,
            RoomName = b.RoomName,
            GuestName = b.GuestName,
            MobileNo = b.MobileNo,
            ServiceItemId = b.ServiceItemId,
            ServiceName = b.ServiceName,
            TherapistId = b.TherapistId,
            TherapistName = b.TherapistName,
            TreatmentRoomId = b.TreatmentRoomId,
            TreatmentRoomName = b.TreatmentRoomName,
            ScheduledStartTime = b.ScheduledStartTime,
            DurationMinutes = b.DurationMinutes,
            BufferMinutes = b.BufferMinutes,
            ScheduledEndTime = b.ScheduledEndTime,
            Price = b.Price,
            TaxAmount = b.TaxAmount,
            TotalAmount = b.TotalAmount,
            Status = b.Status,
            IsBilledToFolio = b.IsBilledToFolio,
            FolioItemId = b.FolioItemId,
            Notes = b.Notes,
            CreatedAt = b.CreatedAt,
            CompletedAt = b.CompletedAt,
            HandledBy = b.HandledBy
        }).ToList();

        // Query active therapists & treatment rooms
        var therapists = await db.SpaTherapists
            .AsNoTracking()
            .Where(t => t.PropertyId == propertyId && t.IsActive)
            .OrderBy(t => t.Name)
            .ToListAsync();

        var treatmentRooms = await db.SpaTreatmentRooms
            .AsNoTracking()
            .Where(r => r.PropertyId == propertyId && r.Status == "Active")
            .OrderBy(r => r.RoomName)
            .ToListAsync();

        // Authoritative posted folio items for the date (Correction #12)
        var postedSpaItems = await db.FolioItems
            .AsNoTracking()
            .Where(i => !i.IsVoided &&
                        (i.Type == FolioItemType.Spa || i.SourceType == "Spa") &&
                        i.PostedAt.Date == targetDate.Date &&
                        db.Folios.Any(f => f.Id == i.FolioId &&
                            db.CheckIns.Any(c => c.Id == f.CheckInId && c.PropertyId == propertyId)))
            .Select(i => i.NetAmount)
            .ToListAsync();
        var postedSpaCharges = postedSpaItems.Sum();

        // Populate Pulse metrics
        model.Pulse = new SpaWellnessPulse
        {
            AppointmentsToday = bookings.Count,
            InService = bookings.Count(b => b.Status == "InService"),
            CompletedToday = bookings.Count(b => b.Status == "Completed"),
            Upcoming = bookings.Count(b => b.Status == "Confirmed" || b.Status == "Requested"),
            ActiveTherapists = therapists.Count,
            ActiveTreatmentRooms = treatmentRooms.Count,
            SpaChargesPosted = postedSpaCharges
        };

        // Populate Active In-House Stays using authoritative definition (Correction #13)
        var departedStayIds = db.StayDepartures.Select(d => d.CheckInId);
        var activeStays = await db.CheckIns
            .AsNoTracking()
            .Where(c => c.PropertyId == propertyId && !departedStayIds.Contains(c.Id))
            .OrderBy(c => c.RoomId)
            .ToListAsync();

        var roomIds = activeStays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await db.Room
            .AsNoTracking()
            .Where(r => r.PropertyId == propertyId && roomIds.Contains(r.ID))
            .ToDictionaryAsync(r => r.ID, r => r.Name);

        model.InHouseStays = activeStays.Select(s => new InHouseStayPickerItem
        {
            CheckInId = s.Id,
            RoomId = s.RoomId,
            RoomName = rooms.TryGetValue(s.RoomId, out var rn) ? rn : $"Room {s.RoomId}",
            GuestName = s.GuestName,
            MobileNo = s.MobileNo
        }).ToList();

        var openSpaTasks = await db.OperationalAttentionItems.AsNoTracking()
            .Where(i => i.PropertyId == propertyId && i.Department == "Wellness" &&
                i.Status == OperationalAttentionStatus.Open && i.IdempotencyKey.StartsWith("BK"))
            .Select(i => i.Id)
            .ToListAsync();
        var taskIds = openSpaTasks.Select(id => id.ToString()).ToHashSet();
        var spaRequests = await db.BookingEnhancementSnapshots.AsNoTracking()
            .Include(s => s.GuestBooking)
            .Where(s => s.GuestBooking != null && s.GuestBooking.PropertyId == propertyId &&
                s.OperationalHandoffType == BookingEnhancementHandoffType.Spa &&
                s.HandoffStatus == "Dispatched")
            .ToListAsync();
        var pendingRequests = spaRequests
            .Where(s => s.GuestBooking != null &&
                (s.GuestBooking.Status is "Confirmed" or "Checked in") &&
                s.HandoffEntityId != null && taskIds.Contains(s.HandoffEntityId))
            .OrderBy(s => s.GuestBooking!.CheckInDate)
            .Take(30)
            .ToList();
        var requestBookingIds = pendingRequests.Select(s => s.GuestBookingId).ToList();
        var requestFolios = await db.Folios.AsNoTracking()
            .Where(f => f.BookingId.HasValue && requestBookingIds.Contains(f.BookingId.Value))
            .ToListAsync();
        model.BookingRequests = pendingRequests.Select(s => new SpaRequestItemViewModel
        {
            SnapshotId = s.Id,
            CheckInId = requestFolios.FirstOrDefault(f => f.BookingId == s.GuestBookingId)?.CheckInId,
            GuestName = s.GuestBooking!.GuestName,
            Treatment = s.DisplayName,
            GuestNotes = s.GuestNotes,
            ArrivalDate = s.GuestBooking.CheckInDate
        }).ToList();

        // Populate Service Catalogue with authoritative pricing from SpaService (Correction #3)
        var services = await db.SpaServiceItems
            .AsNoTracking()
            .Where(s => s.PropertyId == propertyId && s.IsActive)
            .OrderBy(s => s.Category)
            .ThenBy(s => s.Name)
            .ToListAsync();

        if (services.Count == 0)
        {
            services = await spaService.GetCatalogServicesAsync(propertyId);
        }

        model.ServiceCatalogue = services.Select(s =>
        {
            var pricing = SpaService.CalculatePricing(s.Price);
            return new SpaServiceItemPicker
            {
                Id = s.Id,
                Name = s.Name,
                Category = s.Category,
                DurationMinutes = s.DurationMinutes,
                BufferMinutes = s.BufferMinutes,
                BasePrice = pricing.BasePrice,
                TaxAmount = pricing.TaxAmount,
                TotalAmount = pricing.TotalAmount,
                RequiresTreatmentRoom = s.RequiresTreatmentRoom,
                IsActive = s.IsActive
            };
        }).ToList();

        // Populate Therapists list
        model.Therapists = therapists.Select(t => new SpaTherapistPicker
        {
            Id = t.Id,
            Name = t.Name,
            Specialization = t.Specialization,
            IsActive = t.IsActive,
            TodayAppointmentsCount = bookings.Count(b => b.TherapistId == t.Id)
        }).ToList();

        // Populate Treatment Rooms list
        model.TreatmentRooms = treatmentRooms.Select(r => new SpaTreatmentRoomPicker
        {
            Id = r.Id,
            RoomName = r.RoomName,
            Capacity = r.Capacity,
            Status = r.Status,
            TodayAppointmentsCount = bookings.Count(b => b.TreatmentRoomId == r.Id)
        }).ToList();

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,Spa,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Book([FromForm] SpaBookingInputModel input)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var isEnabled = await propertyConfig.IsFeatureEnabledAsync(p => p.EnableSpaModule, propertyId);
        if (!isEnabled)
        {
            TempData["ErrorMessage"] = "Spa module is disabled for this property.";
            return RedirectToAction(nameof(Index));
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please provide all required appointment fields.";
            return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
        }

        // Parse Start Time
        if (!TimeSpan.TryParse(input.StartTime, out var startTimeSpan))
        {
            TempData["ErrorMessage"] = "Invalid appointment start time format.";
            return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
        }

        var scheduledStart = input.AppointmentDate.Date.Add(startTimeSpan);

        var booking = new SpaBooking
        {
            ScheduledStartTime = scheduledStart,
            ServiceItemId = input.ServiceItemId,
            TherapistId = input.TherapistId > 0 ? input.TherapistId : null,
            TreatmentRoomId = input.TreatmentRoomId > 0 ? input.TreatmentRoomId : null,
            Notes = input.Notes?.Trim() ?? string.Empty
        };

        BookingEnhancementSnapshot? requestSnapshot = null;
        if (input.EnhancementSnapshotId.HasValue)
        {
            requestSnapshot = await db.BookingEnhancementSnapshots
                .Include(s => s.GuestBooking)
                .FirstOrDefaultAsync(s => s.Id == input.EnhancementSnapshotId.Value &&
                    s.GuestBooking != null && s.GuestBooking.PropertyId == propertyId &&
                    s.OperationalHandoffType == BookingEnhancementHandoffType.Spa &&
                    s.HandoffStatus == "Dispatched");
            if (requestSnapshot == null ||
                requestSnapshot.GuestBooking!.Status is not ("Confirmed" or "Checked in") ||
                string.IsNullOrWhiteSpace(requestSnapshot.HandoffIdempotencyKey) ||
                !await db.OperationalAttentionItems.AnyAsync(i =>
                    i.PropertyId == propertyId && i.IdempotencyKey == requestSnapshot.HandoffIdempotencyKey &&
                    i.Status == OperationalAttentionStatus.Open) ||
                !input.CheckInId.HasValue ||
                !await db.Folios.AnyAsync(f => f.BookingId == requestSnapshot.GuestBookingId &&
                    f.CheckInId == input.CheckInId.Value))
            {
                TempData["ErrorMessage"] = "This booking request is no longer available for scheduling.";
                return RedirectToAction(nameof(Index));
            }
            booking.IdempotencyKey = requestSnapshot.HandoffIdempotencyKey;
        }

        if (string.Equals(input.GuestType, "InHouse", StringComparison.OrdinalIgnoreCase))
        {
            if (!input.CheckInId.HasValue || input.CheckInId.Value <= 0)
            {
                TempData["ErrorMessage"] = "Please select an active in-house guest stay.";
                return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
            }

            var stay = await db.CheckIns
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == input.CheckInId.Value &&
                                          c.PropertyId == propertyId &&
                                          !db.StayDepartures.Any(d => d.CheckInId == c.Id));

            if (stay == null)
            {
                TempData["ErrorMessage"] = "Selected in-house stay is invalid or has already departed.";
                return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
            }

            if (requestSnapshot != null &&
                (input.AppointmentDate.Date < stay.CheckInDate.Date ||
                 input.AppointmentDate.Date >= stay.CheckOutDate.Date))
            {
                TempData["ErrorMessage"] = "Choose a treatment date during this guest's stay.";
                return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
            }

            booking.CheckInId = stay.Id;
            booking.RoomId = stay.RoomId;
            var room = await db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
            booking.RoomName = room?.Name ?? $"Room {stay.RoomId}";
            booking.GuestName = stay.GuestName;
            booking.MobileNo = stay.MobileNo;
        }
        else
        {
            // Walk-in booking (Correction #7)
            if (string.IsNullOrWhiteSpace(input.GuestName))
            {
                TempData["ErrorMessage"] = "Guest name is required for walk-in booking.";
                return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
            }

            booking.CheckInId = null;
            booking.RoomId = null;
            booking.RoomName = string.Empty;
            booking.GuestName = input.GuestName.Trim();
            booking.MobileNo = input.MobileNo?.Trim() ?? string.Empty;
        }

        booking.PropertyId = propertyId;
        var actor = User.Identity?.Name ?? "Staff";
        var (error, createdBooking) = await spaService.BookTreatmentAsync(booking, actor, propertyId);

        if (!string.IsNullOrWhiteSpace(error))
        {
            TempData["ErrorMessage"] = error;
            return RedirectToAction(nameof(Index), new { date = input.AppointmentDate.ToString("yyyy-MM-dd") });
        }

        if (requestSnapshot != null)
        {
            var task = await db.OperationalAttentionItems.FirstOrDefaultAsync(i =>
                i.PropertyId == propertyId && i.IdempotencyKey == requestSnapshot.HandoffIdempotencyKey);
            if (task == null || task.Status != OperationalAttentionStatus.Open)
            {
                await spaService.UpdateBookingStatusAsync(createdBooking!.Id, "Cancelled", actor, propertyId);
                TempData["ErrorMessage"] = "The reservation changed while scheduling. The new appointment was cancelled.";
                return RedirectToAction(nameof(Index));
            }
            requestSnapshot.HandoffEntityId = createdBooking!.Id.ToString();
            task.Status = OperationalAttentionStatus.Resolved;
            task.ResolvedAt = DateTime.UtcNow;
            task.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        TempData["SuccessMessage"] = $"Appointment #{createdBooking!.Id} successfully scheduled for {createdBooking.GuestName} ({createdBooking.ServiceName}) at {createdBooking.ScheduledStartTime:HH:mm}.";
        return RedirectToAction(nameof(Index), new { date = createdBooking.ScheduledStartTime.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,Spa,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> StartTreatment([FromForm] int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var booking = await db.SpaBookings.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);
        if (booking == null)
        {
            TempData["ErrorMessage"] = "Spa appointment not found.";
            return RedirectToAction(nameof(Index));
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await spaService.UpdateBookingStatusAsync(id, "InService", actor, propertyId);

        if (!string.IsNullOrWhiteSpace(err))
            TempData["ErrorMessage"] = err;
        else
            TempData["SuccessMessage"] = $"Treatment started for {booking.GuestName} (Status: In Service).";

        return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,Spa,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CompleteTreatment([FromForm] int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var booking = await db.SpaBookings.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);
        if (booking == null)
        {
            TempData["ErrorMessage"] = "Spa appointment not found.";
            return RedirectToAction(nameof(Index));
        }

        var actor = User.Identity?.Name ?? "Staff";
        var (error, folioResult) = await spaService.CompleteBookingAsync(id, actor, propertyId);

        if (!string.IsNullOrWhiteSpace(error))
        {
            TempData["ErrorMessage"] = error;
        }
        else
        {
            if (folioResult != null && folioResult.Success)
            {
                logger.LogInformation("Spa booking #{Id} completed and billed to folio #{FolioId} (amount: {Amount})", id, folioResult.FolioId, folioResult.AmountCharged);
                TempData["SuccessMessage"] = $"Treatment completed! ₹{folioResult.AmountCharged:N2} posted to Guest Folio #{folioResult.FolioId} (Folio Item #{folioResult.FolioItemId}).";
            }
            else
            {
                logger.LogInformation("Spa booking #{Id} completed (walk-in, settlement deferred)", id);
                TempData["SuccessMessage"] = $"Treatment completed for {booking.GuestName}. Walk-In settlement at desk (Settlement lifecycle deferred).";
            }
        }

        return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,Concierge,Spa,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CancelOrNoShow([FromForm] int id, [FromForm] string targetStatus)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var booking = await db.SpaBookings.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);
        if (booking == null)
        {
            TempData["ErrorMessage"] = "Spa appointment not found.";
            return RedirectToAction(nameof(Index));
        }

        var cleanTarget = targetStatus?.Trim() ?? string.Empty;
        if (cleanTarget != "Cancelled" && cleanTarget != "NoShow")
        {
            TempData["ErrorMessage"] = "Invalid target status.";
            return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await spaService.UpdateBookingStatusAsync(id, cleanTarget, actor, propertyId);

        if (!string.IsNullOrWhiteSpace(err))
            TempData["ErrorMessage"] = err;
        else
            TempData["SuccessMessage"] = $"Appointment #{id} marked as {cleanTarget}.";

        return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> RecoverFolioPosting([FromForm] int id)
    {
        // Recovery-only action for unbilled completed in-house appointments (Correction #6)
        var propertyId = await GetCurrentPropertyIdAsync();
        var booking = await db.SpaBookings.FirstOrDefaultAsync(b => b.Id == id && b.PropertyId == propertyId);
        if (booking == null)
        {
            TempData["ErrorMessage"] = "Spa appointment not found.";
            return RedirectToAction(nameof(Index));
        }

        if (!booking.CheckInId.HasValue || booking.CheckInId.Value <= 0)
        {
            TempData["ErrorMessage"] = "Walk-in appointments cannot be posted to a room folio.";
            return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var folioResult = await spaService.BillToRoomFolioAsync(id, actor, propertyId);

        if (!folioResult.Success)
            TempData["ErrorMessage"] = $"Folio recovery failed: {folioResult.ErrorMessage}";
        else
            TempData["SuccessMessage"] = $"Folio recovery successful! ₹{folioResult.AmountCharged:N2} posted to Folio #{folioResult.FolioId}.";

        return RedirectToAction(nameof(Index), new { date = booking.ScheduledStartTime.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> SaveTreatment([FromForm] SpaServiceItem item)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        item.PropertyId = propertyId;
        var actor = User.Identity?.Name ?? "Admin";

        await spaService.SaveServiceItemAsync(item, actor);
        TempData["SuccessMessage"] = $"Spa treatment '{item.Name}' saved successfully.";
        return RedirectToAction(nameof(Index), new { tab = "catalogue" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ToggleTreatment([FromForm] int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Admin";

        var ok = await spaService.ToggleServiceItemAsync(id, propertyId, actor);
        if (!ok)
        {
            TempData["ErrorMessage"] = "Treatment service item not found.";
        }
        else
        {
            TempData["SuccessMessage"] = "Treatment service status updated.";
        }

        return RedirectToAction(nameof(Index), new { tab = "catalogue" });
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null) throw new HotelScopeUnavailableException();
        var context = await tenantContext.GetCurrentAsync();
        return context.PropertyId;
    }
}
