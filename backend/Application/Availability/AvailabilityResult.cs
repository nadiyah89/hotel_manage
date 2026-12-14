namespace Dotnetdashboard.Application.Availability;

/// <summary>
/// Result returned by RoomAvailabilityService for room-level check.
/// Use IsAvailable to gate check-in and reservation creation.
/// </summary>
public sealed class AvailabilityResult
{
    public bool IsAvailable { get; private init; }
    public string? Reason { get; private init; }

    private AvailabilityResult() { }

    public static AvailabilityResult Available() =>
        new() { IsAvailable = true };

    public static AvailabilityResult Conflict(string reason) =>
        new() { IsAvailable = false, Reason = reason };

    public override string ToString() =>
        IsAvailable ? "Available" : $"Unavailable: {Reason}";
}

/// <summary>
/// Result returned by RoomAvailabilityService for category-level inventory check.
/// </summary>
public sealed class CategoryAvailabilityResult
{
    public bool IsAvailable { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public int TotalRoomsCount { get; init; }
    public int OccupiedOrReservedCount { get; init; }
    public int AvailableRoomsCount { get; init; }
    public string? Reason { get; init; }

    public static CategoryAvailabilityResult Available(int categoryId, string categoryName, int total, int occupied, int available) =>
        new()
        {
            IsAvailable = true,
            CategoryId = categoryId,
            CategoryName = categoryName,
            TotalRoomsCount = total,
            OccupiedOrReservedCount = occupied,
            AvailableRoomsCount = available
        };

    public static CategoryAvailabilityResult Conflict(int categoryId, string categoryName, string reason, int total = 0, int occupied = 0) =>
        new()
        {
            IsAvailable = false,
            CategoryId = categoryId,
            CategoryName = categoryName,
            TotalRoomsCount = total,
            OccupiedOrReservedCount = occupied,
            AvailableRoomsCount = 0,
            Reason = reason
        };
}

public sealed record CategoryInventoryDay(
    DateTime Date,
    int PhysicalRooms,
    int OutOfServiceRooms,
    int ActiveStays,
    int Reservations,
    int Holds,
    int EventBlocks,
    int MaintenanceBlocks)
{
    public int OperationalRooms => PhysicalRooms - OutOfServiceRooms;
    public int AvailableRooms => OperationalRooms - ActiveStays - Reservations - Holds - EventBlocks - MaintenanceBlocks;
}
