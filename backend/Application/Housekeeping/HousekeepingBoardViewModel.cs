namespace Dotnetdashboard.Application.Housekeeping;

/// <summary>
/// Operational board data contract for housekeeping dispatch, room turnaround, and inspection monitoring.
/// </summary>
public sealed class HousekeepingBoardViewModel
{
    public DateTime AsOf { get; init; } = DateTime.UtcNow;

    // Summary counts
    public int TotalRooms { get; init; }
    public int DirtyCount => DirtyRooms.Count;
    public int CleaningCount => CleaningRooms.Count;
    public int AwaitingInspectionCount => AwaitingInspectionRooms.Count;
    public int CleanCount => CleanRooms.Count;
    public int MaintenanceCount => MaintenanceRooms.Count +
        DirtyRooms.Concat(CleaningRooms).Concat(AwaitingInspectionRooms).Concat(CleanRooms)
            .Count(r => r.IsMaintenance);

    // Room lists partitioned by operational status
    public List<HousekeepingRoomStatusViewModel> DirtyRooms { get; init; } = new();
    public List<HousekeepingRoomStatusViewModel> CleaningRooms { get; init; } = new();
    public List<HousekeepingRoomStatusViewModel> AwaitingInspectionRooms { get; init; } = new();
    public List<HousekeepingRoomStatusViewModel> CleanRooms { get; init; } = new();
    public List<HousekeepingRoomStatusViewModel> MaintenanceRooms { get; init; } = new();

    // Active operational tasks
    public List<HousekeepingTaskViewModel> ActiveTasks { get; init; } = new();
}

public sealed class HousekeepingRoomStatusViewModel
{
    public int RoomId { get; init; }
    public string RoomName { get; init; } = string.Empty;
    public string RoomType { get; init; } = string.Empty;
    public int Floor { get; init; }
    public string CleaningStatus { get; init; } = string.Empty;
    public bool IsOccupied { get; init; }
    public bool IsMaintenance { get; init; }
    public string? AssignedAttendant { get; init; }
    public string? ActivePriority { get; init; }
    public TimeSpan? ElapsedTimeInState { get; init; }
    public string? Notes { get; init; }
}

public sealed class HousekeepingTaskViewModel
{
    public int TaskId { get; init; }
    public int RoomId { get; init; }
    public string RoomName { get; init; } = string.Empty;
    public string TaskType { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string AssignedTo { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public TimeSpan ElapsedTime => DateTime.UtcNow - CreatedAt;
    public DateTime? StartedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public DateTime? BlockStartDate { get; init; }
    public DateTime? BlockEndDate { get; init; }
    public DateTime? InspectedAt { get; init; }
    public string? InspectedBy { get; init; }
    public bool? InspectionPassed { get; init; }
}
