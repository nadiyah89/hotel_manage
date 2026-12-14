using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Housekeeping;

/// <summary>
/// Operational backend service for managing real-world hotel housekeeping tasks,
/// attendant assignment, turnaround times, and quality inspection workflows.
/// </summary>
public class HousekeepingTaskService(
    ApplicationDbContext db,
    RoomCleaningStatusService cleaningStatusService,
    HotelAuditService auditService,
    ILogger<HousekeepingTaskService> logger,
    Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null)
{
    /// <summary>
    /// Creates a housekeeping task with assignment and structured error handling.
    /// </summary>
    public async Task<(HousekeepingTask? Task, string? Error)> CreateTaskAsync(
        int roomId,
        string taskType,
        string priority,
        string? assignedTo,
        string? notes,
        string actor,
        int? propertyId = null,
        DateTime? blockStartDate = null,
        DateTime? blockEndDate = null)
    {
        var roomQuery = db.Room.AsQueryable();
        if (propertyId.HasValue)
        {
            roomQuery = roomQuery.Where(r => r.PropertyId == propertyId.Value);
        }

        var room = await roomQuery.FirstOrDefaultAsync(r => r.ID == roomId);
        if (room == null)
            return (null, $"Room #{roomId} not found.");

        if (!HousekeepingTaskType.All.Contains(taskType, StringComparer.OrdinalIgnoreCase))
            return (null, "Select a valid task type.");
        if (!HousekeepingPriority.All.Contains(priority, StringComparer.OrdinalIgnoreCase))
            return (null, "Select a valid priority.");
        if (taskType == HousekeepingTaskType.Maintenance && string.IsNullOrWhiteSpace(notes))
            return (null, "Describe the maintenance issue before submitting it.");
        if (blockStartDate.HasValue != blockEndDate.HasValue)
            return (null, "Enter both the start and end dates for a scheduled maintenance block.");
        if (blockStartDate.HasValue && taskType != HousekeepingTaskType.Maintenance)
            return (null, "Only maintenance requests can schedule a room block.");
        if (blockStartDate.HasValue &&
            (blockStartDate.Value.Date < DateTime.UtcNow.Date || blockEndDate!.Value.Date <= blockStartDate.Value.Date))
            return (null, "Scheduled maintenance needs a future start date and an end date after it.");
        if (taskType == HousekeepingTaskType.Maintenance && await db.HousekeepingTasks.AnyAsync(t =>
                t.RoomId == roomId && t.TaskType == HousekeepingTaskType.Maintenance &&
                (t.Status == HousekeepingTaskStatus.Pending || t.Status == HousekeepingTaskStatus.Approved || t.Status == HousekeepingTaskStatus.InProgress)))
            return (null, "This room already has an open maintenance request.");

        var task = new HousekeepingTask
        {
            RoomId = roomId,
            RoomName = room.Name,
            TaskType = taskType,
            Priority = priority,
            Status = HousekeepingTaskStatus.Pending,
            AssignedTo = assignedTo?.Trim() ?? string.Empty,
            Notes = notes?.Trim() ?? string.Empty,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = string.IsNullOrWhiteSpace(actor) ? "System" : actor
        };

        if (blockStartDate.HasValue)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.HousekeepingTasks.Add(task);
            await db.SaveChangesAsync();
            db.MaintenanceRoomBlocks.Add(new MaintenanceRoomBlock
            {
                HousekeepingTaskId = task.Id,
                PropertyId = room.PropertyId,
                RoomId = roomId,
                StartDate = blockStartDate.Value.Date,
                EndDate = blockEndDate!.Value.Date
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        else
        {
            db.HousekeepingTasks.Add(task);
            await db.SaveChangesAsync();
        }

        await auditService.LogAsync(
            nameof(HousekeepingTask),
            task.Id.ToString(),
            "HousekeepingTaskCreated",
            actor,
            new { RoomId = roomId, Type = taskType, Priority = priority, AssignedTo = assignedTo });

        logger.LogInformation("[SharannOS Housekeeping] Task #{TaskId} ({Type}) created for Room {RoomId} with {Priority} priority by {Actor}.",
            task.Id, taskType, roomId, priority, actor);

        return (task, null);
    }

    /// <summary>
    /// Creates a housekeeping task for a given room.
    /// </summary>
    public async Task<HousekeepingTask> CreateTaskAsync(
        int roomId,
        string taskType,
        string priority,
        string actor,
        string? notes = null,
        int? propertyId = null,
        DateTime? blockStartDate = null,
        DateTime? blockEndDate = null)
    {
        var (task, error) = await CreateTaskAsync(roomId, taskType, priority, null, notes, actor,
            propertyId, blockStartDate, blockEndDate);
        if (error != null)
            throw new InvalidOperationException(error);
        return task!;
    }

    public async Task<string?> ReviewMaintenanceRequestAsync(int taskId, bool approve, string actor, int propertyId)
    {
        var task = await db.HousekeepingTasks.Include(t => t.Room)
            .FirstOrDefaultAsync(t => t.Id == taskId && t.Room != null && t.Room.PropertyId == propertyId);
        if (task == null || task.TaskType != HousekeepingTaskType.Maintenance)
            return "Maintenance request not found for this property.";
        if (task.Status != HousekeepingTaskStatus.Pending)
            return "This maintenance request has already been reviewed.";

        if (!approve)
        {
            task.Status = HousekeepingTaskStatus.Cancelled;
            await db.SaveChangesAsync();
            await auditService.LogAsync(nameof(HousekeepingTask), taskId.ToString(),
                "MaintenanceRequestRejected", actor, new { task.RoomId, propertyId });
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var room = task.Room!;
        var currentStatus = await cleaningStatusService.GetStatusAsync(room.ID);
        var scheduledBlock = await db.MaintenanceRoomBlocks
            .FirstOrDefaultAsync(b => b.HousekeepingTaskId == taskId && b.PropertyId == propertyId);
        if (scheduledBlock != null)
        {
            if (CleaningStatus.IsOutOfInventory(currentStatus))
                return "This room is already blocked from inventory.";
            if (scheduledBlock.EndDate <= DateTime.UtcNow.Date)
                return "This maintenance window has passed. Submit a new request with current dates.";
            if (await db.CheckIns.AnyAsync(s => s.RoomId == room.ID &&
                    !db.StayDepartures.Any(d => d.CheckInId == s.Id) &&
                    s.CheckOutDate > scheduledBlock.StartDate))
                return "Move or depart the active stay before blocking this room.";
            if (await db.GuestBookings.AnyAsync(b =>
                    (b.RoomId == room.ID || b.AssignedRoomId == room.ID) &&
                    (b.Status == "Pending" || b.Status == "Confirmed" || b.Status == "Checked in") &&
                    b.CheckOutDate > scheduledBlock.StartDate))
                return "Reassign this room's upcoming reservations before approving maintenance.";

            scheduledBlock.ApprovedAtUtc = DateTime.UtcNow;
            scheduledBlock.ApprovedBy = actor;
            if (room.RoomCategoryId.HasValue)
            {
                var categoryId = room.RoomCategoryId.Value;
                var categoryName = await db.RoomCategories.AsNoTracking()
                    .Where(c => c.Id == categoryId && c.PropertyId == propertyId)
                    .Select(c => c.CategoryName).FirstOrDefaultAsync();
                var lastCommitment = scheduledBlock.EndDate;
                var bookingEnds = await db.GuestBookings.AsNoTracking()
                    .Where(b => b.PropertyId == propertyId &&
                        (b.RoomCategoryId == categoryId ||
                         (b.AssignedRoomId.HasValue && db.Room.Any(r => r.ID == b.AssignedRoomId && r.RoomCategoryId == categoryId)) ||
                         (b.RoomId.HasValue && db.Room.Any(r => r.ID == b.RoomId && r.RoomCategoryId == categoryId))) &&
                        (b.Status == "Pending" || b.Status == "Confirmed") &&
                        b.CheckOutDate > scheduledBlock.StartDate)
                    .Select(b => b.CheckOutDate).ToListAsync();
                var holdEnds = await db.InventoryHolds.AsNoTracking()
                    .Where(h => h.PropertyId == propertyId && h.RoomCategoryId == categoryId &&
                        h.Status == Dotnetdashboard.Domain.Reservations.InventoryHold.Active &&
                        h.ExpiresAtUtc > DateTime.UtcNow && h.CheckOutDate > scheduledBlock.StartDate)
                    .Select(h => h.CheckOutDate).ToListAsync();
                var stayEnds = await db.CheckIns.AsNoTracking()
                    .Where(s => s.PropertyId == propertyId &&
                        db.Room.Any(r => r.ID == s.RoomId && r.RoomCategoryId == categoryId) &&
                        !db.StayDepartures.Any(d => d.CheckInId == s.Id) &&
                        s.CheckOutDate > scheduledBlock.StartDate)
                    .Select(s => s.CheckOutDate).ToListAsync();
                var eventBlockEnds = await db.EventRoomBlocks.AsNoTracking()
                    .Where(b => !b.IsReleased && b.CutoffDate >= DateTime.UtcNow.Date &&
                        b.EndDate > scheduledBlock.StartDate &&
                        ((b.PropertyId == propertyId && b.RoomCategoryId == categoryId) ||
                         (b.PropertyId == null && b.RoomCategoryId == null && b.RoomType == categoryName)))
                    .Select(b => b.EndDate).ToListAsync();
                foreach (var end in bookingEnds.Concat(holdEnds).Concat(stayEnds).Concat(eventBlockEnds))
                    if (end.Date > lastCommitment) lastCommitment = end.Date;

                await db.SaveChangesAsync();
                var inventory = await new RoomAvailabilityService(db).CheckCategoryAvailabilityAsync(
                    categoryId, propertyId, scheduledBlock.StartDate, lastCommitment);
                if (inventory.TotalRoomsCount == 0 || inventory.OccupiedOrReservedCount > inventory.TotalRoomsCount)
                {
                    scheduledBlock.ApprovedAtUtc = null;
                    scheduledBlock.ApprovedBy = null;
                    return "Existing category commitments leave insufficient capacity for this maintenance window.";
                }
            }

            task.Status = HousekeepingTaskStatus.Approved;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            await auditService.LogAsync(nameof(HousekeepingTask), taskId.ToString(),
                "MaintenanceRequestApproved", actor,
                new { task.RoomId, propertyId, scheduledBlock.StartDate, scheduledBlock.EndDate });
            return null;
        }
        if (currentStatus == CleaningStatus.Maintenance)
        {
            // Older work orders may already have blocked the room at creation time.
            task.Status = HousekeepingTaskStatus.Approved;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            await auditService.LogAsync(nameof(HousekeepingTask), taskId.ToString(),
                "MaintenanceRequestApproved", actor, new { task.RoomId, propertyId, ExistingBlock = true });
            return null;
        }
        if (CleaningStatus.IsOutOfInventory(currentStatus))
            return "This room is already blocked from inventory.";

        var today = DateTime.UtcNow.Date;
        if (await db.CheckIns.AnyAsync(s => s.RoomId == room.ID &&
                !db.StayDepartures.Any(d => d.CheckInId == s.Id)))
            return "Move or depart the active stay before blocking this room.";
        if (await db.GuestBookings.AnyAsync(b =>
                (b.RoomId == room.ID || b.AssignedRoomId == room.ID) &&
                (b.Status == "Pending" || b.Status == "Confirmed" || b.Status == "Checked in") &&
                b.CheckOutDate > today))
            return "Reassign this room's upcoming reservations before approving maintenance.";

        if (room.RoomCategoryId.HasValue)
        {
            var categoryId = room.RoomCategoryId.Value;
            var categoryName = await db.RoomCategories.AsNoTracking()
                .Where(c => c.Id == categoryId && c.PropertyId == propertyId)
                .Select(c => c.CategoryName).FirstOrDefaultAsync();
            var bookings = await db.GuestBookings.AsNoTracking()
                .Where(b => b.PropertyId == propertyId && b.RoomCategoryId == categoryId &&
                    (b.Status == "Pending" || b.Status == "Confirmed") && b.CheckOutDate > today)
                .Select(b => new { Start = b.CheckInDate, End = b.CheckOutDate }).ToListAsync();
            var holds = await db.InventoryHolds.AsNoTracking()
                .Where(h => h.PropertyId == propertyId && h.RoomCategoryId == categoryId &&
                    h.Status == Dotnetdashboard.Domain.Reservations.InventoryHold.Active &&
                    h.ExpiresAtUtc > DateTime.UtcNow && h.CheckOutDate > today)
                .Select(h => new { Start = h.CheckInDate, End = h.CheckOutDate }).ToListAsync();
            var blocks = await db.EventRoomBlocks.AsNoTracking()
                .Where(b => !b.IsReleased && b.CutoffDate >= today && b.EndDate > today &&
                    ((b.PropertyId == propertyId && b.RoomCategoryId == categoryId) ||
                     (b.PropertyId == null && b.RoomCategoryId == null && b.RoomType == categoryName)))
                .Select(b => new { Start = b.StartDate, End = b.EndDate }).ToListAsync();
            var windows = bookings.Concat(holds).Concat(blocks).ToList();
            if (windows.Count > 0)
            {
                var arrival = windows.Min(w => w.Start) < today ? today : windows.Min(w => w.Start).Date;
                var departure = windows.Max(w => w.End).Date;
                var remaining = await new RoomAvailabilityService(db).CheckCategoryAvailabilityAsync(
                    categoryId, propertyId, arrival, departure);
                if (!remaining.IsAvailable)
                    return "Existing category reservations or holds leave no spare capacity to block this room.";
            }
        }

        var error = await cleaningStatusService.TransitionStatusAsync(
            room.ID, CleaningStatus.Maintenance, actor, task.Notes, propertyId: propertyId);
        if (error != null) return error;

        task.Status = HousekeepingTaskStatus.Approved;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await auditService.LogAsync(nameof(HousekeepingTask), taskId.ToString(),
            "MaintenanceRequestApproved", actor, new { task.RoomId, propertyId });
        return null;
    }

    /// <summary>
    /// Assigns a housekeeping task to a staff member and marks it InProgress.
    /// Also transitions the room cleaning status to "Cleaning".
    /// </summary>
    public async Task<string?> AssignTaskAsync(int taskId, string attendant, string actor)
    {
        if (string.IsNullOrWhiteSpace(attendant))
            return "Attendant name is required.";

        var task = await db.HousekeepingTasks.FindAsync(taskId);
        if (task == null)
            return $"Task #{taskId} not found.";
        if (task.TaskType == HousekeepingTaskType.Maintenance &&
            task.Status is not (HousekeepingTaskStatus.Approved or HousekeepingTaskStatus.InProgress))
            return "A manager must approve the maintenance request before work starts.";
        if (task.Status is HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Inspected or HousekeepingTaskStatus.Cancelled)
            return "This task is already closed.";

        task.AssignedTo = attendant.Trim();
        task.Status = HousekeepingTaskStatus.InProgress;
        task.StartedAt ??= DateTime.UtcNow;

        // Transition room cleaning status to "Cleaning" if currently Dirty
        var currentStatus = await cleaningStatusService.GetStatusAsync(task.RoomId);
        if (currentStatus == CleaningStatus.Dirty)
        {
            await cleaningStatusService.TransitionStatusAsync(task.RoomId, CleaningStatus.Cleaning, actor, $"Assigned to {attendant}");
        }

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HousekeepingTask),
            taskId.ToString(),
            HotelAuditActions.HousekeepingAssigned,
            actor,
            new { Attendant = attendant, RoomId = task.RoomId });

        return null;
    }

    /// <summary>
    /// Marks a cleaning task as completed by staff.
    /// Transitions the room cleaning status to "Inspected" (awaiting supervisor inspection).
    /// </summary>
    public async Task<string?> CompleteCleaningTaskAsync(int taskId, string actor, string? notes = null)
    {
        var task = await db.HousekeepingTasks.FindAsync(taskId);
        if (task == null)
            return $"Task #{taskId} not found.";
        if (task.Status is HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Inspected or HousekeepingTaskStatus.Cancelled)
            return "This task is already closed.";
        if (task.TaskType == HousekeepingTaskType.Maintenance &&
            task.Status is not (HousekeepingTaskStatus.Approved or HousekeepingTaskStatus.InProgress))
            return "A manager must approve the maintenance request before it can be completed.";

        if (task.TaskType == HousekeepingTaskType.Maintenance)
        {
            var scheduledBlock = await db.MaintenanceRoomBlocks
                .FirstOrDefaultAsync(b => b.HousekeepingTaskId == taskId);
            var maintenanceStatus = await cleaningStatusService.GetStatusAsync(task.RoomId);
            if (scheduledBlock == null && maintenanceStatus != CleaningStatus.Maintenance)
                return "The room is not currently blocked for this maintenance request.";
            if (scheduledBlock != null && scheduledBlock.ApprovedAtUtc == null)
                return "This scheduled maintenance block has not been approved.";
            if (scheduledBlock != null && CleaningStatus.IsOutOfInventory(maintenanceStatus))
                return "Resolve the room's current inventory block before completing this scheduled repair.";
            if (await db.CheckIns.AnyAsync(s => s.RoomId == task.RoomId &&
                    !db.StayDepartures.Any(d => d.CheckInId == s.Id)))
                return "The room has an active stay. Complete the repair after the guest departs.";

            await using var transaction = await db.Database.BeginTransactionAsync();
            var transitionError = await cleaningStatusService.TransitionStatusAsync(
                task.RoomId, CleaningStatus.Dirty, actor,
                "Engineering issue resolved; housekeeping turnover required before release.");
            if (transitionError != null) return transitionError;

            task.Status = HousekeepingTaskStatus.Completed;
            task.CompletedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(notes))
                task.Notes = string.IsNullOrWhiteSpace(task.Notes) ? notes.Trim() : $"{task.Notes} | {notes.Trim()}";

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            await auditService.LogAsync(
                nameof(HousekeepingTask),
                taskId.ToString(),
                HotelAuditActions.HousekeepingCompleted,
                actor,
                new { RoomId = task.RoomId, Attendant = task.AssignedTo, TaskType = task.TaskType, RequiresHousekeepingTurnover = true });

            if (realtimePublisher != null)
            {
                try
                {
                    var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == task.RoomId);
                    var propId = room?.PropertyId ?? 1;
                    var tenantId = await db.HotelProperties.AsNoTracking().Where(p => p.Id == propId).Select(p => p.TenantId).FirstOrDefaultAsync();

                    _ = realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = Guid.NewGuid().ToString("N"),
                        TenantId = tenantId,
                        PropertyId = propId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.MaintenanceResolved,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                        Title = "Maintenance Resolved",
                        Message = $"Maintenance task #{task.Id} for Room {task.RoomName} resolved. Room returned to Dirty for housekeeping turnover.",
                        EntityType = "HousekeepingTask",
                        EntityId = task.Id.ToString(),
                        ActionUrl = "/Housekeeping",
                        RequiresAttention = false
                    });
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "[SharannOS RealTime] Failed to publish MaintenanceResolved event for Task #{TaskId}", task.Id);
                }
            }

            return null;
        }

        task.Status = HousekeepingTaskStatus.Completed;
        task.CompletedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            task.Notes = string.IsNullOrWhiteSpace(task.Notes) ? notes.Trim() : $"{task.Notes} | {notes.Trim()}";
        }

        // Ensure room is in Cleaning state before transitioning to Inspected
        var currentStatus = await cleaningStatusService.GetStatusAsync(task.RoomId);
        if (currentStatus == CleaningStatus.Dirty)
        {
            await cleaningStatusService.TransitionStatusAsync(task.RoomId, CleaningStatus.Cleaning, actor, "Turnaround cleaning in progress");
        }

        // Transition room to Inspected (ready for supervisor check)
        await cleaningStatusService.TransitionStatusAsync(task.RoomId, CleaningStatus.Inspected, actor, notes);

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HousekeepingTask),
            taskId.ToString(),
            HotelAuditActions.HousekeepingCompleted,
            actor,
            new { RoomId = task.RoomId, Attendant = task.AssignedTo });

        return null;
    }

    /// <summary>
    /// Updates status of a housekeeping task (e.g. InProgress, Completed, Declined, Dnd).
    /// </summary>
    public async Task<(HousekeepingTask? Task, string? Error)> UpdateTaskStatusAsync(
        int taskId,
        string newStatus,
        string actor,
        string? notes = null)
    {
        var task = await db.HousekeepingTasks.FindAsync(taskId);
        if (task == null)
            return (null, $"Task #{taskId} not found.");

        if (task.TaskType == HousekeepingTaskType.Maintenance)
            return (null, "Use the maintenance work order workflow to update this task.");

        task.Status = newStatus;
        if (newStatus == HousekeepingTaskStatus.InProgress)
        {
            task.StartedAt ??= DateTime.UtcNow;
            var currentStatus = await cleaningStatusService.GetStatusAsync(task.RoomId);
            if (currentStatus == CleaningStatus.Dirty)
            {
                await cleaningStatusService.TransitionStatusAsync(task.RoomId, CleaningStatus.Cleaning, actor, notes);
            }
        }
        else if (newStatus is HousekeepingTaskStatus.Completed or HousekeepingTaskStatus.Declined)
        {
            task.CompletedAt = DateTime.UtcNow;
        }

        if (!string.IsNullOrWhiteSpace(notes))
        {
            task.Notes = string.IsNullOrWhiteSpace(task.Notes) ? notes.Trim() : $"{task.Notes} | {notes.Trim()}";
        }

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HousekeepingTask),
            taskId.ToString(),
            "HousekeepingStatusUpdated",
            actor,
            new { NewStatus = newStatus, Notes = notes });

        return (task, null);
    }

    /// <summary>
    /// Supervisor inspects a cleaned room.
    /// If passed: transitions room to "Clean".
    /// If failed: transitions room back to "Dirty" and creates re-cleaning requirement.
    /// </summary>
    public async Task<string?> InspectTaskAsync(int taskId, bool passed, string inspector, string? notes = null, int? propertyId = null)
    {
        if (string.IsNullOrWhiteSpace(inspector))
            return "Inspector identity is required.";

        var task = await db.HousekeepingTasks
            .FirstOrDefaultAsync(t => t.Id == taskId &&
                (!propertyId.HasValue || (t.Room != null && t.Room.PropertyId == propertyId.Value)));
        if (task == null)
            return $"Task #{taskId} not found.";
        if (task.TaskType == HousekeepingTaskType.Maintenance)
            return "Maintenance work orders are released through housekeeping turnover, not task inspection.";
        if (task.Status != HousekeepingTaskStatus.Completed)
            return "Only completed cleaning tasks can be inspected.";
        if (!passed && string.IsNullOrWhiteSpace(notes))
            return "Add a reason when an inspection fails.";

        task.InspectedAt = DateTime.UtcNow;
        task.InspectedBy = inspector;
        task.InspectionPassed = passed;

        if (passed)
        {
            task.Status = HousekeepingTaskStatus.Inspected;
            // Room is now Clean and ready for next guest
            var transitionError = await cleaningStatusService.TransitionStatusAsync(
                task.RoomId, CleaningStatus.Clean, inspector, notes, propertyId: propertyId);
            if (transitionError != null) return transitionError;
        }
        else
        {
            // Inspection failed: reopen task and set room back to Dirty
            task.Status = HousekeepingTaskStatus.Pending;
            task.Notes = string.IsNullOrWhiteSpace(task.Notes)
                ? $"Inspection failed by {inspector}: {notes}"
                : $"{task.Notes} | Inspection failed: {notes}";

            var transitionError = await cleaningStatusService.TransitionStatusAsync(
                task.RoomId, CleaningStatus.Dirty, inspector, $"Inspection failed: {notes}", propertyId: propertyId);
            if (transitionError != null) return transitionError;
        }

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HousekeepingTask),
            taskId.ToString(),
            HotelAuditActions.RoomInspected,
            inspector,
            new { RoomId = task.RoomId, Passed = passed, Notes = notes });

        return null;
    }

    /// <summary>
    /// Loads operational board data for housekeeping coordination.
    /// Partitions rooms by state and lists all active tasks.
    /// </summary>
    public async Task<HousekeepingBoardViewModel> GetHousekeepingBoardAsync(int? propertyId = null)
    {
        var roomQuery = db.Room.AsNoTracking().Where(r => r.Status == 1);
        if (propertyId.HasValue)
        {
            roomQuery = roomQuery.Where(r => r.PropertyId == propertyId.Value);
        }

        var rooms = await roomQuery.ToListAsync();
        var roomIds = rooms.Select(r => r.ID).ToList();
        var operations = await db.RoomOperations.AsNoTracking()
            .Where(o => roomIds.Contains(o.RoomId))
            .ToDictionaryAsync(o => o.RoomId);
        var scheduledRoomIds = (await db.MaintenanceRoomBlocks.AsNoTracking()
            .Where(b => roomIds.Contains(b.RoomId) && b.ApprovedAtUtc != null &&
                b.ReleasedAtUtc == null && b.StartDate <= DateTime.UtcNow.Date)
            .Select(b => b.RoomId).ToListAsync()).ToHashSet();
        var activeTasks = await db.HousekeepingTasks.AsNoTracking()
            .Where(t => roomIds.Contains(t.RoomId) &&
                t.Status != HousekeepingTaskStatus.Inspected &&
                t.Status != HousekeepingTaskStatus.Cancelled &&
                !(t.TaskType == HousekeepingTaskType.Maintenance && t.Status == HousekeepingTaskStatus.Completed))
            .OrderByDescending(t => t.Priority == HousekeepingPriority.High)
            .ThenBy(t => t.CreatedAt)
            .ToListAsync();
        var activeTaskIds = activeTasks.Select(t => t.Id).ToList();
        var scheduledBlocks = await db.MaintenanceRoomBlocks.AsNoTracking()
            .Where(b => activeTaskIds.Contains(b.HousekeepingTaskId))
            .ToDictionaryAsync(b => b.HousekeepingTaskId);

        var activeStayRoomIds = await db.CheckIns
            .Where(s => roomIds.Contains(s.RoomId) && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .Select(s => s.RoomId)
            .Distinct()
            .ToListAsync();

        var board = new HousekeepingBoardViewModel
        {
            TotalRooms = rooms.Count,
            ActiveTasks = activeTasks.Select(t => new HousekeepingTaskViewModel
            {
                TaskId = t.Id,
                RoomId = t.RoomId,
                RoomName = t.RoomName,
                TaskType = t.TaskType,
                Priority = t.Priority,
                Status = t.Status,
                AssignedTo = t.AssignedTo,
                Notes = t.Notes,
                CreatedAt = t.CreatedAt,
                StartedAt = t.StartedAt,
                CompletedAt = t.CompletedAt,
                BlockStartDate = scheduledBlocks.GetValueOrDefault(t.Id)?.StartDate,
                BlockEndDate = scheduledBlocks.GetValueOrDefault(t.Id)?.EndDate,
                InspectedAt = t.InspectedAt,
                InspectedBy = t.InspectedBy,
                InspectionPassed = t.InspectionPassed
            }).ToList()
        };

        foreach (var r in rooms)
        {
            operations.TryGetValue(r.ID, out var op);
            var status = op?.CleaningStatus ?? CleaningStatus.Uninspected;
            var isOccupied = activeStayRoomIds.Contains(r.ID);
            var isMaintenance = CleaningStatus.OutOfInventory.Contains(status, StringComparer.OrdinalIgnoreCase) ||
                scheduledRoomIds.Contains(r.ID);

            var roomVm = new HousekeepingRoomStatusViewModel
            {
                RoomId = r.ID,
                RoomName = r.Name,
                RoomType = r.RoomType,
                Floor = r.Floor ?? 0,
                CleaningStatus = status,
                IsOccupied = isOccupied,
                IsMaintenance = isMaintenance,
                AssignedAttendant = op?.AssignedTo,
                ElapsedTimeInState = op != null ? DateTime.UtcNow - op.UpdatedAt : null,
                Notes = op?.Notes
            };

            switch (status)
            {
                case CleaningStatus.Dirty:
                    board.DirtyRooms.Add(roomVm);
                    break;
                case CleaningStatus.Cleaning:
                    board.CleaningRooms.Add(roomVm);
                    break;
                case CleaningStatus.Inspected:
                    board.AwaitingInspectionRooms.Add(roomVm);
                    break;
                case CleaningStatus.Clean:
                    board.CleanRooms.Add(roomVm);
                    break;
                case CleaningStatus.Maintenance:
                case CleaningStatus.OutOfService:
                    board.MaintenanceRooms.Add(roomVm);
                    break;
                default:
                    board.DirtyRooms.Add(roomVm);
                    break;
            }
        }

        return board;
    }
}
