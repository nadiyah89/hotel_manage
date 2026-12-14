using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers.Api;

[ApiController]
[Route("api/v1/staff")]
[Authorize(AuthenticationSchemes = StaffMobileAuthentication.Scheme,
    Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping")]
public sealed class StaffMobileApiController(
    ApplicationDbContext db,
    UserManager<ApplicationUsers> userManager,
    HousekeepingTaskService taskService,
    RoomCleaningStatusService cleaningStatusService) : ControllerBase
{
    public sealed record InspectionRequest(bool Passed, string? Notes);
    public sealed record CompletionRequest(string? Notes);
    private sealed record PropertyOption(int Id, string Name);

    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await GetActiveUserAsync();
        if (user == null) return Unauthorized();
        var properties = await GetAllowedPropertiesAsync(user);
        if (properties.Count == 0) return Forbid(StaffMobileAuthentication.Scheme);
        var roles = await userManager.GetRolesAsync(user);
        return Ok(new
        {
            userId = user.Id,
            displayName = user.Name ?? user.UserName ?? "Staff",
            roles,
            properties,
            defaultPropertyId = properties.Any(p => p.Id == user.LastSelectedPropertyId)
                ? user.LastSelectedPropertyId : properties[0].Id
        });
    }

    [HttpGet("dashboard")]
    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.Property, "propertyId", AlternativePermission = HotelPermissions.HousekeepingWork, AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> Dashboard([FromQuery] int propertyId)
    {
        if (!await CanAccessPropertyAsync(propertyId)) return Forbid(StaffMobileAuthentication.Scheme);
        var board = await taskService.GetHousekeepingBoardAsync(propertyId);
        var today = DateTime.Today;
        var arrivals = await db.GuestBookings.CountAsync(b => b.PropertyId == propertyId && b.CheckInDate.Date == today
            && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending));
        var departures = await db.CheckIns.CountAsync(s => s.PropertyId == propertyId && s.CheckOutDate.Date == today
            && !db.StayDepartures.Any(d => d.CheckInId == s.Id));
        return Ok(new
        {
            propertyId,
            businessDate = today,
            arrivals,
            departures,
            totalRooms = board.TotalRooms,
            dirtyRooms = board.DirtyCount,
            cleaningRooms = board.CleaningCount,
            awaitingInspection = board.AwaitingInspectionCount,
            activeTasks = board.ActiveTasks.Count
        });
    }

    [HttpGet("arrivals")]
    [Authorize(AuthenticationSchemes = StaffMobileAuthentication.Scheme,
        Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk")]
    [HotelScopedEndpoint(HotelPermissions.ReservationsRead, HotelEndpointTarget.Property, "propertyId", AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> Arrivals([FromQuery] int propertyId, [FromQuery] DateTime? date = null)
    {
        if (!await CanAccessPropertyAsync(propertyId)) return Forbid(StaffMobileAuthentication.Scheme);
        var day = (date ?? DateTime.Today).Date;
        var arrivals = await db.GuestBookings.AsNoTracking()
            .Where(b => b.PropertyId == propertyId && b.CheckInDate.Date == day
                && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending))
            .OrderBy(b => b.CheckInDate)
            .ThenBy(b => b.Id)
            .Take(100)
            .Select(b => new { b.Id, b.GuestName, b.CheckInDate, b.CheckOutDate,
                b.RoomCategoryId, b.AssignedRoomId, b.AssignedRoomName, b.Status })
            .ToListAsync();
        return Ok(new { propertyId, date = day, items = arrivals });
    }

    [HttpGet("rooms")]
    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.Property, "propertyId", AlternativePermission = HotelPermissions.HousekeepingWork, AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> Rooms([FromQuery] int propertyId)
    {
        if (!await CanAccessPropertyAsync(propertyId)) return Forbid(StaffMobileAuthentication.Scheme);
        var board = await taskService.GetHousekeepingBoardAsync(propertyId);
        var rooms = board.DirtyRooms.Concat(board.CleaningRooms)
            .Concat(board.AwaitingInspectionRooms).Concat(board.CleanRooms)
            .Concat(board.MaintenanceRooms)
            .OrderBy(r => r.Floor).ThenBy(r => r.RoomName)
            .Select(r => new { r.RoomId, r.RoomName, r.RoomType, r.Floor,
                r.CleaningStatus, r.IsOccupied, r.IsMaintenance, r.AssignedAttendant });
        return Ok(new { propertyId, items = rooms });
    }

    [HttpGet("housekeeping/tasks")]
    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.Property, "propertyId", AlternativePermission = HotelPermissions.HousekeepingWork, AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> Tasks([FromQuery] int propertyId, [FromQuery] string? scope = null)
    {
        if (!await CanAccessPropertyAsync(propertyId)) return Forbid(StaffMobileAuthentication.Scheme);
        var user = await GetActiveUserAsync();
        if (user == null) return Unauthorized();
        var board = await taskService.GetHousekeepingBoardAsync(propertyId);
        var canManage = await CanManageTasksAsync(propertyId);
        var canWork = await HasPropertyPermissionAsync(propertyId, HotelPermissions.HousekeepingWork);
        var tasks = board.ActiveTasks.AsEnumerable();
        if (string.Equals(scope, "mine", StringComparison.OrdinalIgnoreCase))
        {
            tasks = tasks.Where(t => IsAssignedTo(t.AssignedTo, user));
        }
        return Ok(new { propertyId, items = tasks.Select(t => new { t.TaskId, t.RoomId, t.RoomName,
            t.TaskType, t.Priority, t.Status, t.AssignedTo, t.CreatedAt, t.StartedAt,
            canStart = canWork && t.TaskType != HousekeepingTaskType.Maintenance && t.Status == HousekeepingTaskStatus.Pending
                && (canManage || string.IsNullOrWhiteSpace(t.AssignedTo) || IsAssignedTo(t.AssignedTo, user)),
            canComplete = canWork && t.TaskType != HousekeepingTaskType.Maintenance && t.Status == HousekeepingTaskStatus.InProgress
                && (canManage || IsAssignedTo(t.AssignedTo, user)),
            canInspect = canManage && t.Status == HousekeepingTaskStatus.Completed
        }).ToList() });
    }

    [HttpPost("housekeeping/tasks/{id:int}/start")]
    [Authorize(AuthenticationSchemes = StaffMobileAuthentication.Scheme,
        Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,Housekeeping")]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingWork, HotelEndpointTarget.HousekeepingTask, "id", ExpectedPropertyArgument = "propertyId", AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> StartTask(int id, [FromQuery] int propertyId)
    {
        var (user, task) = await GetAuthorizedTaskAsync(propertyId, id);
        if (user == null) return Unauthorized();
        if (task == null) return NotFound();
        if (task.TaskType == HousekeepingTaskType.Maintenance) return Forbid(StaffMobileAuthentication.Scheme);
        if (!await CanManageTasksAsync(propertyId) && !string.IsNullOrWhiteSpace(task.AssignedTo) && !IsAssignedTo(task.AssignedTo, user)) return Forbid(StaffMobileAuthentication.Scheme);
        if (task.Status == HousekeepingTaskStatus.InProgress && IsAssignedTo(task.AssignedTo, user)) return await TaskResultAsync(task);
        if (task.Status != HousekeepingTaskStatus.Pending) return Conflict(new { message = "Task is no longer pending." });
        var error = await taskService.AssignTaskAsync(id, AssignmentKey(user), DisplayName(user));
        if (error != null) return Conflict(new { message = error });
        return await TaskResultAsync(task);
    }

    [HttpPost("housekeeping/tasks/{id:int}/complete")]
    [Authorize(AuthenticationSchemes = StaffMobileAuthentication.Scheme,
        Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,Housekeeping")]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingWork, HotelEndpointTarget.HousekeepingTask, "id", ExpectedPropertyArgument = "propertyId", AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> CompleteTask(int id, [FromQuery] int propertyId, [FromBody] CompletionRequest? request)
    {
        var (user, task) = await GetAuthorizedTaskAsync(propertyId, id);
        if (user == null) return Unauthorized();
        if (task == null) return NotFound();
        if (task.TaskType == HousekeepingTaskType.Maintenance) return Forbid(StaffMobileAuthentication.Scheme);
        if (!await CanManageTasksAsync(propertyId) && !IsAssignedTo(task.AssignedTo, user)) return Forbid(StaffMobileAuthentication.Scheme);
        if (task.Status == HousekeepingTaskStatus.Completed) return await TaskResultAsync(task);
        if (task.Status != HousekeepingTaskStatus.InProgress) return Conflict(new { message = "Start this task before completing it." });
        var error = await taskService.CompleteCleaningTaskAsync(id, DisplayName(user), request?.Notes);
        if (error != null) return Conflict(new { message = error });
        return await TaskResultAsync(task);
    }

    [HttpPost("housekeeping/tasks/{id:int}/inspect")]
    [Authorize(AuthenticationSchemes = StaffMobileAuthentication.Scheme,
        Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager")]
    [HotelScopedEndpoint(HotelPermissions.HousekeepingInspect, HotelEndpointTarget.HousekeepingTask, "id", ExpectedPropertyArgument = "propertyId", AuthenticationScheme = StaffMobileAuthentication.Scheme)]
    public async Task<IActionResult> InspectTask(int id, [FromQuery] int propertyId, [FromBody] InspectionRequest request)
    {
        var (user, task) = await GetAuthorizedTaskAsync(propertyId, id);
        if (user == null) return Unauthorized();
        if (task == null) return NotFound();
        if (task.Status == HousekeepingTaskStatus.Inspected && request.Passed) return await TaskResultAsync(task);
        if (task.Status != HousekeepingTaskStatus.Completed) return Conflict(new { message = "Only completed tasks can be inspected." });
        var error = await taskService.InspectTaskAsync(id, request.Passed, DisplayName(user), request.Notes);
        if (error != null) return Conflict(new { message = error });
        return await TaskResultAsync(task);
    }

    private async Task<IActionResult> TaskResultAsync(HousekeepingTask task)
    {
        var roomStatus = await cleaningStatusService.GetStatusAsync(task.RoomId);
        return Ok(new { taskId = task.Id, taskStatus = task.Status, roomId = task.RoomId, roomStatus });
    }

    private async Task<(ApplicationUsers? User, HousekeepingTask? Task)> GetAuthorizedTaskAsync(int propertyId, int taskId)
    {
        var user = await GetActiveUserAsync();
        if (user == null || !await CanAccessPropertyAsync(propertyId)) return (user, null);
        var task = await db.HousekeepingTasks.Include(t => t.Room)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.Room != null && t.Room.PropertyId == propertyId);
        return (user, task);
    }

    private async Task<bool> CanAccessPropertyAsync(int propertyId)
    {
        var user = await GetActiveUserAsync();
        if (user == null) return false;
        var properties = await GetAllowedPropertiesAsync(user);
        return properties.Any(p => p.Id == propertyId);
    }

    private async Task<ApplicationUsers?> GetActiveUserAsync()
    {
        var user = await userManager.GetUserAsync(User);
        return user?.status == "1" ? user : null;
    }

    private async Task<List<PropertyOption>> GetAllowedPropertiesAsync(ApplicationUsers user)
    {
        if (!HotelAuthorizationRules.TryActor(User, out var actor) || actor != user.Id) return [];
        var snapshot = await HttpContext.RequestServices.GetRequiredService<IHotelAuthorizationSource>().ReadAsync(User, HttpContext.RequestAborted);
        if (snapshot.ActorId != actor) return [];
        return snapshot.Properties.Where(p => p.IsActive && snapshot.Organizations.Any(o => o.Id == p.OrganizationId && o.IsActive))
            .Where(p => HotelAuthorizationRules.Has(snapshot, HotelPermissions.RoomsRead,
                HotelAuthorizationScope.Property(p.OrganizationId, p.Id)) ||
            HotelAuthorizationRules.Has(snapshot, HotelPermissions.HousekeepingWork, HotelAuthorizationScope.Property(p.OrganizationId, p.Id)))
            .OrderBy(p => p.Name).Select(p => new PropertyOption(p.Id, p.Name)).ToList();
    }

    private Task<bool> CanManageTasksAsync(int propertyId) => HasPropertyPermissionAsync(propertyId, HotelPermissions.HousekeepingInspect);

    private async Task<bool> HasPropertyPermissionAsync(int propertyId, string permission)
    {
        var resource = await db.HotelProperties.AsNoTracking().Where(p => p.Id == propertyId)
            .Select(p => new HotelAuthorizationScope(HotelScopeKind.Property, p.TenantId, p.Id)).SingleOrDefaultAsync();
        return resource != null && await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
            .HasAsync(User, permission, resource, HttpContext.RequestAborted);
    }

    private static string DisplayName(ApplicationUsers user) => user.Name ?? user.UserName ?? user.Email ?? "Staff";
    private static string AssignmentKey(ApplicationUsers user) => user.UserName ?? user.Email ?? user.Id;
    private static bool IsAssignedTo(string assignedTo, ApplicationUsers user) =>
        !string.IsNullOrWhiteSpace(assignedTo) &&
        (string.Equals(assignedTo, user.UserName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(assignedTo, user.Email, StringComparison.OrdinalIgnoreCase));
}
