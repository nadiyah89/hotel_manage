namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative string constants for room housekeeping/operational states.
/// Use these instead of raw string literals throughout the codebase.
/// </summary>
public static class CleaningStatus
{
    /// <summary>Room has not been inspected since last stay. Initial default state.</summary>
    public const string Uninspected = "Uninspected";

    /// <summary>Room is currently occupied by an active guest stay.</summary>
    public const string Occupied = "Occupied";

    /// <summary>Guest has checked out or room is soiled. Room requires cleaning.</summary>
    public const string Dirty = "Dirty";

    /// <summary>Housekeeping staff is currently actively cleaning the room.</summary>
    public const string Cleaning = "Cleaning";

    /// <summary>Room has been cleaned and supervisor inspected.</summary>
    public const string Inspected = "Inspected";

    /// <summary>Room is fully clean, inspected, and ready for guest arrival.</summary>
    public const string Clean = "Clean";

    /// <summary>Room is temporarily decommissioned from booking inventory.</summary>
    public const string OutOfService = "Out of service";

    /// <summary>Room is undergoing maintenance, repairs or renovation.</summary>
    public const string Maintenance = "Maintenance";

    /// <summary>All recognized states.</summary>
    public static readonly string[] All =
    [
        Uninspected,
        Occupied,
        Dirty,
        Cleaning,
        Inspected,
        Clean,
        OutOfService,
        Maintenance
    ];

    /// <summary>States that indicate a room is ready to receive a guest check-in.</summary>
    public static readonly string[] ReadyForGuest = [Clean];

    public static bool IsReadyForGuest(string? status) =>
        string.Equals(status, Clean, StringComparison.OrdinalIgnoreCase);

    /// <summary>States that prevent a room from being occupied.</summary>
    public static readonly string[] OutOfInventory = [OutOfService, Maintenance];

    public static bool IsOutOfInventory(string? status) =>
        status != null && OutOfInventory.Contains(status, StringComparer.OrdinalIgnoreCase);
}
