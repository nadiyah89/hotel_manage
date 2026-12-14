using System.Security.Claims;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Dotnetdashboard.Application.DevelopmentDemo;

// Runs before the database-backed HousekeepingController is constructed.
// Its result renders the existing Razor view without changing the normal host.
public static class DemoHousekeepingMvc
{
    public static async Task<IActionResult> Handle(ResourceExecutingContext context, string action)
    {
        var c = context.HttpContext;
        var services = c.RequestServices;
        var sessions = services.GetRequiredService<DemoSessions>();
        var session = sessions.Require(c.User.FindFirstValue(DemoSessions.SessionClaim), true);
        var demo = services.GetRequiredService<DemoWorkspace>();
        if (action != "Index")
        {
            if (!HttpMethods.IsPost(c.Request.Method)) return new StatusCodeResult(405);
            try { await services.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c); }
            catch (AntiforgeryValidationException) { throw new DemoFault(400, "csrf", "Invalid Demo housekeeping form token."); }
            var form = await c.Request.ReadFormAsync();
            if (action is "TransitionRoomStatus" or "CreateTask")
            {
                if (!int.TryParse(form["roomId"], out var roomKey) || demo.ResolveRoomId(roomKey) is not string roomId)
                    throw new DemoFault(404, "room", "Demo room not found.");
                if (action == "TransitionRoomStatus")
                {
                    var status = form["status"].ToString();
                    var permission = status is "Clean" or "Dirty" ? HotelPermissions.HousekeepingInspect : HotelPermissions.HousekeepingWork;
                    DemoSessions.AuthorizeStaff(session, permission);
                    var next = status switch { "Cleaning" => "Cleaning", "Inspected" => "Inspected", "Clean" => "Ready", "Dirty" => "Dirty", _ => "" };
                    demo.TransitionRoomState(DemoSessions.StaffProperty, roomId, next, form["notes"].ToString());
                }
                else
                {
                    AuthorizeWork(session);
                    if (!string.IsNullOrWhiteSpace(form["blockStartDate"]) || !string.IsNullOrWhiteSpace(form["blockEndDate"]))
                        throw new DemoFault(409, "schedule", "Scheduled maintenance blocks are not available in this Demo workspace.");
                    var type = session.Role == HotelRoles.Maintenance ? HousekeepingTaskType.Maintenance : form["taskType"].ToString();
                    demo.CreateHousekeepingTask(DemoSessions.StaffProperty, roomId, type,
                        form["priority"].ToString(), form["notes"].ToString());
                }
            }
            else
            {
                if (!int.TryParse(form["taskId"], out var taskKey) || demo.ResolveHousekeepingTaskId(taskKey) is not string taskId)
                    throw new DemoFault(404, "task", "Demo housekeeping task not found.");
                var task = demo.HousekeepingTasks(DemoSessions.StaffProperty).Single(t => t.Id == taskId);
                switch (action)
                {
                    case "AssignTask":
                        AuthorizeWork(session, task.TaskType);
                        demo.AssignHousekeepingTask(DemoSessions.StaffProperty, taskId, form["attendant"].ToString());
                        break;
                    case "ReviewMaintenanceRequest":
                        DemoSessions.AuthorizeStaff(session, HotelPermissions.MaintenanceApprove);
                        demo.ReviewHousekeepingMaintenance(DemoSessions.StaffProperty, taskId,
                            bool.TryParse(form["approve"], out var approve) && approve);
                        break;
                    case "CompleteTask":
                        AuthorizeWork(session, task.TaskType);
                        demo.CompleteHousekeepingTask(DemoSessions.StaffProperty, taskId, form["notes"].ToString());
                        break;
                    case "InspectTask":
                        DemoSessions.AuthorizeStaff(session, HotelPermissions.HousekeepingInspect);
                        demo.InspectHousekeepingTask(DemoSessions.StaffProperty, taskId,
                            bool.TryParse(form["passed"], out var passed) && passed, form["notes"].ToString(), session.Role);
                        break;
                    default: return new StatusCodeResult(409);
                }
            }
            return new RedirectToActionResult("Index", "Housekeeping", null);
        }
        AuthorizeWork(session);
        var property = demo.Properties().Single(x => x.Id == DemoSessions.StaffProperty);
        var bookings = demo.Reservations(property.Id);
        var board = new HousekeepingBoardViewModel { TotalRooms = demo.RoomStates(property.Id).Length };
        foreach (var room in demo.RoomStates(property.Id))
        {
            var category = property.Rooms.Single(x => x.RoomIds.Contains(room.RoomId));
            var number = room.RoomId.Split('-').Last();
            var row = new HousekeepingRoomStatusViewModel
            {
                RoomId = demo.NumericKey(room.RoomId), RoomName = number, RoomType = category.Name,
                Floor = int.TryParse(number, out var n) ? n / 100 : 1,
                CleaningStatus = room.Status == "Ready" ? "Clean" : room.Status,
                IsOccupied = bookings.Any(b => b.Status == "Checked in" && b.AssignedRooms.Contains(room.RoomId)),
                IsMaintenance = room.Status == "Blocked", Notes = room.Note
            };
            switch (room.Status)
            {
                case "Dirty": board.DirtyRooms.Add(row); break;
                case "Cleaning": board.CleaningRooms.Add(row); break;
                case "Inspected": board.AwaitingInspectionRooms.Add(row); break;
                case "Blocked": board.MaintenanceRooms.Add(row); break;
                default: board.CleanRooms.Add(row); break;
            }
        }
        foreach (var task in demo.HousekeepingTasks(property.Id).Where(t => t.Status is not (HousekeepingTaskStatus.Inspected or HousekeepingTaskStatus.Declined or HousekeepingTaskStatus.Cancelled)))
            board.ActiveTasks.Add(new HousekeepingTaskViewModel
            {
                TaskId = demo.NumericKey(task.Id), RoomId = demo.NumericKey(task.RoomId),
                RoomName = task.RoomId.Split('-').Last(), TaskType = task.TaskType, Priority = task.Priority,
                Status = task.Status, AssignedTo = task.AssignedTo, Notes = task.Notes,
                CreatedAt = task.CreatedAt.UtcDateTime, StartedAt = task.StartedAt?.UtcDateTime,
                CompletedAt = task.CompletedAt?.UtcDateTime, InspectedAt = task.InspectedAt?.UtcDateTime,
                InspectedBy = task.InspectedBy, InspectionPassed = task.InspectionPassed
            });
        var data = new ViewDataDictionary<HousekeepingBoardViewModel>(
            services.GetRequiredService<IModelMetadataProvider>(), context.ModelState) { Model = board };
        data["TurndownTasks"] = new List<Dotnetdashboard.Domain.Operations.HousekeepingTask>();
        data["IsMaintenanceRole"] = session.Role == HotelRoles.Maintenance;
        return new ViewResult
        {
            ViewName = "~/Views/Housekeeping/Index.cshtml", ViewData = data,
            TempData = new TempDataDictionary(c, services.GetRequiredService<ITempDataProvider>())
        };
    }

    private static void AuthorizeWork(DemoSession session, string? taskType = null)
    {
        if (session.Role == HotelRoles.Maintenance)
        {
            if (taskType != null && taskType != HousekeepingTaskType.Maintenance)
                throw new DemoFault(403, "task", "Maintenance staff can only work on maintenance tasks.");
            DemoSessions.AuthorizeStaff(session, HotelPermissions.MaintenanceWork);
        }
        else
        {
            if (taskType == HousekeepingTaskType.Maintenance && session.Role == HotelRoles.Housekeeping)
                throw new DemoFault(403, "task", "Housekeeping staff cannot complete maintenance work.");
            DemoSessions.AuthorizeStaff(session, HotelPermissions.HousekeepingWork);
        }
    }
}
