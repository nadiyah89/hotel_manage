namespace Dotnetdashboard.Application.Reporting;

public sealed class OwnerPortfolioViewModel
{
    public string TenantName { get; init; } = string.Empty;
    public string Period { get; init; } = "today";
    public DateTime BusinessDate { get; init; }
    public IReadOnlyList<OwnerPortfolioProperty> Properties { get; init; } = Array.Empty<OwnerPortfolioProperty>();
    public IReadOnlyList<OwnerPortfolioApproval> PendingMaintenance { get; init; } = Array.Empty<OwnerPortfolioApproval>();
    public IReadOnlyList<OwnerPortfolioInspection> PendingInspections { get; init; } = Array.Empty<OwnerPortfolioInspection>();

    public int TotalRooms => Properties.Sum(p => p.TotalRooms);
    public int OccupiedRooms => Properties.Sum(p => p.OccupiedRooms);
    public decimal OccupancyPercent => TotalRooms == 0 ? 0 : Math.Round(100m * OccupiedRooms / TotalRooms, 1);
    public decimal Revenue => Properties.Sum(p => p.Revenue);
    public decimal Collected => Properties.Sum(p => p.Collected);
    public decimal RoomRevenue => Properties.Sum(p => p.RoomRevenue);
    public decimal Adr => Properties.Sum(p => p.RoomNights) == 0 ? 0 : Math.Round(RoomRevenue / Properties.Sum(p => p.RoomNights), 2);
    public decimal RevPar => Properties.Sum(p => p.AvailableRoomNights) == 0 ? 0 : Math.Round(RoomRevenue / Properties.Sum(p => p.AvailableRoomNights), 2);
}

public sealed class OwnerPortfolioInspection
{
    public int TaskId { get; init; }
    public int PropertyId { get; init; }
    public string PropertyName { get; init; } = string.Empty;
    public string RoomName { get; init; } = string.Empty;
    public string TaskType { get; init; } = string.Empty;
    public DateTime? CompletedAt { get; init; }
}

public sealed class OwnerPortfolioApproval
{
    public int TaskId { get; init; }
    public int PropertyId { get; init; }
    public string PropertyName { get; init; } = string.Empty;
    public string RoomName { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public DateTime RequestedAt { get; init; }
    public DateTime? BlockStartDate { get; init; }
    public DateTime? BlockEndDate { get; init; }
}

public sealed class OwnerPortfolioProperty
{
    public int PropertyId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public int TotalRooms { get; init; }
    public int OccupiedRooms { get; init; }
    public decimal Revenue { get; init; }
    public decimal Collected { get; init; }
    public decimal RoomRevenue { get; init; }
    public decimal FoodRevenue { get; init; }
    public decimal OtherRevenue { get; init; }
    public decimal RoomNights { get; init; }
    public int AvailableRoomNights { get; init; }
    public decimal OccupancyPercent => TotalRooms == 0 ? 0 : Math.Round(100m * OccupiedRooms / TotalRooms, 1);
}
