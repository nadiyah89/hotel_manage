using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Application.Transport;
using Dotnetdashboard.Application.Valet;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.ViewModels.Mobility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,Transport,Valet,OrganizationAdmin,HotelManager")]
public class TransportController(
    ApplicationDbContext db,
    TransportService transportService,
    ValetParkingService valetService,
    PropertyConfigurationService configService,
    ILogger<TransportController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    private readonly ILogger<TransportController> _logger = logger;

    public override async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context,
        Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
    {
        var action = context.ActionDescriptor.RouteValues["action"] ?? "";
        var valet = Dotnetdashboard.Domain.Security.HotelRoleAccess.CanAccessMobility(User, true);
        var transport = Dotnetdashboard.Domain.Security.HotelRoleAccess.CanAccessMobility(User, false);
        if ((action.Contains("Valet") && !valet) ||
            ((action.Contains("Transport") || action == "AssignDriver") && !transport))
        {
            context.Result = Forbid();
            return;
        }
        await next();
    }

    // =========================================================================
    // 1. UNIFIED MOBILITY & VALET COMMAND DESK (/Transport/Index)
    // =========================================================================
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? tab = null, string? search = null)
    {
        tab = tab?.Trim().ToLowerInvariant();
        var canValet = Dotnetdashboard.Domain.Security.HotelRoleAccess.CanAccessMobility(User, true);
        var canTransport = Dotnetdashboard.Domain.Security.HotelRoleAccess.CanAccessMobility(User, false);
        if (string.IsNullOrWhiteSpace(tab) && canValet != canTransport) tab = canValet ? "valet" : "transport";
        if ((tab == "valet" && !canValet) || (tab == "transport" && !canTransport)) return Forbid();
        var propertyId = await GetCurrentPropertyIdAsync();
        var tenantId = await GetCurrentTenantIdAsync();
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        var now = DateTime.UtcNow;
        var todayStart = now.Date;
        var todayEnd = todayStart.AddDays(1);

        var isAdminOrManager = User.IsInRole("Admin") || User.IsInRole("Manager");
        var canBillFolio = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("FrontDesk");
        var userRole = User.IsInRole("Admin") ? "Admin" :
                       User.IsInRole("Manager") ? "Manager" :
                       User.IsInRole("Concierge") ? "Concierge" :
                       User.IsInRole("FrontDesk") ? "FrontDesk" : "Staff";

        // Determine active tab dynamically respecting enabled modules
        string resolvedTab;
        if (!string.IsNullOrWhiteSpace(tab))
        {
            resolvedTab = tab.Trim().ToLowerInvariant();
        }
        else if (settings.EnableValetParking)
        {
            resolvedTab = "valet";
        }
        else if (settings.EnableTransportService)
        {
            resolvedTab = "transport";
        }
        else
        {
            resolvedTab = "history";
        }

        // --- AUTHORITATIVE KPI PULSE METRICS (Database-Backed) ---
        var activeValetParked = await db.ValetParkingRecords
            .CountAsync(v => v.Status == "Parked" && ((v.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == v.CheckInId.Value && s.PropertyId == propertyId)) || (v.RoomId.HasValue && db.Room.Any(r => r.ID == v.RoomId.Value && r.PropertyId == propertyId))));

        var retrievalRequests = await db.ValetParkingRecords
            .CountAsync(v => (v.Status == "RetrievalRequested" || v.Status == "Requested") && ((v.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == v.CheckInId.Value && s.PropertyId == propertyId)) || (v.RoomId.HasValue && db.Room.Any(r => r.ID == v.RoomId.Value && r.PropertyId == propertyId))));

        var todayAirportTransports = await db.TransportBookings
            .CountAsync(t => t.ScheduledDateTime >= todayStart && t.ScheduledDateTime < todayEnd && t.Status != "Cancelled" &&
                (t.PropertyId == propertyId || (!t.PropertyId.HasValue &&
                ((t.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == t.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (t.RoomId.HasValue && db.Room.Any(r => r.ID == t.RoomId.Value && r.PropertyId == propertyId))))));

        var dispatchedChauffeurs = await db.TransportBookings
            .CountAsync(t => (t.Status == "Dispatched" || t.Status == "InProgress") &&
                (t.PropertyId == propertyId || (!t.PropertyId.HasValue &&
                ((t.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == t.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (t.RoomId.HasValue && db.Room.Any(r => r.ID == t.RoomId.Value && r.PropertyId == propertyId))))));

        var occupiedValetBays = await db.ValetParkingRecords
            .Where(v => v.Status != "ReturnedToGuest" && !string.IsNullOrEmpty(v.ParkingBay) && ((v.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == v.CheckInId.Value && s.PropertyId == propertyId)) || (v.RoomId.HasValue && db.Room.Any(r => r.ID == v.RoomId.Value && r.PropertyId == propertyId))))
            .Select(v => v.ParkingBay)
            .Distinct()
            .CountAsync();

        var valetRevenueToday = (await db.FolioItems
            .Where(f => !f.IsVoided && f.Type == FolioItemType.Valet && f.PostedAt >= todayStart && f.PostedAt < todayEnd &&
                        db.Folios.Any(fol => fol.Id == f.FolioId && db.CheckIns.Any(s => s.Id == fol.CheckInId && s.PropertyId == propertyId)))
            .Select(f => f.NetAmount)
            .ToListAsync()).Sum();

        // --- ACTIVE VALET RECORDS ---
        var rawActiveValet = await valetService.GetActiveValetRecordsAsync(propertyId);
        if (!settings.EnableValetParking && rawActiveValet.Count > 0 && string.IsNullOrWhiteSpace(tab))
            resolvedTab = "valet";
        if (!settings.EnableValetParking && rawActiveValet.Count == 0 && resolvedTab == "valet")
            resolvedTab = settings.EnableTransportService ? "transport" : "history";
        var valetReservations = settings.EnableValetParking
            ? await db.OperationalAttentionItems.AsNoTracking()
                .Where(i => i.PropertyId == propertyId && i.Department == "Valet" &&
                    i.Status == OperationalAttentionStatus.Open && i.IdempotencyKey.StartsWith("BK"))
                .OrderBy(i => i.DueAt)
                .Take(30)
                .ToListAsync()
            : [];
        var activeValetVms = rawActiveValet.Select(v => new ValetRecordItemViewModel
        {
            Id = v.Id,
            CheckInId = v.CheckInId,
            RoomId = v.RoomId,
            RoomName = v.RoomName,
            GuestName = v.GuestName,
            MobileNo = v.MobileNo,
            VehicleNumber = v.VehicleNumber,
            VehicleMakeModel = v.VehicleMakeModel,
            TicketNumber = v.TicketNumber,
            ParkingBay = v.ParkingBay,
            ReceivedTime = v.ReceivedTime,
            RequestedRetrievalTime = v.RequestedRetrievalTime,
            DeliveredTime = v.DeliveredTime,
            AssignedValet = v.AssignedValet,
            KeyStatus = v.KeyStatus,
            Status = v.Status,
            FeeAmount = v.FeeAmount,
            IsBilledToFolio = v.IsBilledToFolio,
            FolioItemId = v.FolioItemId,
            Notes = v.Notes,
            CreatedAt = v.CreatedAt
        }).ToList();

        // --- ACTIVE TRANSPORT BOOKINGS ---
        var rawTransports = await transportService.GetUpcomingTransportsAsync(propertyId);
        var transportIds = rawTransports.Select(t => t.Id.ToString()).ToList();
        var billedTransportItems = await db.FolioItems
            .Where(f => !f.IsVoided && f.SourceType == "Transport" && transportIds.Contains(f.SourceId))
            .ToDictionaryAsync(f => f.SourceId, f => f.Id);

        var activeTransportVms = rawTransports.Select(t => new TransportBookingItemViewModel
        {
            Id = t.Id,
            CheckInId = t.CheckInId,
            RoomId = t.RoomId,
            RoomName = t.RoomName,
            GuestName = t.GuestName,
            ContactNumber = t.ContactNumber,
            BookingType = t.BookingType,
            PickupLocation = t.PickupLocation,
            DropLocation = t.DropLocation,
            ScheduledDateTime = t.ScheduledDateTime,
            PassengerCount = t.PassengerCount,
            FlightOrTrainNumber = t.FlightOrTrainNumber,
            VehicleType = t.VehicleType,
            VehicleNumber = t.VehicleNumber,
            DriverName = t.DriverName,
            DriverContact = t.DriverContact,
            EstimatedAmount = t.EstimatedAmount,
            Status = t.Status,
            Notes = t.Notes,
            CreatedAt = t.CreatedAt,
            CompletedAt = t.CompletedAt,
            CreatedBy = t.CreatedBy,
            IsBilledToFolio = billedTransportItems.ContainsKey(t.Id.ToString()),
            FolioItemId = billedTransportItems.TryGetValue(t.Id.ToString(), out var fId) ? fId : null
        }).ToList();

        // --- HISTORICAL & SEARCH RECORDS ---
        var rawHistValet = await valetService.GetHistoricalValetRecordsAsync(search, 30, propertyId);
        var historicalValetVms = rawHistValet.Select(v => new ValetRecordItemViewModel
        {
            Id = v.Id,
            CheckInId = v.CheckInId,
            RoomId = v.RoomId,
            RoomName = v.RoomName,
            GuestName = v.GuestName,
            MobileNo = v.MobileNo,
            VehicleNumber = v.VehicleNumber,
            VehicleMakeModel = v.VehicleMakeModel,
            TicketNumber = v.TicketNumber,
            ParkingBay = v.ParkingBay,
            ReceivedTime = v.ReceivedTime,
            RequestedRetrievalTime = v.RequestedRetrievalTime,
            DeliveredTime = v.DeliveredTime,
            AssignedValet = v.AssignedValet,
            KeyStatus = v.KeyStatus,
            Status = v.Status,
            FeeAmount = v.FeeAmount,
            IsBilledToFolio = v.IsBilledToFolio,
            FolioItemId = v.FolioItemId,
            Notes = v.Notes,
            CreatedAt = v.CreatedAt
        }).ToList();

        var rawHistTransport = await transportService.GetHistoricalTransportsAsync(search, 30, propertyId);
        var histTransportIds = rawHistTransport.Select(t => t.Id.ToString()).ToList();
        var histBilledItems = await db.FolioItems
            .Where(f => !f.IsVoided && f.SourceType == "Transport" && histTransportIds.Contains(f.SourceId))
            .ToDictionaryAsync(f => f.SourceId, f => f.Id);

        var historicalTransportVms = rawHistTransport.Select(t => new TransportBookingItemViewModel
        {
            Id = t.Id,
            CheckInId = t.CheckInId,
            RoomId = t.RoomId,
            RoomName = t.RoomName,
            GuestName = t.GuestName,
            ContactNumber = t.ContactNumber,
            BookingType = t.BookingType,
            PickupLocation = t.PickupLocation,
            DropLocation = t.DropLocation,
            ScheduledDateTime = t.ScheduledDateTime,
            PassengerCount = t.PassengerCount,
            FlightOrTrainNumber = t.FlightOrTrainNumber,
            VehicleType = t.VehicleType,
            VehicleNumber = t.VehicleNumber,
            DriverName = t.DriverName,
            DriverContact = t.DriverContact,
            EstimatedAmount = t.EstimatedAmount,
            Status = t.Status,
            Notes = t.Notes,
            CreatedAt = t.CreatedAt,
            CompletedAt = t.CompletedAt,
            CreatedBy = t.CreatedBy,
            IsBilledToFolio = histBilledItems.ContainsKey(t.Id.ToString()),
            FolioItemId = histBilledItems.TryGetValue(t.Id.ToString(), out var hfId) ? hfId : null
        }).ToList();

        // Active Stays for intake modals
        var activeStays = await (
            from c in db.CheckIns
            join r in db.Room on c.RoomId equals r.ID into rooms
            from r in rooms.DefaultIfEmpty()
            where c.PropertyId == propertyId && c.CheckOutDate >= todayStart
            orderby c.CheckInDate descending
            select new ActiveStayOptionViewModel
            {
                CheckInId = c.Id,
                RoomId = c.RoomId,
                RoomName = r != null ? r.Name : $"Room #{c.RoomId}",
                GuestName = c.GuestName,
                ContactNumber = c.MobileNo,
                CheckInDate = c.CheckInDate,
                CheckOutDate = c.CheckOutDate
            }
        ).Take(50).ToListAsync();

        var vm = new MobilityDashboardViewModel
        {
            Settings = settings,
            ActiveTab = resolvedTab,
            ActiveValetParkedCount = activeValetParked,
            RetrievalRequestsCount = retrievalRequests,
            TodayAirportTransportsCount = todayAirportTransports,
            DispatchedChauffeursCount = dispatchedChauffeurs,
            OccupiedValetBaysCount = occupiedValetBays,
            ValetRevenueToday = valetRevenueToday,

            ActiveValetRecords = activeValetVms,
            ValetReservations = valetReservations,
            ActiveTransports = activeTransportVms,
            HistoricalValetRecords = historicalValetVms,
            HistoricalTransports = historicalTransportVms,
            SearchQuery = search,

            ActiveStays = activeStays,
            IsAdminOrManager = isAdminOrManager,
            CanBillFolio = canBillFolio,
            CurrentUserRole = userRole
        };

        ViewBag.CanAccessValet = canValet;
        ViewBag.CanAccessTransport = canTransport;
        if (!canValet)
        {
            vm.ActiveValetRecords.Clear(); vm.HistoricalValetRecords.Clear(); vm.ValetReservations.Clear();
            vm.ActiveValetParkedCount = 0; vm.RetrievalRequestsCount = 0; vm.OccupiedValetBaysCount = 0; vm.ValetRevenueToday = 0;
        }
        if (!canTransport)
        {
            vm.ActiveTransports.Clear(); vm.HistoricalTransports.Clear();
            vm.TodayAirportTransportsCount = 0; vm.DispatchedChauffeursCount = 0;
        }
        return View(vm);
    }

    // =========================================================================
    // 2. VALET PARKING OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> IntakeValet(ValetIntakeInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableValetParking)
        {
            TempData["ErrorMessage"] = "Valet Parking module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "valet" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Guest name and vehicle plate number are required.";
            return RedirectToAction(nameof(Index), new { tab = "valet" });
        }

        var actor = User.Identity?.Name ?? "ValetStaff";
        var record = new ValetParkingRecord
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            MobileNo = input.MobileNo?.Trim() ?? string.Empty,
            VehicleNumber = input.VehicleNumber.Trim().ToUpperInvariant(),
            VehicleMakeModel = input.VehicleMakeModel?.Trim() ?? string.Empty,
            ParkingBay = input.ParkingBay?.Trim().ToUpperInvariant() ?? "BAY-01",
            FeeAmount = input.FeeAmount >= 0 ? input.FeeAmount : 0m,
            Notes = input.Notes?.Trim() ?? string.Empty
        };

        var (err, created) = await valetService.IntakeVehicleAsync(record, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Vehicle intake complete. Ticket {created!.TicketNumber} assigned to Bay {created.ParkingBay}.";
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> RequestValetRetrieval(int id)
    {
        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await valetService.RequestRetrievalAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Retrieval requested for vehicle #{id}. Key assigned to driver.";
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> MarkValetInTransit(int id)
    {
        var actor = User.Identity?.Name ?? "ValetStaff";
        var err = await valetService.MarkInTransitAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Vehicle #{id} is now In Transit to porch.";
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> DeliverValetToPorch(int id)
    {
        var actor = User.Identity?.Name ?? "ValetStaff";
        var err = await valetService.MarkDeliveredToPorchAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Vehicle #{id} delivered to entrance porch. Key ready for guest.";
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ReturnValetToGuest(int id)
    {
        var actor = User.Identity?.Name ?? "ValetStaff";
        var err = await valetService.MarkReturnedToGuestAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Vehicle #{id} returned to guest. Valet custody closed.";
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> BillValetToFolio(int id)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableFolioLedger)
        {
            TempData["ErrorMessage"] = "Folio Ledger module is disabled.";
            return RedirectToAction(nameof(Index), new { tab = "valet" });
        }

        var actor = User.Identity?.Name ?? "FrontDesk";
        var result = await valetService.BillFeeToRoomFolioAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "Unable to post valet charge to guest folio.";
        }
        else
        {
            var msg = result.ErrorMessage ?? (result.AlreadyPosted
                ? $"Valet charge #{result.FolioItemId} was already posted to folio (idempotent)."
                : $"Valet charge of {result.AmountCharged:C} posted to folio #{result.FolioId}. Ledger Item #{result.FolioItemId}.");
            TempData["SuccessMessage"] = msg;
        }

        return RedirectToAction(nameof(Index), new { tab = "valet" });
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ValetTicketCard(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var record = await db.ValetParkingRecords.FirstOrDefaultAsync(v => v.Id == id &&
            ((v.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == v.CheckInId.Value && s.PropertyId == propertyId)) ||
             (v.RoomId.HasValue && db.Room.Any(r => r.ID == v.RoomId.Value && r.PropertyId == propertyId))));
        if (record == null) return NotFound("Valet parking record not found.");
        return View(record);
    }

    // =========================================================================
    // 3. TRANSPORT & TRANSFERS OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> BookTransport(TransportBookingInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService)
        {
            TempData["ErrorMessage"] = "Transport Service module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill all required transport booking fields.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "Concierge";
        var booking = new TransportBooking
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            ContactNumber = input.ContactNumber?.Trim() ?? string.Empty,
            BookingType = input.BookingType.Trim(),
            PickupLocation = input.PickupLocation.Trim(),
            DropLocation = input.DropLocation.Trim(),
            ScheduledDateTime = input.ScheduledDateTime,
            PassengerCount = input.PassengerCount,
            FlightOrTrainNumber = input.FlightOrTrainNumber?.Trim() ?? string.Empty,
            VehicleType = input.VehicleType?.Trim() ?? "LuxurySedan",
            EstimatedAmount = input.EstimatedAmount >= 0 ? input.EstimatedAmount : 0m,
            Notes = input.Notes?.Trim() ?? string.Empty,
            CreatedBy = actor
        };

        try
        {
            var created = await transportService.BookTransportAsync(booking, await GetCurrentPropertyIdAsync());
            TempData["SuccessMessage"] = $"Transport booking #{created.Id} ({created.BookingType}) scheduled for {created.GuestName} at {created.ScheduledDateTime:yyyy-MM-dd HH:mm}.";
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> AssignDriver(AssignDriverInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService)
        {
            TempData["ErrorMessage"] = "Transport Service module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Driver name and vehicle plate number are required.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await transportService.AssignDriverAsync(
            input.BookingId,
            input.DriverName,
            input.DriverContact ?? string.Empty,
            input.VehicleNumber,
            actor);

        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Transport #{input.BookingId} dispatched: {input.DriverName} ({input.VehicleNumber}).";
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> StartTransport(int id)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService)
        {
            TempData["ErrorMessage"] = "Transport Service module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await transportService.StartTransportAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Transport #{id} marked InProgress (passenger en route).";
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CompleteTransport(int id)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService)
        {
            TempData["ErrorMessage"] = "Transport Service module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await transportService.CompleteTransportAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Transport trip #{id} completed successfully.";
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CancelTransport(CancelTransportInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService)
        {
            TempData["ErrorMessage"] = "Transport Service module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Cancellation reason is required.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await transportService.CancelTransportAsync(input.BookingId, input.Reason, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Transport #{input.BookingId} cancelled.";
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> BillTransportToFolio(int id)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableTransportService || !settings.EnableFolioLedger)
        {
            TempData["ErrorMessage"] = "Transport Service or Folio Ledger module is disabled.";
            return RedirectToAction(nameof(Index), new { tab = "transport" });
        }

        var actor = User.Identity?.Name ?? "FrontDesk";
        var (success, err, folioItemId, netAmount) = await transportService.BillFeeToRoomFolioAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (!success)
        {
            TempData["ErrorMessage"] = err ?? "Unable to post transport charge to guest folio.";
        }
        else
        {
            TempData["SuccessMessage"] = $"Transport charge of {netAmount:C} billed to room folio. Ledger Item #{folioItemId}.";
        }

        return RedirectToAction(nameof(Index), new { tab = "transport" });
    }

    // =========================================================================
    // 4. SANITIZED STAY LOOKUP (PRIVACY BOUNDARY STRICTLY PRESERVED)
    // =========================================================================
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> LookupStayDetails(int checkInId)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var tenantId = await GetCurrentTenantIdAsync();
        var stay = await db.CheckIns.FirstOrDefaultAsync(s => s.Id == checkInId && s.PropertyId == propertyId);
        if (stay == null) return NotFound(new { message = "Stay record not found." });

        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.FullName == stay.GuestName);

        // Explicit Sanitization: Exclude IdentityProof, Aadhaar/Passport, AdvancePaid,
        // Folio balance, Credit Card info, and Lifetime spend
        var sanitized = new SanitizedStayContextViewModel
        {
            CheckInId = stay.Id,
            RoomId = stay.RoomId,
            RoomName = room?.Name ?? $"Room #{stay.RoomId}",
            GuestName = stay.GuestName,
            ContactNumber = stay.MobileNo,
            VipTier = profile?.VipTier ?? "Standard",
            CheckInDate = stay.CheckInDate,
            CheckOutDate = stay.CheckOutDate,
            SpecialRequests = stay.Remarks ?? string.Empty
        };

        return Json(sanitized);
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null)
        {
            throw new HotelScopeUnavailableException();
        }

        var context = await tenantContext.GetCurrentAsync();
        return context.PropertyId;
    }

    private async Task<int> GetCurrentTenantIdAsync()
    {
        if (tenantContext == null)
        {
            throw new HotelScopeUnavailableException();
        }

        var context = await tenantContext.GetCurrentAsync();
        return context.TenantId;
    }
}


