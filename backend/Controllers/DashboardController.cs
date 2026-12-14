using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.DevelopmentDemo;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Concierge,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    public class DashboardController : Controller
    {
        private readonly ICommandCenterReadService _commandCenterReadService;
        private readonly ImmersiveRoomService _immersiveRoomService;
        private readonly OwnerDashboardService _ownerDashboardService;
        private readonly OwnerPortfolioService? _ownerPortfolioService;
        private readonly HousekeepingTaskService? _housekeepingTaskService;
        private readonly ITenantContext? _tenantContext;
        private readonly ApplicationDbContext? _db;
        private readonly IDemoBookingLifecycle? _demo;

        public DashboardController(ICommandCenterReadService? commandCenterReadService = null, ImmersiveRoomService? immersiveRoomService = null, OwnerDashboardService? ownerDashboardService = null, ITenantContext? tenantContext = null, ApplicationDbContext? db = null, OwnerPortfolioService? ownerPortfolioService = null, HousekeepingTaskService? housekeepingTaskService = null, IDemoBookingLifecycle? demo = null) { _commandCenterReadService = commandCenterReadService!; _immersiveRoomService = immersiveRoomService!; _ownerDashboardService = ownerDashboardService!; _ownerPortfolioService = ownerPortfolioService; _housekeepingTaskService = housekeepingTaskService; _tenantContext = tenantContext; _db = db; _demo = demo; }

        [HotelRemainingAuthorization]
        public async Task<IActionResult> Index(string mode = "immersive", string dept = "all", string? view = null, string period = "today", int? propertyId = null)
        {
            var navigation = Dotnetdashboard.Application.Identity.StaffDashboardNavigation.From(User);
            if (navigation.IsSuperAdmin && !navigation.CanManageProperty)
                return RedirectToAction("Index", "SharannOSSuperAdmin");
            var isAdminOrManager = navigation.CanManageProperty;
            if (_demo != null) { if (propertyId.HasValue && propertyId != 1 || _tenantContext == null || (await _tenantContext.GetCurrentAsync()).PropertyId != 1) return NotFound(); return View(DemoMvcMapper.ToCommandCenter(_demo, User)); }
            var selectedPropertyId = await ResolveAuthorizedPropertyIdAsync(propertyId);

            // 1. Owner Intelligence is strictly restricted to Admin and Manager
            if (string.Equals(view, "owner", System.StringComparison.OrdinalIgnoreCase))
            {
                if (!isAdminOrManager)
                {
                    return Forbid();
                }
                if (!await CanReadOwnerPropertyAsync(selectedPropertyId))
                {
                    return Forbid();
                }
                var ownerModel = await _commandCenterReadService.GetCommandCenterModelAsync(selectedPropertyId, mode, dept, User);
                ownerModel.ActiveMode = "owner";
                ownerModel.OwnerDashboard = await _ownerDashboardService.GetDashboardAsync(selectedPropertyId, null, period);
                if (_ownerPortfolioService != null)
                {
                    var portfolioTenantId = await GetAuthorizedPortfolioTenantIdAsync(selectedPropertyId);
                    if (portfolioTenantId.HasValue)
                    {
                        ownerModel.OwnerPortfolio = await _ownerPortfolioService.GetAsync(
                            portfolioTenantId.Value,
                            GetPortfolioReferenceDate(ownerModel.OwnerDashboard.BusinessDate, period), period);
                    }
                }
                return View(ownerModel);
            }

            // 2. Executive Command Center (immersive) is restricted to Admin and Manager.
            // Other roles are safely routed to their operational workspace.
            if (string.Equals(mode, "immersive", System.StringComparison.OrdinalIgnoreCase))
            {
                if (!isAdminOrManager && !User.IsInRole("FrontDesk"))
                {
                    if (User.IsInRole("Concierge"))
                        return RedirectToAction(nameof(Index), new { mode = "quickops", dept = "frontdesk" });
                    if (User.IsInRole("Housekeeping"))
                        return RedirectToAction("Index", "Housekeeping");
                    if (User.IsInRole("Maintenance"))
                        return RedirectToAction("Index", "Housekeeping", new { filterTaskType = "Maintenance" });

                    return Forbid();
                }
            }
            else if (string.Equals(mode, "quickops", System.StringComparison.OrdinalIgnoreCase))
            {
                // QuickOps triage access is permitted for Admin, Manager, FrontDesk, and Concierge
                if (!isAdminOrManager && !User.IsInRole("FrontDesk") && !User.IsInRole("Concierge"))
                {
                    return Forbid();
                }

                // Concierge is strictly constrained to guest-service/frontdesk queues
                if (User.IsInRole("Concierge") && !isAdminOrManager)
                {
                    dept = "frontdesk";
                }
            }

            var model = await _commandCenterReadService.GetCommandCenterModelAsync(selectedPropertyId, mode, dept, User);
            return View(model);
        }

        [HttpGet]
        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,OrganizationAdmin")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ExportOwnerPortfolio(string period = "today", int? propertyId = null)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_ownerPortfolioService == null || _tenantContext == null || _db == null)
                return StatusCode(503);

            var selectedPropertyId = propertyId is > 0
                ? propertyId.Value
                : (await _tenantContext.GetCurrentAsync()).PropertyId;
            if (!await CanReadOwnerPropertyAsync(selectedPropertyId)) return Forbid();

            var tenantId = await GetAuthorizedPortfolioTenantIdAsync(selectedPropertyId);
            if (!tenantId.HasValue) return Forbid();

            var owner = await _ownerDashboardService.GetDashboardAsync(selectedPropertyId, null, period);
            var report = await _ownerPortfolioService.GetAsync(
                tenantId.Value, GetPortfolioReferenceDate(owner.BusinessDate, period), period);
            var fileName = $"owner-portfolio-{owner.BusinessDate:yyyyMMdd}-{report.Period}.csv";
            return File(OwnerPortfolioCsvExporter.Create(report), "text/csv; charset=utf-8", fileName);
        }

        private static DateTime GetPortfolioReferenceDate(DateTime displayedBusinessDate, string period) =>
            string.Equals(period?.Trim(), "yesterday", System.StringComparison.OrdinalIgnoreCase)
                ? displayedBusinessDate.AddDays(1)
                : displayedBusinessDate;

        private async Task<int?> GetAuthorizedPortfolioTenantIdAsync(int propertyId)
        {
            if (_tenantContext == null || _db == null || propertyId <= 0) return null;
            if (!User.IsInRole("SharannOSSuperAdmin") && !User.IsInRole("ClientAdmin") && !User.IsInRole("TenantAdmin"))
                return null;

            var property = await _db.HotelProperties.AsNoTracking()
                .Where(p => p.Id == propertyId && p.Status != TenantStatus.Suspended)
                .Select(p => new { p.TenantId })
                .FirstOrDefaultAsync();
            if (property == null) return null;

            var context = await _tenantContext.GetCurrentAsync();
            if (User.IsInRole("SharannOSSuperAdmin") && context.IsPlatformAdmin)
                return property.TenantId;

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return null;
            return await _db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.TenantId == property.TenantId)
                ? property.TenantId
                : null;
        }

        [HttpPost]
        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,OrganizationAdmin")]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ReviewPortfolioMaintenance(int taskId, bool approve)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_db == null || _tenantContext == null || _housekeepingTaskService == null)
                return StatusCode(503);

            var target = await (
                from task in _db.HousekeepingTasks.AsNoTracking()
                join room in _db.Room.AsNoTracking() on task.RoomId equals room.ID
                join property in _db.HotelProperties.AsNoTracking() on room.PropertyId equals property.Id
                where task.Id == taskId && task.TaskType == HousekeepingTaskType.Maintenance
                    && task.Status == HousekeepingTaskStatus.Pending
                select new { property.Id, property.TenantId, property.Status }).FirstOrDefaultAsync();
            if (target == null) return NotFound();
            if (target.Status == TenantStatus.Suspended) return Forbid();

            if (!await CanAdministerTenantAsync(target.TenantId)) return Forbid();

            var error = await _housekeepingTaskService.ReviewMaintenanceRequestAsync(
                taskId, approve, User.Identity?.Name ?? "Manager", target.Id);
            if (error != null) TempData["ErrorMessage"] = error;
            else TempData["SuccessMessage"] = approve
                ? $"Maintenance request #{taskId} approved."
                : $"Maintenance request #{taskId} declined.";

            return RedirectToAction(nameof(Index), new { view = "owner", propertyId = target.Id });
        }

        [HttpPost]
        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,OrganizationAdmin")]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ReviewPortfolioInspection(int taskId, bool passed, string? notes)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (_db == null || _tenantContext == null || _housekeepingTaskService == null)
                return StatusCode(503);
            if (!passed && string.IsNullOrWhiteSpace(notes)) return BadRequest("Add a reason when an inspection fails.");

            var target = await (
                from task in _db.HousekeepingTasks.AsNoTracking()
                join room in _db.Room.AsNoTracking() on task.RoomId equals room.ID
                join operation in _db.RoomOperations.AsNoTracking() on room.ID equals operation.RoomId
                join property in _db.HotelProperties.AsNoTracking() on room.PropertyId equals property.Id
                where task.Id == taskId && task.Status == HousekeepingTaskStatus.Completed
                    && operation.CleaningStatus == CleaningStatus.Inspected
                    && property.Status != TenantStatus.Suspended
                    && (task.TaskType == HousekeepingTaskType.CheckOutCleaning ||
                        task.TaskType == HousekeepingTaskType.StayoverCleaning ||
                        task.TaskType == HousekeepingTaskType.DailyCleaning ||
                        task.TaskType == HousekeepingTaskType.DeepClean)
                    && !_db.HousekeepingTasks.Any(other => other.RoomId == room.ID && other.Id > task.Id &&
                        (other.TaskType == HousekeepingTaskType.CheckOutCleaning ||
                         other.TaskType == HousekeepingTaskType.StayoverCleaning ||
                         other.TaskType == HousekeepingTaskType.DailyCleaning ||
                         other.TaskType == HousekeepingTaskType.DeepClean))
                select new { property.Id, property.TenantId }).FirstOrDefaultAsync();
            if (target == null) return NotFound();
            if (!await CanAdministerTenantAsync(target.TenantId)) return Forbid();

            var error = await _housekeepingTaskService.InspectTaskAsync(
                taskId, passed, User.Identity?.Name ?? "Group Admin", notes, target.Id);
            if (error != null) TempData["ErrorMessage"] = error;
            else TempData["SuccessMessage"] = passed
                ? $"Room inspection #{taskId} passed. The room is ready."
                : $"Room inspection #{taskId} failed. The room returned to Dirty.";
            return RedirectToAction(nameof(Index), new { view = "owner", propertyId = target.Id });
        }

        private async Task<bool> CanAdministerTenantAsync(int tenantId)
        {
            if (_tenantContext == null || _db == null) return false;
            var context = await _tenantContext.GetCurrentAsync();
            if (User.IsInRole("SharannOSSuperAdmin") && context.IsPlatformAdmin) return true;
            if (!User.IsInRole("ClientAdmin") && !User.IsInRole("TenantAdmin")) return false;
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return !string.IsNullOrWhiteSpace(userId) && await _db.Users.AsNoTracking()
                .AnyAsync(u => u.Id == userId && u.TenantId == tenantId);
        }

        [HttpGet]
        [Authorize(Roles = "Admin,Manager,FrontDesk,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> RoomInspection(int roomId)
        {
            if (_demo != null) return DemoMvcSafety.Unavailable();
            if (roomId <= 0) return BadRequest("Invalid room ID.");

            if (_tenantContext != null && _db != null)
            {
                var currentPropertyId = (await _tenantContext.GetCurrentAsync()).PropertyId;
                var roomAllowed = await _db.Room.AsNoTracking().AnyAsync(r => r.ID == roomId && r.PropertyId == currentPropertyId && r.Status == 1);
                if (!roomAllowed)
                {
                    return NotFound();
                }
            }

            var roomData = await _immersiveRoomService.GetImmersiveRoomDataAsync(roomId);
            if (roomData == null) return NotFound($"Room #{roomId} not found.");

            // Financial visibility filter - guest folios and amounts masked for operational staff
            var canViewFinancials = User.IsInRole("Admin") || User.IsInRole("Manager");
            if (!canViewFinancials)
            {
                roomData.Folio.BalanceDue = 0;
                roomData.Folio.TotalCharges = 0;
                roomData.Folio.TotalPayments = 0;
            }

            return PartialView("_RoomInspectionFlyout", roomData);
        }

        [HttpGet]
        [Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> OmniSearch(string q, int propertyId = 1)
        {
            if (_demo != null)
            {
                if (propertyId != 1 || _tenantContext == null || (await _tenantContext.GetCurrentAsync()).PropertyId != 1) return NotFound();
                var text = (q ?? "").Trim();
                if (text.Length > 100) return BadRequest("Demo search is limited to 100 characters.");
                if (text.Length < 2) return Json(Array.Empty<object>());
                var rows = _demo.Reservations(DemoSessions.StaffProperty).Where(b => b.Id.Contains(text, StringComparison.OrdinalIgnoreCase) || b.Stay.GuestName.Contains(text, StringComparison.OrdinalIgnoreCase) || b.Stay.Phone.Contains(text, StringComparison.Ordinal)).Take(10);
                var reservations = rows.Select(b => new { category = "Reservation", id = _demo.NumericKey(b.Id), title = b.Stay.GuestName,
                    subtitle = b.Id + " · DEMO", badgeText = b.Status, badgeClass = "reservation", route = "/GuestBookings?search=" + Uri.EscapeDataString(b.Stay.GuestName) });
                var rooms = DemoMvcMapper.Rooms(_demo).Where(r => r.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(5)
                    .Select(r => new { category = "Room", id = r.ID, title = r.Name, subtitle = "DEMO physical room", badgeText = "Demo", badgeClass = "room", route = "/RoomService/CheckIn" });
                return Json(reservations.Concat(rooms).ToArray());
            }
            propertyId = await ResolveAuthorizedPropertyIdAsync(propertyId);
            var results = await _commandCenterReadService.OmniSearchAsync(q, propertyId, User);
            return Json(results);
        }

        private async Task<int> ResolveAuthorizedPropertyIdAsync(int? requestedPropertyId)
        {
            if (_tenantContext == null)
            {
                throw new HotelScopeUnavailableException();
            }

            var context = await _tenantContext.GetCurrentAsync();
            if (requestedPropertyId is > 0 && await _tenantContext.CanAccessPropertyAsync(requestedPropertyId.Value))
            {
                return requestedPropertyId.Value;
            }

            if (requestedPropertyId is > 0 && _db != null &&
                (User.IsInRole("ClientAdmin") || User.IsInRole("TenantAdmin")))
            {
                var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!string.IsNullOrWhiteSpace(userId) && await _db.Users.AsNoTracking().AnyAsync(u =>
                    u.Id == userId && u.TenantId.HasValue &&
                    _db.HotelProperties.Any(p => p.Id == requestedPropertyId.Value && p.TenantId == u.TenantId.Value)))
                {
                    return requestedPropertyId.Value;
                }
            }

            return context.PropertyId;
        }

        private async Task<bool> CanReadOwnerPropertyAsync(int propertyId)
        {
            if (_tenantContext == null || _db == null) return false;
            var context = await _tenantContext.GetCurrentAsync();
            if (User.IsInRole("SharannOSSuperAdmin")) return context.IsPlatformAdmin;

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return false;
            if (User.IsInRole("ClientAdmin") || User.IsInRole("TenantAdmin"))
            {
                return await _db.Users.AsNoTracking().AnyAsync(u => u.Id == userId &&
                    u.TenantId.HasValue && _db.HotelProperties.Any(p => p.Id == propertyId && p.TenantId == u.TenantId.Value));
            }

            return await _db.UserPropertyAccesses.AsNoTracking()
                .AnyAsync(a => a.UserId == userId && a.PropertyId == propertyId && a.IsActive);
        }
    }
}
