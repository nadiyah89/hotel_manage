using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,Housekeeping,FrontDesk,Maintenance,OrganizationAdmin,HotelManager")]
public class HousekeepingController(
    ApplicationDbContext db,
    HousekeepingTaskService taskService,
    RoomCleaningStatusService cleaningStatusService,
    ILogger<HousekeepingController> logger,
    GuestRequestService? guestRequestService = null,
    ITenantContext? tenantContext = null) : Controller
{
    private readonly ILogger<HousekeepingController> _logger = logger;

    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? filterTaskType = null, string? filterFloor = null)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var isMaintenance = User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager");
        if (isMaintenance)
        {
            filterTaskType = HousekeepingTaskType.Maintenance;
        }

        var board = await taskService.GetHousekeepingBoardAsync(propertyId);
        if (User.IsInRole("Housekeeping") && !Dotnetdashboard.Domain.Security.HotelRoleAccess.CanManageHotel(User))
            board.ActiveTasks.RemoveAll(t => t.TaskType == HousekeepingTaskType.Maintenance);
        ApplyBoardFilters(board, filterTaskType, filterFloor);
        var roomIds = board.DirtyRooms
            .Concat(board.CleaningRooms)
            .Concat(board.AwaitingInspectionRooms)
            .Concat(board.CleanRooms)
            .Concat(board.MaintenanceRooms)
            .Select(r => r.RoomId)
            .Distinct()
            .ToList();
        var activeStayIds = await db.CheckIns
            .AsNoTracking()
            .Where(s => s.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .Select(s => s.Id)
            .ToListAsync();

        // Query active turndown tasks (suppressed for Maintenance role)
        var turndownTasks = isMaintenance
            ? new List<HousekeepingTask>()
            : await db.HousekeepingTasks
                .AsNoTracking()
                .Where(t => roomIds.Contains(t.RoomId) && t.TaskType == HousekeepingTaskType.Turndown && t.Status != HousekeepingTaskStatus.Inspected && t.Status != HousekeepingTaskStatus.Cancelled)
                .OrderByDescending(t => t.Priority == HousekeepingPriority.High)
                .ThenBy(t => t.CreatedAt)
                .ToListAsync();

        // Departmental Guest Requests (Housekeeping for HK role, Engineering for Maintenance role)
        var deptRequests = await db.GuestServiceRequests
            .AsNoTracking()
            .Where(r => ((r.RoomId.HasValue && roomIds.Contains(r.RoomId.Value)) || (r.CheckInId.HasValue && activeStayIds.Contains(r.CheckInId.Value))) &&
                        (isMaintenance ? r.Department == "Engineering" : (r.Department == "Housekeeping" || User.IsInRole("Admin") || User.IsInRole("Manager"))) &&
                        GuestRequestStatus.ActiveStatuses.Contains(r.Status))
            .OrderBy(r => r.DueAt)
            .ToListAsync();

        ViewBag.TurndownTasks = turndownTasks;
        ViewBag.DepartmentGuestRequests = deptRequests;
        ViewBag.FilterTaskType = filterTaskType;
        ViewBag.FilterFloor = filterFloor;
        ViewBag.IsMaintenanceRole = isMaintenance;

        return View(board);
    }

    private static void ApplyBoardFilters(HousekeepingBoardViewModel board, string? filterTaskType, string? filterFloor)
    {
        if (!string.IsNullOrWhiteSpace(filterTaskType))
        {
            board.ActiveTasks.RemoveAll(t => !string.Equals(t.TaskType, filterTaskType, StringComparison.OrdinalIgnoreCase));
        }

        if (string.IsNullOrWhiteSpace(filterFloor) || !filterFloor.StartsWith("floor-", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!int.TryParse(filterFloor["floor-".Length..], out var floor))
        {
            return;
        }

        board.DirtyRooms.RemoveAll(r => r.Floor != floor);
        board.CleaningRooms.RemoveAll(r => r.Floor != floor);
        board.AwaitingInspectionRooms.RemoveAll(r => r.Floor != floor);
        board.CleanRooms.RemoveAll(r => r.Floor != floor);
        board.MaintenanceRooms.RemoveAll(r => r.Floor != floor);
        board.ActiveTasks.RemoveAll(t => !board.DirtyRooms.Concat(board.CleaningRooms)
            .Concat(board.AwaitingInspectionRooms)
            .Concat(board.CleanRooms)
            .Concat(board.MaintenanceRooms)
            .Any(r => r.RoomId == t.RoomId));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> TransitionRoomStatus(int roomId, string status, string? notes)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        // Inventory blocks and releases must follow the maintenance work order.
        if (CleaningStatus.OutOfInventory.Contains(status, StringComparer.OrdinalIgnoreCase) ||
            (string.Equals(status, CleaningStatus.Dirty, StringComparison.OrdinalIgnoreCase) &&
             CleaningStatus.OutOfInventory.Contains(await cleaningStatusService.GetStatusAsync(roomId), StringComparer.OrdinalIgnoreCase)))
        {
            TempData["ErrorMessage"] = "Use a maintenance work order to block or release room inventory.";
            return RedirectToAction(nameof(Index));
        }

        if (User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager"))
        {
            TempData["ErrorMessage"] = "Maintenance staff must use a work order to change room inventory.";
            return RedirectToAction(nameof(Index), new { filterTaskType = HousekeepingTaskType.Maintenance });
        }
        if (string.Equals(status, CleaningStatus.Clean, StringComparison.OrdinalIgnoreCase) &&
            !User.IsInRole("Admin") && !User.IsInRole("Manager"))
            return Forbid();

        var actor = User.Identity?.Name ?? "Staff";
        var err = await cleaningStatusService.TransitionStatusAsync(roomId, status, actor, notes, propertyId: propertyId);
        if (err != null)
        {
            TempData["ErrorMessage"] = err;
        }
        else
        {
            TempData["SuccessMessage"] = $"Room #{roomId} status updated to {status}.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CreateTask(int roomId, string taskType, string priority, string? notes,
        DateTime? blockStartDate = null, DateTime? blockEndDate = null)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        // Maintenance staff may only create Maintenance tasks
        if (User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager"))
        {
            taskType = HousekeepingTaskType.Maintenance;
        }

        var actor = User.Identity?.Name ?? "Staff";
        try
        {
            var task = await taskService.CreateTaskAsync(roomId, taskType, priority, actor, notes,
                propertyId, blockStartDate, blockEndDate);
            TempData["SuccessMessage"] = taskType == HousekeepingTaskType.Maintenance
                ? $"Maintenance request #{task.Id} submitted for manager approval."
                : $"Task #{task.Id} ({taskType}) created.";
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingWork, HotelEndpointTarget.HousekeepingTask, "taskId", RequireCurrentProperty = true, AlternativePermission = HotelPermissions.MaintenanceWork)]
    public async Task<IActionResult> AssignTask(int taskId, string attendant)
    {
        if (!await TaskBelongsToCurrentPropertyAsync(taskId)) return Forbid();
        if (User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager"))
        {
            var task = await db.HousekeepingTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId);
            if (task == null)
            {
                TempData["ErrorMessage"] = $"Task #{taskId} not found.";
                return RedirectToAction(nameof(Index), new { filterTaskType = HousekeepingTaskType.Maintenance });
            }

            if (task.TaskType != HousekeepingTaskType.Maintenance)
            {
                return Forbid();
            }
        }

        var actor = User.Identity?.Name ?? "Staff";
        var err = await taskService.AssignTaskAsync(taskId, attendant, actor);
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Task #{taskId} assigned to {attendant}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ReviewMaintenanceRequest(int taskId, bool approve)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var error = await taskService.ReviewMaintenanceRequestAsync(
            taskId, approve, User.Identity?.Name ?? "Staff", propertyId);
        if (error != null) TempData["ErrorMessage"] = error;
        else if (approve)
        {
            var scheduled = await db.MaintenanceRoomBlocks.AsNoTracking()
                .FirstOrDefaultAsync(b => b.HousekeepingTaskId == taskId && b.PropertyId == propertyId);
            TempData["SuccessMessage"] = scheduled == null
                ? $"Maintenance request #{taskId} approved. Room removed from inventory."
                : $"Maintenance request #{taskId} approved for {scheduled.StartDate:dd MMM}–{scheduled.EndDate:dd MMM}.";
        }
        else TempData["SuccessMessage"] = $"Maintenance request #{taskId} rejected.";
        return RedirectToAction(nameof(Index), new { filterTaskType = HousekeepingTaskType.Maintenance });
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingWork, HotelEndpointTarget.HousekeepingTask, "taskId", RequireCurrentProperty = true, AlternativePermission = HotelPermissions.MaintenanceWork)]
    public async Task<IActionResult> CompleteTask(int taskId, string? notes)
    {
        if (!await TaskBelongsToCurrentPropertyAsync(taskId)) return Forbid();
        var actor = User.Identity?.Name ?? "Staff";
        var task = await db.HousekeepingTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId);
        if (task != null && User.IsInRole("Maintenance") &&
            !User.IsInRole("Admin") && !User.IsInRole("Manager") &&
            task.TaskType != HousekeepingTaskType.Maintenance) return Forbid();
        if (task != null && User.IsInRole("Housekeeping") &&
            !User.IsInRole("Admin") && !User.IsInRole("Manager") &&
            task.TaskType == HousekeepingTaskType.Maintenance) return Forbid();
        var err = await taskService.CompleteCleaningTaskAsync(taskId, actor, notes);
        if (err != null) TempData["ErrorMessage"] = err;
        else if (task?.TaskType == HousekeepingTaskType.Maintenance) TempData["SuccessMessage"] = $"Maintenance task #{taskId} repaired. Room requires housekeeping inspection before release.";
        else TempData["SuccessMessage"] = $"Task #{taskId} completed and awaiting inspection.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingInspect, HotelEndpointTarget.HousekeepingTask, "taskId", RequireCurrentProperty = true)]
    public async Task<IActionResult> InspectTask(int taskId, bool passed, string? notes)
    {
        if (!await TaskBelongsToCurrentPropertyAsync(taskId)) return Forbid();
        var task = await db.HousekeepingTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId);
        if (task?.Status != HousekeepingTaskStatus.Completed)
        {
            TempData["ErrorMessage"] = "Only completed tasks can be inspected.";
            return RedirectToAction(nameof(Index));
        }
        var actor = User.Identity?.Name ?? "Staff";
        var err = await taskService.InspectTaskAsync(taskId, passed, actor, notes);
        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = passed ? $"Task #{taskId} approved. Room is Clean." : $"Task #{taskId} failed. Room returned to Dirty.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> UpdateTurndown(int taskId, string status, string? notes)
    {
        if (!await TaskBelongsToCurrentPropertyAsync(taskId)) return Forbid();
        var actor = User.Identity?.Name ?? "Staff";
        var task = await db.HousekeepingTasks.FindAsync(taskId);
        if (task == null)
        {
            TempData["ErrorMessage"] = "Turndown task not found.";
            return RedirectToAction(nameof(Index));
        }

        if (task.TaskType != HousekeepingTaskType.Turndown) return BadRequest("Only turndown tasks can use this action.");
        if (status is not (HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Declined or HousekeepingTaskStatus.Dnd))
            return BadRequest("Choose Completed, Declined or DND for a turndown task.");
        if (task.Status == status) return RedirectToAction(nameof(Index));
        if (task.Status is HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Declined or HousekeepingTaskStatus.Cancelled or HousekeepingTaskStatus.Inspected)
            return Conflict("This turndown task is already closed. Refresh the board.");
        task.Status = status;
        if (status == HousekeepingTaskStatus.Completed)
        {
            task.CompletedAt = DateTime.UtcNow;
            task.Notes = string.IsNullOrWhiteSpace(notes) ? "Turndown completed" : notes;
        }
        else if (status == HousekeepingTaskStatus.Declined)
        {
            task.CompletedAt = DateTime.UtcNow;
            task.Notes = string.IsNullOrWhiteSpace(notes) ? "Guest declined evening turndown service" : notes;
        }
        else if (status == HousekeepingTaskStatus.Dnd)
        {
            task.Notes = string.IsNullOrWhiteSpace(notes) ? "Room placed on Do Not Disturb (DND)" : notes;
        }

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Turndown for Room #{task.RoomName} marked as {status}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CreateTurndownAllOccupied()
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Staff";
        var occupiedStays = await db.CheckIns
            .Where(c => c.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == c.Id))
            .ToListAsync();

        int created = 0;
        foreach (var stay in occupiedStays)
        {
            var alreadyExists = await db.HousekeepingTasks
                .AnyAsync(t => t.RoomId == stay.RoomId && t.TaskType == HousekeepingTaskType.Turndown && t.Status != HousekeepingTaskStatus.Completed && t.Status != HousekeepingTaskStatus.Declined);

            if (!alreadyExists)
            {
                var room = await db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
                var isVip = await db.GuestProfiles.AnyAsync(p => p.MobileNo == stay.MobileNo && p.VipTier != GuestVipTier.Standard);
                var priority = isVip ? HousekeepingPriority.High : HousekeepingPriority.Normal;

                var task = new HousekeepingTask
                {
                    RoomId = stay.RoomId,
                    RoomName = room?.Name ?? $"Room #{stay.RoomId}",
                    TaskType = HousekeepingTaskType.Turndown,
                    Priority = priority,
                    Status = HousekeepingTaskStatus.Pending,
                    Notes = isVip ? "VIP Turndown: Luxury chocolates, aromatherapy mist, slippers placed" : "Evening turndown: water bedside, curtains drawn",
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actor
                };
                db.HousekeepingTasks.Add(task);
                created++;
            }
        }

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Generated evening turndown schedule for {created} occupied room(s).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> AcknowledgeGuestRequest(int requestId)
    {
        if (!await GuestRequestBelongsToCurrentPropertyAsync(requestId)) return Forbid();
        var request = await db.GuestServiceRequests.FindAsync(requestId);
        if (request == null)
        {
            TempData["ErrorMessage"] = "Request not found.";
            return RedirectToAction(nameof(Index));
        }

        var isMaintenance = User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager");
        var isHkOnly = User.IsInRole("Housekeeping") && !User.IsInRole("Admin") && !User.IsInRole("Manager");

        if (isMaintenance && request.Department != "Engineering") return Forbid();
        if (isHkOnly && request.Department != "Housekeeping") return Forbid();

        var actor = User.Identity?.Name ?? "Staff";
        var err = guestRequestService != null
            ? await guestRequestService.AcknowledgeAsync(requestId, actor)
            : null;

        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Department request #{requestId} acknowledged.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> AssignGuestRequest(int requestId, string attendant)
    {
        if (!await GuestRequestBelongsToCurrentPropertyAsync(requestId)) return Forbid();
        var request = await db.GuestServiceRequests.FindAsync(requestId);
        if (request == null)
        {
            TempData["ErrorMessage"] = "Request not found.";
            return RedirectToAction(nameof(Index));
        }

        var isMaintenance = User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager");
        var isHkOnly = User.IsInRole("Housekeeping") && !User.IsInRole("Admin") && !User.IsInRole("Manager");

        if (isMaintenance && request.Department != "Engineering") return Forbid();
        if (isHkOnly && request.Department != "Housekeeping") return Forbid();

        var actor = User.Identity?.Name ?? "Staff";
        var err = guestRequestService != null
            ? await guestRequestService.AssignAsync(requestId, attendant, actor)
            : null;

        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Department request #{requestId} assigned to {attendant}.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> StartGuestRequest(int requestId)
    {
        if (!await GuestRequestBelongsToCurrentPropertyAsync(requestId)) return Forbid();
        var request = await db.GuestServiceRequests.FindAsync(requestId);
        if (request == null)
        {
            TempData["ErrorMessage"] = "Request not found.";
            return RedirectToAction(nameof(Index));
        }

        var isMaintenance = User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager");
        var isHkOnly = User.IsInRole("Housekeeping") && !User.IsInRole("Admin") && !User.IsInRole("Manager");

        if (isMaintenance && request.Department != "Engineering") return Forbid();
        if (isHkOnly && request.Department != "Housekeeping") return Forbid();

        var actor = User.Identity?.Name ?? "Staff";
        var err = guestRequestService != null
            ? await guestRequestService.StartProgressAsync(requestId, actor)
            : null;

        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Department request #{requestId} marked in progress.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CompleteGuestRequest(int requestId, string? resolutionDetails)
    {
        if (!await GuestRequestBelongsToCurrentPropertyAsync(requestId)) return Forbid();
        var request = await db.GuestServiceRequests.FindAsync(requestId);
        if (request == null)
        {
            TempData["ErrorMessage"] = "Request not found.";
            return RedirectToAction(nameof(Index));
        }

        var isMaintenance = User.IsInRole("Maintenance") && !User.IsInRole("Admin") && !User.IsInRole("Manager");
        var isHkOnly = User.IsInRole("Housekeeping") && !User.IsInRole("Admin") && !User.IsInRole("Manager");

        if (isMaintenance && request.Department != "Engineering") return Forbid();
        if (isHkOnly && request.Department != "Housekeeping") return Forbid();

        var actor = User.Identity?.Name ?? "Staff";
        var err = guestRequestService != null
            ? await guestRequestService.CompleteAsync(requestId, resolutionDetails ?? "Completed by departmental team", actor)
            : null;

        if (err != null) TempData["ErrorMessage"] = err;
        else TempData["SuccessMessage"] = $"Department request #{requestId} completed.";

        return RedirectToAction(nameof(Index));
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

    private async Task<bool> TaskBelongsToCurrentPropertyAsync(int taskId)
    {
        if (tenantContext == null)
        {
            return false;
        }

        var propertyId = await GetCurrentPropertyIdAsync();
        return await db.HousekeepingTasks
            .AsNoTracking()
            .Join(db.Room.AsNoTracking(), t => t.RoomId, r => r.ID, (t, r) => new { t.Id, r.PropertyId })
            .AnyAsync(x => x.Id == taskId && x.PropertyId == propertyId);
    }

    private async Task<bool> GuestRequestBelongsToCurrentPropertyAsync(int requestId)
    {
        if (tenantContext == null)
        {
            return false;
        }

        var propertyId = await GetCurrentPropertyIdAsync();
        return await db.GuestServiceRequests
            .AsNoTracking()
            .AnyAsync(r => r.Id == requestId &&
                ((r.RoomId > 0 && db.Room.Any(room => room.ID == r.RoomId && room.PropertyId == propertyId)) ||
                 (r.CheckInId.HasValue && db.CheckIns.Any(stay => stay.Id == r.CheckInId.Value && stay.PropertyId == propertyId))));
    }
}
