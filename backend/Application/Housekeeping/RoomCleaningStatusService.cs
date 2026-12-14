using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Housekeeping;

/// <summary>
/// Authoritative domain service for managing room housekeeping state transitions.
/// Enforces valid operational lifecycles:
///   Dirty -> Cleaning -> Inspected -> Clean -> OutOfService / Maintenance
/// </summary>
public class RoomCleaningStatusService
{
    private readonly ApplicationDbContext db;
    private readonly Dotnetdashboard.Application.Audit.HotelAuditService? _auditService;
    private readonly ILogger<RoomCleaningStatusService>? logger;
    private readonly Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? _realtimePublisher;

    public RoomCleaningStatusService(
        ApplicationDbContext db,
        Dotnetdashboard.Application.Audit.HotelAuditService? auditService = null,
        ILogger<RoomCleaningStatusService>? logger = null,
        Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null)
    {
        this.db = db;
        _auditService = auditService;
        this.logger = logger;
        _realtimePublisher = realtimePublisher;
    }

    public RoomCleaningStatusService(ApplicationDbContext db, ILogger<RoomCleaningStatusService> logger)
        : this(db, null, logger, null) { }
    public static readonly Dictionary<string, string[]> AllowedTransitions = new(StringComparer.OrdinalIgnoreCase)
    {
        [CleaningStatus.Uninspected] = [CleaningStatus.Dirty, CleaningStatus.Cleaning, CleaningStatus.Clean, CleaningStatus.OutOfService, CleaningStatus.Maintenance],
        [CleaningStatus.Dirty] = [CleaningStatus.Cleaning, CleaningStatus.OutOfService, CleaningStatus.Maintenance],
        [CleaningStatus.Cleaning] = [CleaningStatus.Inspected, CleaningStatus.Dirty, CleaningStatus.OutOfService, CleaningStatus.Maintenance],
        [CleaningStatus.Inspected] = [CleaningStatus.Clean, CleaningStatus.Dirty, CleaningStatus.Occupied, CleaningStatus.OutOfService, CleaningStatus.Maintenance],
        [CleaningStatus.Clean] = [CleaningStatus.Occupied, CleaningStatus.Dirty, CleaningStatus.OutOfService, CleaningStatus.Maintenance],
        [CleaningStatus.Occupied] = [CleaningStatus.Dirty, CleaningStatus.Cleaning],
        [CleaningStatus.OutOfService] = [CleaningStatus.Dirty, CleaningStatus.Maintenance],
        [CleaningStatus.Maintenance] = [CleaningStatus.Dirty, CleaningStatus.OutOfService]
    };

    /// <summary>
    /// Attempts to transition a room to target housekeeping status.
    /// Returns null on success, or user-facing error message on invalid transition.
    /// </summary>
    public async Task<string?> TransitionStatusAsync(int roomId, string targetStatus, string actor, string? notes = null, bool force = false, int? propertyId = null)
    {
        if (!CleaningStatus.All.Contains(targetStatus, StringComparer.OrdinalIgnoreCase))
        {
            return $"Invalid housekeeping status: '{targetStatus}'.";
        }

        var roomQuery = db.Room.AsQueryable();
        if (propertyId.HasValue)
        {
            roomQuery = roomQuery.Where(r => r.PropertyId == propertyId.Value);
        }

        var room = await roomQuery.FirstOrDefaultAsync(r => r.ID == roomId);
        if (room == null)
        {
            return $"Room with ID {roomId} not found.";
        }

        var operation = await db.RoomOperations.FindAsync(roomId);
        if (operation == null)
        {
            operation = new RoomOperation
            {
                RoomId = roomId,
                CleaningStatus = CleaningStatus.Uninspected,
                UpdatedAt = DateTime.UtcNow,
                UpdatedBy = actor
            };
            db.RoomOperations.Add(operation);
        }

        var currentStatus = operation.CleaningStatus;
        if (string.Equals(currentStatus, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            return null; // Already in target status
        }

        if (!force)
        {
            if (!AllowedTransitions.TryGetValue(currentStatus, out var allowed) ||
                !allowed.Contains(targetStatus, StringComparer.OrdinalIgnoreCase))
            {
                return $"Invalid transition from '{currentStatus}' to '{targetStatus}'. Valid next states: {string.Join(", ", allowed ?? [])}.";
            }
        }

        List<MaintenanceRoomBlock> releasedBlocks = [];
        if (string.Equals(targetStatus, CleaningStatus.Clean, StringComparison.OrdinalIgnoreCase))
        {
            releasedBlocks = await db.MaintenanceRoomBlocks
                .Where(b => b.RoomId == roomId && b.PropertyId == room.PropertyId &&
                    b.ApprovedAtUtc != null && b.ReleasedAtUtc == null &&
                    db.HousekeepingTasks.Any(t => t.Id == b.HousekeepingTaskId &&
                        t.Status == HousekeepingTaskStatus.Completed))
                .ToListAsync();
            foreach (var block in releasedBlocks)
            {
                block.ReleasedAtUtc = DateTime.UtcNow;
                block.ReleasedBy = actor;
            }
        }

        operation.CleaningStatus = targetStatus;
        operation.UpdatedAt = DateTime.UtcNow;
        operation.UpdatedBy = actor;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            operation.Notes = notes;
        }

        await db.SaveChangesAsync();
        if (_auditService != null)
        {
            foreach (var block in releasedBlocks)
                await _auditService.LogAsync(nameof(MaintenanceRoomBlock), block.Id.ToString(),
                    "MaintenanceBlockReleased", actor,
                    new { block.RoomId, block.PropertyId, block.StartDate, block.EndDate });
        }
        logger?.LogInformation("[SharannOS Audit] Room {RoomId} housekeeping transitioned from '{From}' to '{To}' by {Actor}.",
            roomId, currentStatus, targetStatus, actor);

        if (_realtimePublisher != null)
        {
            try
            {
                var propId = room.PropertyId;
                var tenantId = await db.HotelProperties.AsNoTracking()
                    .Where(p => p.Id == propId)
                    .Select(p => p.TenantId)
                    .FirstOrDefaultAsync();

                if (CleaningStatus.IsReadyForGuest(targetStatus))
                {
                    var today = DateTime.Today;
                    var hasArrivalToday = await db.GuestBookings.AsNoTracking()
                        .AnyAsync(b => b.AssignedRoomId == roomId && b.CheckInDate.Date == today && b.Status == "Confirmed");

                    var title = hasArrivalToday ? "Arrival Room Ready" : "Room Readiness Updated";
                    var msg = hasArrivalToday
                        ? $"Room {room.Name} is now {targetStatus} and ready for today's expected arrival."
                        : $"Room {room.Name} is now marked as {targetStatus}.";

                    await _realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = Guid.NewGuid().ToString("N"),
                        TenantId = tenantId,
                        PropertyId = propId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.RoomReady,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success,
                        Title = title,
                        Message = msg,
                        EntityType = "Room",
                        EntityId = roomId.ToString(),
                        ActionUrl = "/Housekeeping",
                        RequiresAttention = false
                    });
                }
                else if (string.Equals(targetStatus, CleaningStatus.Dirty, StringComparison.OrdinalIgnoreCase))
                {
                    await _realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = Guid.NewGuid().ToString("N"),
                        TenantId = tenantId,
                        PropertyId = propId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.TurnoverRequired,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning,
                        Title = "Room Turnover Required",
                        Message = $"Room {room.Name} is marked Dirty and requires turnaround cleaning.",
                        EntityType = "Room",
                        EntityId = roomId.ToString(),
                        ActionUrl = "/Housekeeping",
                        RequiresAttention = true
                    });
                }
                else if (string.Equals(targetStatus, CleaningStatus.Maintenance, StringComparison.OrdinalIgnoreCase))
                {
                    await _realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = Guid.NewGuid().ToString("N"),
                        TenantId = tenantId,
                        PropertyId = propId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.MaintenanceCreated,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Maintenance,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning,
                        Title = "Room Flagged for Maintenance",
                        Message = $"Room {room.Name} has been placed into Maintenance status.",
                        EntityType = "Room",
                        EntityId = roomId.ToString(),
                        ActionUrl = "/Housekeeping",
                        RequiresAttention = true
                    });
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS RealTime] Failed to publish room transition event for Room {RoomId}", roomId);
            }
        }

        return null;
    }

    /// <summary>
    /// Gets current housekeeping cleaning status for a given room.
    /// </summary>
    public async Task<string> GetStatusAsync(int roomId)
    {
        var op = await db.RoomOperations.AsNoTracking().FirstOrDefaultAsync(o => o.RoomId == roomId);
        return op?.CleaningStatus ?? CleaningStatus.Uninspected;
    }
}
