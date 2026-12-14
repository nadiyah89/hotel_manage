using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoHousekeepingTask(string Id, string PropertyId, string RoomId, string TaskType,
    string Priority, string Status, string AssignedTo, string Notes, DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt = null, DateTimeOffset? CompletedAt = null,
    DateTimeOffset? InspectedAt = null, bool? InspectionPassed = null,
    string? InspectedBy = null, string? WorkOrderId = null);

public sealed partial class DemoWorkspace
{
    private readonly Dictionary<string, DemoHousekeepingTask> housekeepingTasks = new(StringComparer.Ordinal);

    public DemoHousekeepingTask[] HousekeepingTasks(string property)
    {
        lock (gate) return housekeepingTasks.Values.Where(t => t.PropertyId == property).ToArray();
    }

    public string? ResolveHousekeepingTaskId(int key)
    {
        lock (gate) return housekeepingTasks.Keys.FirstOrDefault(id => NumericKey(id) == key);
    }

    public DemoHousekeepingTask CreateHousekeepingTask(string property, string roomId, string type,
        string priority, string? notes)
    {
        lock (gate)
        {
            if (!RoomStates(property).Any(r => r.RoomId == roomId))
                throw new DemoFault(404, "room", "Demo room not found in this property.");
            if (!HousekeepingTaskType.All.Contains(type) || !HousekeepingPriority.All.Contains(priority) ||
                (notes?.Length ?? 0) > 500)
                throw new DemoFault(400, "task", "Choose an existing task type and priority; notes must be at most 500 characters.");
            if (type == HousekeepingTaskType.Turndown &&
                !reservations.Values.Any(b => b.Stay.PropertyId == property && b.Status == "Checked in" && b.AssignedRooms.Contains(roomId)))
                throw new DemoFault(409, "stay", "Turndown requires an occupied Demo room.");
            if (housekeepingTasks.Values.Any(t => t.RoomId == roomId && t.TaskType == type &&
                    t.Status is not (HousekeepingTaskStatus.Inspected or HousekeepingTaskStatus.Cancelled or
                        HousekeepingTaskStatus.Declined or HousekeepingTaskStatus.Completed)))
                throw new DemoFault(409, "task", "An active Demo task of this type already exists for this room.");
            var workOrderId = type == HousekeepingTaskType.Maintenance
                ? OpenWorkOrder(property, roomId, string.IsNullOrWhiteSpace(notes) ? "Demo maintenance request" : notes.Trim()).Id
                : null;
            var task = new DemoHousekeepingTask(Id(), property, roomId, type, priority,
                HousekeepingTaskStatus.Pending, "", notes?.Trim() ?? "", Now, WorkOrderId: workOrderId);
            housekeepingTasks.Add(task.Id, task);
            return task;
        }
    }

    public DemoHousekeepingTask AssignHousekeepingTask(string property, string id, string attendant)
    {
        lock (gate)
        {
            var task = FindHousekeepingTask(property, id);
            if (task.Status is HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Inspected or
                HousekeepingTaskStatus.Cancelled or HousekeepingTaskStatus.Declined)
                throw new DemoFault(409, "task", "Closed Demo task cannot be assigned.");
            if (task.TaskType == HousekeepingTaskType.Maintenance && task.Status == HousekeepingTaskStatus.Pending)
                throw new DemoFault(409, "task", "Manager approval is required before maintenance assignment.");
            if (string.IsNullOrWhiteSpace(attendant) || attendant.Length > 120)
                throw new DemoFault(400, "attendant", "Enter an attendant name of 1–120 characters.");
            task = task with { AssignedTo = attendant.Trim(), Status = HousekeepingTaskStatus.InProgress,
                StartedAt = task.StartedAt ?? Now };
            housekeepingTasks[id] = task;
            return task;
        }
    }

    public DemoHousekeepingTask ReviewHousekeepingMaintenance(string property, string id, bool approve)
    {
        lock (gate)
        {
            var task = FindHousekeepingTask(property, id);
            if (task.TaskType != HousekeepingTaskType.Maintenance || task.Status != HousekeepingTaskStatus.Pending || task.WorkOrderId == null)
                throw new DemoFault(409, "task", "Only a pending Demo maintenance request can be reviewed.");
            if (approve) TransitionWorkOrder(property, task.WorkOrderId, "Approved");
            task = task with { Status = approve ? HousekeepingTaskStatus.Approved : HousekeepingTaskStatus.Declined };
            housekeepingTasks[id] = task;
            return task;
        }
    }

    public DemoHousekeepingTask CompleteHousekeepingTask(string property, string id, string? notes)
    {
        lock (gate)
        {
            var task = FindHousekeepingTask(property, id);
            if (task.Status is not (HousekeepingTaskStatus.Pending or HousekeepingTaskStatus.Approved or HousekeepingTaskStatus.InProgress))
                throw new DemoFault(409, "task", "Only an open Demo task can be completed.");
            if ((notes?.Length ?? 0) > 500) throw new DemoFault(400, "notes", "Demo task notes exceed 500 characters.");
            if (task.TaskType == HousekeepingTaskType.Maintenance)
            {
                if (task.WorkOrderId == null || task.Status == HousekeepingTaskStatus.Pending)
                    throw new DemoFault(409, "task", "Maintenance requires manager approval.");
                TransitionWorkOrder(property, task.WorkOrderId, "Resolved");
            }
            else if (task.TaskType != HousekeepingTaskType.Turndown)
            {
                var room = RoomState(task.RoomId);
                if (room.Status == "Dirty") TransitionRoomState(property, task.RoomId, "Cleaning", notes);
                if (RoomState(task.RoomId).Status == "Cleaning") TransitionRoomState(property, task.RoomId, "Inspected", notes);
            }
            task = task with { Status = HousekeepingTaskStatus.Completed, CompletedAt = Now,
                Notes = string.IsNullOrWhiteSpace(notes) ? task.Notes : notes.Trim() };
            housekeepingTasks[id] = task;
            return task;
        }
    }

    public DemoHousekeepingTask InspectHousekeepingTask(string property, string id, bool passed, string? notes, string inspector)
    {
        lock (gate)
        {
            var task = FindHousekeepingTask(property, id);
            if (task.Status != HousekeepingTaskStatus.Completed || task.TaskType is HousekeepingTaskType.Maintenance or HousekeepingTaskType.Turndown)
                throw new DemoFault(409, "task", "Only a completed cleaning task can be inspected.");
            TransitionRoomState(property, task.RoomId, passed ? "Ready" : "Dirty", notes);
            task = task with { Status = HousekeepingTaskStatus.Inspected, InspectedAt = Now,
                InspectionPassed = passed, InspectedBy = inspector,
                Notes = string.IsNullOrWhiteSpace(notes) ? task.Notes : notes.Trim() };
            housekeepingTasks[id] = task;
            return task;
        }
    }

    private DemoHousekeepingTask FindHousekeepingTask(string property, string id) =>
        housekeepingTasks.TryGetValue(id, out var task) && task.PropertyId == property
            ? task : throw new DemoFault(404, "task", "Demo housekeeping task not found in this property.");
}
