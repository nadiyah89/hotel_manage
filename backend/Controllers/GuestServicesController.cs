using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Concierge;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.GuestRecovery;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Luggage;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.ViewModels.GuestServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,OrganizationAdmin,HotelManager")]
[HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.CurrentProperty)]
public class GuestServicesController(
    ApplicationDbContext db,
    GuestRequestService requestService,
    LuggageService luggageService,
    WakeUpCallService wakeUpService,
    ConciergeService conciergeService,
    SpecialOccasionService specialOccasionService,
    LostAndFoundService lostAndFoundService,
    ComplaintService complaintService,
    PropertyConfigurationService configService,
    IPropertyServiceCatalogService catalogService,
    ILogger<GuestServicesController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    private readonly ILogger<GuestServicesController> _logger = logger;

    // =========================================================================
    // 1. UNIFIED COMMAND DESK WORKSPACE (/GuestServices/Index)
    // =========================================================================
    [HttpGet]
    public async Task<IActionResult> Index(
        string? tab = "requests",
        string? dept = null,
        string? status = null,
        string? priority = null,
        string? sla = null)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var tenantId = await GetCurrentTenantIdAsync();
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        var now = DateTime.UtcNow;
        var todayStart = now.Date;
        var todayEnd = todayStart.AddDays(1);

        var isAdminOrManager = User.IsInRole("Admin") || User.IsInRole("Manager");
        var userRole = User.IsInRole("Admin") ? "Admin" :
                       User.IsInRole("Manager") ? "Manager" :
                       User.IsInRole("Concierge") ? "Concierge" :
                       User.IsInRole("FrontDesk") ? "FrontDesk" : "Staff";

        // Query active requests
        var requestsQuery = db.GuestServiceRequests
            .Where(r =>
                (r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId)));

        if (!string.IsNullOrWhiteSpace(dept))
            requestsQuery = requestsQuery.Where(r => r.Department == dept);
        if (string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            requestsQuery = requestsQuery.Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status));
        else if (!string.IsNullOrWhiteSpace(status))
            requestsQuery = requestsQuery.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(priority))
            requestsQuery = requestsQuery.Where(r => r.Priority == priority);
        if (string.Equals(sla, "at-risk", StringComparison.OrdinalIgnoreCase))
            requestsQuery = requestsQuery.Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) && r.DueAt <= now.AddMinutes(5));
        ViewBag.FilterSla = sla;

        var rawRequests = await requestsQuery
            .OrderByDescending(r => r.Priority == "Urgent")
            .ThenBy(r => r.DueAt)
            .Take(100)
            .ToListAsync();

        var requestVms = rawRequests.Select(r =>
        {
            var isOverdue = GuestRequestService.IsOverdue(r, now);
            var remaining = GuestRequestService.GetMinutesRemaining(r, now);
            var isAtRisk = !isOverdue && remaining <= 5 && r.Status != GuestRequestStatus.Completed && r.Status != GuestRequestStatus.Cancelled;

            return new GuestServiceRequestItemViewModel
            {
                Id = r.Id,
                RoomId = r.RoomId,
                RoomName = r.RoomName,
                CheckInId = r.CheckInId,
                GuestProfileId = r.GuestProfileId,
                GuestName = r.GuestName,
                Category = r.Category,
                Department = r.Department,
                Description = r.Description,
                Priority = r.Priority,
                Status = r.Status,
                AssignedTo = r.AssignedTo,
                Notes = r.Notes,
                ResolutionDetails = r.ResolutionDetails,
                TargetResolutionMinutes = r.TargetResolutionMinutes,
                CreatedAt = r.CreatedAt,
                DueAt = r.DueAt,
                AcknowledgedAt = r.AcknowledgedAt,
                AssignedAt = r.AssignedAt,
                StartedAt = r.StartedAt,
                CompletedAt = r.CompletedAt,
                CancelledAt = r.CancelledAt,
                EscalationLevel = r.EscalationLevel,
                CreatedBy = r.CreatedBy,
                MinutesRemaining = remaining,
                IsOverdue = isOverdue,
                IsAtRisk = isAtRisk
            };
        }).ToList();

        // Operational Pulse Counts
        var activeRequestsCount = await db.GuestServiceRequests
            .CountAsync(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) &&
                ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId))));

        var slaRiskOrOverdueCount = await db.GuestServiceRequests
            .CountAsync(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) && r.DueAt <= now.AddMinutes(5) &&
                ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId))));

        var luggageInTransitCount = await db.LuggageRecords
            .CountAsync(l => l.Status == "InTransit" &&
                ((l.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == l.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (l.RoomId.HasValue && db.Room.Any(room => room.ID == l.RoomId.Value && room.PropertyId == propertyId))));

        var storedLuggageCount = await db.LuggageRecords
            .CountAsync(l => l.Status == "Stored" &&
                ((l.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == l.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (l.RoomId.HasValue && db.Room.Any(room => room.ID == l.RoomId.Value && room.PropertyId == propertyId))));

        var wakeUpCallsTodayCount = await db.WakeUpCalls
            .CountAsync(w => w.ScheduledTime >= todayStart && w.ScheduledTime < todayEnd && w.Status != "Cancelled" &&
                ((w.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == w.CheckInId.Value && s.PropertyId == propertyId)) ||
                 (w.RoomId.HasValue && db.Room.Any(room => room.ID == w.RoomId.Value && room.PropertyId == propertyId))));

        var openConciergeRequestsCount = await db.ConciergeRequests
            .CountAsync(c => (c.Status == "Open" || c.Status == "InProgress") &&
                ((c.StayId.HasValue && db.CheckIns.Any(s => s.Id == c.StayId.Value && s.PropertyId == propertyId)) ||
                 (c.RoomId.HasValue && db.Room.Any(room => room.ID == c.RoomId.Value && room.PropertyId == propertyId))));

        // VIP In-House Count (Strictly active check-ins where VIP tier is not Standard)
        var vipInHouseCount = await (
            from c in db.CheckIns
            join p in db.GuestProfiles.Where(p => p.TenantId == tenantId) on c.GuestName equals p.FullName into gp
            from p in gp.DefaultIfEmpty()
            where c.PropertyId == propertyId && c.CheckOutDate >= todayStart && p != null && p.VipTier != GuestVipTier.Standard
            select c.Id
        ).CountAsync();

        // Luggage Data
        var activeDeliveries = await luggageService.GetActiveDeliveriesAsync(propertyId);
        var storedLuggage = await luggageService.GetActiveStoredLuggageAsync(propertyId);
        var recentLuggage = await luggageService.GetAllLuggageAsync(30, propertyId);

        // Wake-Up Calls
        var todayWakeUpCalls = await wakeUpService.GetTodayCallsAsync(now, propertyId);
        var tomorrowWakeUpCalls = await wakeUpService.GetCallsForDateAsync(now.Date.AddDays(1), propertyId);
        var futureWakeUpCalls = await wakeUpService.GetFutureCallsAsync(now.Date.AddDays(2), propertyId: propertyId);
        var completedWakeUpCalls = await wakeUpService.GetRecentlyClosedCallsAsync(now.Date.AddDays(-1), propertyId: propertyId);
        var wakeUpAttemptLookup = await wakeUpService.GetAttemptHistoryAsync(
            todayWakeUpCalls.Concat(tomorrowWakeUpCalls).Concat(futureWakeUpCalls).Concat(completedWakeUpCalls).Select(c => c.Id));

        // Concierge Requests
        var activeConcierge = await conciergeService.GetActiveRequestsAsync(propertyId);

        // Ancillaries
        var upcomingOccasions = await specialOccasionService.GetUpcomingOccasionsAsync(now.Date, now.Date.AddDays(7), propertyId);
        var unclaimedLostFound = await lostAndFoundService.GetUnclaimedItemsAsync();
        var activeComplaints = await db.GuestComplaints
            .Where(c => c.Status == "Open" || c.Status == "Investigating")
            .OrderByDescending(c => c.CreatedAt)
            .Take(20)
            .ToListAsync();

        // Active Stays for intake modals
        var activeStays = await (
            from c in db.CheckIns
            join r in db.Room on c.RoomId equals r.ID into rooms
            from r in rooms.DefaultIfEmpty()
            join p in db.GuestProfiles.Where(p => p.TenantId == tenantId) on c.GuestName equals p.FullName into profiles
            from p in profiles.DefaultIfEmpty()
            where c.PropertyId == propertyId && c.CheckOutDate >= todayStart
            orderby c.CheckInDate descending
            select new ActiveStayOptionViewModel
            {
                CheckInId = c.Id,
                RoomId = c.RoomId,
                RoomName = r != null ? r.Name : $"Room #{c.RoomId}",
                GuestName = c.GuestName,
                VipTier = p != null ? p.VipTier : "Standard",
                CheckInDate = c.CheckInDate,
                CheckOutDate = c.CheckOutDate
            }
        ).Take(50).ToListAsync();

        var requestServices = new List<PropertyServiceCatalogItem>();
        if (settings.EnableGuestRequests)
        {
            var catalog = await catalogService.GetCatalogForPropertyAsync(propertyId);
            foreach (var item in catalog.Where(i => i.IsEnabled && !string.IsNullOrWhiteSpace(i.ServiceCategory)))
            {
                var (allowed, _, resolved) = await catalogService.CanGuestRequestServiceAsync(propertyId, item.ServiceCategory, now);
                if (allowed && resolved?.Id == item.Id &&
                    !requestServices.Any(i => i.ServiceCategory.Equals(item.ServiceCategory, StringComparison.OrdinalIgnoreCase)))
                    requestServices.Add(item);
            }
        }

        var vm = new GuestServicesDashboardViewModel
        {
            Settings = settings,
            ActiveTab = string.IsNullOrWhiteSpace(tab) ? "requests" : tab.Trim().ToLowerInvariant(),
            ActiveRequestsCount = activeRequestsCount,
            SlaAtRiskOrOverdueCount = slaRiskOrOverdueCount,
            LuggageInTransitCount = luggageInTransitCount,
            StoredLuggageCount = storedLuggageCount,
            WakeUpCallsTodayCount = wakeUpCallsTodayCount,
            OpenConciergeRequestsCount = openConciergeRequestsCount,
            VipInHouseCount = vipInHouseCount,

            Requests = requestVms,
            FilterDepartment = dept,
            FilterStatus = status,
            FilterPriority = priority,

            ActiveDeliveries = activeDeliveries,
            StoredLuggage = storedLuggage,
            RecentLuggage = recentLuggage,

            TodayWakeUpCalls = todayWakeUpCalls,
            TomorrowWakeUpCalls = tomorrowWakeUpCalls,
            FutureWakeUpCalls = futureWakeUpCalls,
            CompletedWakeUpCalls = completedWakeUpCalls,
            WakeUpAttemptsByCallId = wakeUpAttemptLookup,
            ActiveConciergeRequests = activeConcierge,

            UpcomingOccasions = upcomingOccasions,
            UnclaimedLostAndFound = unclaimedLostFound,
            ActiveComplaints = activeComplaints,

            CanManageCompensation = isAdminOrManager,
            IsAdminOrManager = isAdminOrManager,
            CurrentUserRole = userRole,

            ActiveStays = activeStays,
            RequestServices = requestServices
        };

        return View(vm);
    }

    // =========================================================================
    // 2. LIVE REQUEST QUEUE OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRequest(CreateGuestRequestInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableGuestRequests)
        {
            TempData["ErrorMessage"] = "Guest Requests module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "requests" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill all required request fields.";
            return RedirectToAction(nameof(Index), new { tab = "requests" });
        }

        if (!input.CheckInId.HasValue && !input.RoomId.HasValue)
        {
            TempData["ErrorMessage"] = "Select an active stay before creating a guest request.";
            return RedirectToAction(nameof(Index), new { tab = "requests" });
        }

        var actor = User.Identity?.Name ?? "Concierge";
        var req = new GuestServiceRequest
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            Category = input.Category.Trim(),
            Department = input.Department?.Trim() ?? string.Empty,
            Priority = input.Priority?.Trim() ?? "Normal",
            Description = input.Description.Trim(),
            Notes = input.Notes?.Trim() ?? string.Empty,
            CreatedBy = actor
        };

        try
        {
            req = await requestService.CreateRequestAsync(req, await GetCurrentPropertyIdAsync());
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
            return RedirectToAction(nameof(Index), new { tab = "requests" });
        }

        TempData["SuccessMessage"] = $"Guest request #{req.Id} ({req.Category}) created successfully for {req.GuestName}. Target SLA: {req.TargetResolutionMinutes}m.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> AcknowledgeRequest(int id)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.AcknowledgeAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} acknowledged.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> AssignRequest(int id, string assignedTo)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.AssignAsync(id, assignedTo, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} assigned to {assignedTo}.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> StartRequest(int id)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.StartProgressAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} marked InProgress.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> CompleteRequest(int id, string resolutionDetails)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.CompleteAsync(id, resolutionDetails, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} completed successfully.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> CancelRequest(int id, string reason)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.CancelAsync(id, reason, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} cancelled.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> EscalateRequest(int id, string reason)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await requestService.EscalateAsync(id, reason, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Request #{id} escalated.";
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "input.RequestId")]
    public async Task<IActionResult> ReassignDepartment(ReassignDepartmentInput input)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Target department and handoff reason are required.";
            return RedirectToAction(nameof(Index), new { tab = "requests" });
        }

        var actor = User.Identity?.Name ?? "Concierge";
        var err = await requestService.ReassignDepartmentAsync(input.RequestId, input.TargetDepartment, input.Reason, actor, await GetCurrentPropertyIdAsync());
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Request #{input.RequestId} handed off to {input.TargetDepartment}. Original SLA DueAt preserved.";
        }
        return RedirectToAction(nameof(Index), new { tab = "requests" });
    }

    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.GuestServicesWork, HotelEndpointTarget.GuestRequest, "id")]
    public async Task<IActionResult> GetRequestDetailsDrawer(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var request = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.Id == id &&
            ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
             (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId))));
        if (request == null) return NotFound(new { message = "Request not found." });

        var now = DateTime.UtcNow;
        var remaining = GuestRequestService.GetMinutesRemaining(request, now);
        var isOverdue = GuestRequestService.IsOverdue(request, now);

        var auditLogs = await db.HotelAuditLogs
            .Where(a => a.EntityName == "GuestServiceRequest" && a.EntityId == id.ToString())
            .OrderByDescending(a => a.Timestamp)
            .Take(10)
            .Select(a => new
            {
                a.Action,
                a.Actor,
                a.Timestamp,
                a.DetailsJson
            })
            .ToListAsync();

        return Json(new
        {
            request.Id,
            request.RoomName,
            request.GuestName,
            request.Category,
            request.Department,
            request.Priority,
            request.Status,
            request.Description,
            request.AssignedTo,
            request.Notes,
            request.ResolutionDetails,
            request.TargetResolutionMinutes,
            CreatedAt = request.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
            DueAt = request.DueAt.ToString("yyyy-MM-dd HH:mm:ss"),
            AcknowledgedAt = request.AcknowledgedAt?.ToString("yyyy-MM-dd HH:mm:ss"),
            AssignedAt = request.AssignedAt?.ToString("yyyy-MM-dd HH:mm:ss"),
            StartedAt = request.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss"),
            CompletedAt = request.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss"),
            request.EscalationLevel,
            request.CreatedBy,
            remainingMinutes = remaining,
            isOverdue,
            auditLogs
        });
    }

    // =========================================================================
    // 3. BELL DESK & LUGGAGE OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckInLuggage(LuggageIntakeInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableBellDesk)
        {
            TempData["ErrorMessage"] = "Bell Desk module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "bell" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Guest name and bag count are required.";
            return RedirectToAction(nameof(Index), new { tab = "bell" });
        }

        var actor = User.Identity?.Name ?? "BellDesk";
        var record = new LuggageRecord
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            OperationType = input.OperationType.Trim(),
            BagCount = input.BagCount,
            StorageLocation = input.StorageLocation?.Trim() ?? "BellDeskCloset",
            AssignedStaff = input.AssignedStaff?.Trim() ?? string.Empty,
            Notes = input.Notes?.Trim() ?? string.Empty
        };

        var result = await luggageService.CheckInLuggageAsync(record, actor, await GetCurrentPropertyIdAsync());
        TempData["SuccessMessage"] = $"Luggage intake complete. Tag reference: {result.TagReference} ({result.BagCount} bags).";
        return RedirectToAction(nameof(Index), new { tab = "bell" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkLuggageInTransit(int id, string staffName)
    {
        var actor = User.Identity?.Name ?? "BellDesk";
        var err = await luggageService.MarkInTransitAsync(id, staffName, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Luggage marked InTransit by {staffName}.";
        return RedirectToAction(nameof(Index), new { tab = "bell" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeliverLuggage(int id, string staffName)
    {
        var actor = User.Identity?.Name ?? "BellDesk";
        var err = await luggageService.MarkDeliveredToRoomAsync(id, staffName, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Luggage delivered to room by {staffName}.";
        return RedirectToAction(nameof(Index), new { tab = "bell" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StoreLuggage(int id, string storageLocation)
    {
        var actor = User.Identity?.Name ?? "BellDesk";
        var err = await luggageService.MarkPickupCompletedAsync(id, storageLocation, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Luggage stored at {storageLocation}.";
        return RedirectToAction(nameof(Index), new { tab = "bell" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReleaseLuggage(int id)
    {
        var actor = User.Identity?.Name ?? "BellDesk";
        var err = await luggageService.ReleaseToGuestAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Luggage released to guest.";
        return RedirectToAction(nameof(Index), new { tab = "bell" });
    }

    [HttpGet]
    public async Task<IActionResult> LuggageTagCard(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var record = await db.LuggageRecords.FirstOrDefaultAsync(r => r.Id == id &&
            ((r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
             (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId))));
        if (record == null) return NotFound("Luggage record not found.");
        return View(record);
    }

    // =========================================================================
    // 4. WAKE-UP CALLS OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ScheduleWakeUp(ScheduleWakeUpInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableWakeUpCalls)
        {
            TempData["ErrorMessage"] = "Wake-Up Calls module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "wakeup" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Room name, guest name, and scheduled time are required.";
            return RedirectToAction(nameof(Index), new { tab = "wakeup" });
        }

        var actor = User.Identity?.Name ?? "FrontDesk";
        var call = new WakeUpCall
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName.Trim(),
            GuestName = input.GuestName.Trim(),
            ScheduledTime = input.ScheduledTime,
            SpecialInstructions = input.CallInstructions?.Trim() ?? string.Empty,
            CreatedBy = actor
        };

        try
        {
            var result = await wakeUpService.ScheduleWakeUpCallAsync(call, await GetCurrentPropertyIdAsync());
            TempData["SuccessMessage"] = $"Wake-up call #{result.Id} scheduled for Room {result.RoomName} at {result.ScheduledTime:yyyy-MM-dd HH:mm}.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SnoozeWakeUp(int id, int minutes = 10)
    {
        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await wakeUpService.SnoozeCallAsync(id, minutes, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Wake-up call #{id} snoozed by {minutes} minutes.";
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordWakeUpAttempt(RecordWakeUpAttemptInput input)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please choose a valid wake-up attempt outcome.";
            return RedirectToAction(nameof(Index), new { tab = "wakeup" });
        }

        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await wakeUpService.RecordAttemptAsync(input.CallId, input.Outcome, actor, input.Notes, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Wake-up call #{input.CallId} updated: {input.Outcome}.";
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RescheduleWakeUp(RescheduleWakeUpInput input)
    {
        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await wakeUpService.RescheduleCallAsync(input.CallId, input.ScheduledTime, actor, input.CallInstructions, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Wake-up call #{input.CallId} rescheduled for {input.ScheduledTime:yyyy-MM-dd HH:mm}.";
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteWakeUp(int id)
    {
        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await wakeUpService.MarkCompletedAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Wake-up call #{id} marked completed.";
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelWakeUp(int id, string? reason = null)
    {
        var actor = User.Identity?.Name ?? "FrontDesk";
        var err = await wakeUpService.CancelCallAsync(id, actor, reason, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Wake-up call #{id} cancelled.";
        return RedirectToAction(nameof(Index), new { tab = "wakeup" });
    }

    // =========================================================================
    // 5. CONCIERGE ITINERARIES OPERATIONS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateConciergeRequest(ConciergeRequestInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableConcierge)
        {
            TempData["ErrorMessage"] = "Concierge module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "concierge" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Guest name, category, and description are required.";
            return RedirectToAction(nameof(Index), new { tab = "concierge" });
        }

        var actor = User.Identity?.Name ?? "Concierge";
        var request = new ConciergeRequest
        {
            StayId = input.StayId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            Category = input.Category.Trim(),
            Description = input.Description.Trim(),
            TargetDateTime = input.TargetDateTime,
            PartnerReference = input.PartnerReference?.Trim() ?? string.Empty,
            Notes = input.Notes?.Trim() ?? string.Empty,
            CreatedBy = actor
        };

        var result = await conciergeService.CreateRequestAsync(request, await GetCurrentPropertyIdAsync());
        TempData["SuccessMessage"] = $"Concierge request #{result.Id} ({result.Category}) logged for {result.GuestName}.";
        return RedirectToAction(nameof(Index), new { tab = "concierge" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignConciergeOwner(int id, string owner)
    {
        var actor = User.Identity?.Name ?? "Concierge";
        var err = await conciergeService.AssignOwnerAsync(id, owner, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Concierge request #{id} assigned to {owner}.";
        return RedirectToAction(nameof(Index), new { tab = "concierge" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StartConciergeRequest(int id)
    {
        var actor = User.Identity?.Name ?? "Concierge";
        var err = await conciergeService.StartProgressAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Concierge request #{id} marked InProgress.";
        return RedirectToAction(nameof(Index), new { tab = "concierge" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteConciergeRequest(int id, string confirmationDetails)
    {
        var actor = User.Identity?.Name ?? "Concierge";
        var err = await conciergeService.CompleteRequestAsync(id, confirmationDetails, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Concierge request #{id} completed with confirmation.";
        return RedirectToAction(nameof(Index), new { tab = "concierge" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelConciergeRequest(int id, string reason)
    {
        var actor = User.Identity?.Name ?? "Concierge";
        var err = await conciergeService.CancelRequestAsync(id, reason, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Concierge request #{id} cancelled.";
        return RedirectToAction(nameof(Index), new { tab = "concierge" });
    }

    // =========================================================================
    // 6. SPECIAL OCCASIONS & LOST & FOUND & COMPLAINTS
    // =========================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterOccasion(RegisterOccasionInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableSpecialOccasions)
        {
            TempData["ErrorMessage"] = "Special Occasions module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Guest name and occasion type are required.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        var occasion = new SpecialOccasion
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            OccasionType = input.OccasionType.Trim(),
            OccasionDate = input.OccasionDate,
            Notes = string.IsNullOrWhiteSpace(input.PreferredAmenity) ? (input.Notes ?? string.Empty) : $"{input.Notes} | Amenity: {input.PreferredAmenity}".Trim()
        };

        SpecialOccasion result;
        try
        {
            result = await specialOccasionService.RegisterOccasionAsync(occasion, await GetCurrentPropertyIdAsync());
        }
        catch (UnauthorizedAccessException)
        {
            TempData["ErrorMessage"] = "Selected stay or room does not belong to this property.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }
        TempData["SuccessMessage"] = $"Special occasion ({result.OccasionType}) registered for {result.GuestName}.";
        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FulfillOccasion(int id)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var err = await specialOccasionService.MarkFulfilledAsync(id, actor, await GetCurrentPropertyIdAsync());
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Special occasion #{id} fulfilled.";
        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterLostItem(RegisterLostItemInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableLostAndFound)
        {
            TempData["ErrorMessage"] = "Lost & Found module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Item name and location found are required.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var item = new LostAndFoundItem
        {
            ItemName = input.ItemName.Trim(),
            Description = input.Description?.Trim() ?? string.Empty,
            LocationFound = input.LocationFound.Trim(),
            StorageLocation = input.StorageLocation?.Trim() ?? "HousekeepingSecuritySafe"
        };

        var result = await lostAndFoundService.RegisterItemAsync(item, actor);
        TempData["SuccessMessage"] = $"Lost & Found item registered. Ref: {result.ReferenceNumber}.";
        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClaimLostItem(ClaimLostItemInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableLostAndFound)
        {
            TempData["ErrorMessage"] = "Lost & Found module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Returned-to recipient and proof notes are required.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await lostAndFoundService.ClaimAndReturnItemAsync(input.ItemId, input.ReturnedTo, input.ProofOfIdentityOrNotes, actor);
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Lost & Found item #{input.ItemId} marked claimed.";
        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LogComplaint(LogComplaintInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableComplaintsAndRecovery)
        {
            TempData["ErrorMessage"] = "Complaints & Service Recovery module is currently disabled for this property.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Guest name and description are required.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        var actor = User.Identity?.Name ?? "Staff";
        var complaint = new GuestComplaint
        {
            CheckInId = input.CheckInId,
            RoomId = input.RoomId,
            RoomName = input.RoomName?.Trim() ?? string.Empty,
            GuestName = input.GuestName.Trim(),
            Department = input.Department?.Trim() ?? "FrontDesk",
            Severity = input.Severity.Trim(),
            IssueDescription = input.IssueDescription.Trim()
        };

        var result = await complaintService.LogComplaintAsync(complaint, actor);
        TempData["SuccessMessage"] = $"Complaint #{result.Id} ({result.Severity}) logged. Operational investigation initiated.";
        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    // =========================================================================
    // 7. SERVICE RECOVERY COMPENSATION (ADMIN / MANAGER ONLY)
    // =========================================================================
    [HttpPost]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyServiceRecovery(ServiceRecoveryCompensationInput input)
    {
        var settings = await configService.GetSettingsAsync(await GetCurrentPropertyIdAsync());
        if (!settings.EnableComplaintsAndRecovery || !settings.EnableFolioLedger)
        {
            TempData["ErrorMessage"] = "Complaints & Service Recovery or Folio Ledger module is disabled.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Valid compensation amount and justification reason are required.";
            return RedirectToAction(nameof(Index), new { tab = "ancillary" });
        }

        var approver = User.Identity?.Name ?? "Manager";
        var (err, folioItem) = await complaintService.ApplyServiceRecoveryCompensationAsync(
            input.ComplaintId,
            input.Amount,
            input.Reason,
            approver);

        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Service recovery credit of {input.Amount:C} applied to guest folio. Ledger Item #{folioItem?.Id}.";
        }

        return RedirectToAction(nameof(Index), new { tab = "ancillary" });
    }

    // =========================================================================
    // 8. QUICK STAY LOOKUP (STRICT PRIVACY PROJECTION)
    // =========================================================================
    [HttpGet]
    public async Task<IActionResult> GetSanitizedStayContext(int checkInId)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var tenantId = await GetCurrentTenantIdAsync();
        var stay = await db.CheckIns.FirstOrDefaultAsync(s => s.Id == checkInId && s.PropertyId == propertyId);
        if (stay == null) return NotFound(new { message = "Stay record not found." });

        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.FullName == stay.GuestName);

        var isAdminOrManager = User.IsInRole("Admin") || User.IsInRole("Manager");

        // Active guest requests for this stay/room
        var now = DateTime.UtcNow;
        var activeRequests = await db.GuestServiceRequests
            .Where(r => (r.CheckInId == checkInId || r.RoomId == stay.RoomId) && GuestRequestStatus.ActiveStatuses.Contains(r.Status))
            .OrderBy(r => r.DueAt)
            .Select(r => new GuestServiceRequestItemViewModel
            {
                Id = r.Id,
                RoomName = r.RoomName,
                GuestName = r.GuestName,
                Category = r.Category,
                Department = r.Department,
                Priority = r.Priority,
                Status = r.Status,
                AssignedTo = r.AssignedTo,
                CreatedAt = r.CreatedAt,
                DueAt = r.DueAt,
                MinutesRemaining = (int)Math.Max(0, (r.DueAt - now).TotalMinutes),
                IsOverdue = r.DueAt < now
            })
            .ToListAsync();

        // Active luggage
        var activeLuggage = await db.LuggageRecords
            .Where(l => (l.CheckInId == checkInId || l.RoomId == stay.RoomId) && (l.Status == "CheckedIn" || l.Status == "InTransit" || l.Status == "Stored"))
            .ToListAsync();

        // Active wake-up calls
        var activeWakeUps = await db.WakeUpCalls
            .Where(w => (w.CheckInId == checkInId || w.RoomId == stay.RoomId) &&
                (w.Status == WakeUpCallStatus.Scheduled ||
                 w.Status == WakeUpCallStatus.DueSoon ||
                 w.Status == WakeUpCallStatus.DueNow ||
                 w.Status == WakeUpCallStatus.RetryRequired ||
                 w.Status == WakeUpCallStatus.Missed))
            .OrderBy(w => w.ScheduledTime)
            .ToListAsync();

        var activeConcierge = await db.ConciergeRequests
            .Where(c => (c.StayId == checkInId || c.RoomId == stay.RoomId) && (c.Status == "Open" || c.Status == "InProgress"))
            .OrderBy(c => c.TargetDateTime ?? c.CreatedAt)
            .ToListAsync();

        var activeTransport = await db.TransportBookings
            .Where(t => (t.CheckInId == checkInId || t.RoomId == stay.RoomId) &&
                (t.Status == "Scheduled" || t.Status == "Dispatched" || t.Status == "InProgress"))
            .OrderBy(t => t.ScheduledDateTime)
            .ToListAsync();

        var activeValet = await db.ValetParkingRecords
            .Where(v => (v.CheckInId == checkInId || v.RoomId == stay.RoomId) && v.Status != "ReturnedToGuest")
            .OrderBy(v => v.ReceivedTime)
            .ToListAsync();

        // Build strictly sanitized projection
        // STRICTLY EXCLUDED: IdentityProof, IdentificationNumber, AdvancePaid, Folio balances, payment methods
        var projection = new SanitizedStayContextViewModel
        {
            CheckInId = stay.Id,
            RoomId = stay.RoomId,
            RoomName = room?.Name ?? $"Room #{stay.RoomId}",
            GuestName = stay.GuestName,
            MobileNo = stay.MobileNo,
            Email = stay.Email,
            CheckInDate = stay.CheckInDate,
            CheckOutDate = stay.CheckOutDate,
            VipTier = profile?.VipTier ?? "Standard",
            TotalStaysCount = profile?.TotalStaysCount ?? 1,

            // Financial shielding: TotalLifetimeSpend is null for Concierge and FrontDesk
            TotalLifetimeSpend = isAdminOrManager ? profile?.TotalLifetimeSpend : null,
            CanViewFinancialProfile = isAdminOrManager,

            RoomPreferences = profile?.RoomPreferences ?? string.Empty,
            AccessibilityNeeds = profile?.AccessibilityNeeds ?? string.Empty,
            DietaryRequirements = profile?.DietaryRequirements ?? string.Empty,

            ActiveRequests = activeRequests,
            ActiveLuggage = activeLuggage,
            ScheduledWakeUpCalls = activeWakeUps,
            ActiveConciergeRequests = activeConcierge,
            ActiveTransportBookings = activeTransport,
            ActiveValetRecords = activeValet
        };

        return Json(projection);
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


