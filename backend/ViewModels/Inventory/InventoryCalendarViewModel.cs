using Dotnetdashboard.Application.Availability;

namespace Dotnetdashboard.ViewModels.Inventory;

public sealed record InventoryCategoryOption(int Id, string Name);

public sealed class InventoryCalendarViewModel
{
    public IReadOnlyList<InventoryCategoryOption> Categories { get; init; } = [];
    public int? CategoryId { get; init; }
    public DateTime StartDate { get; init; }
    public int Nights { get; init; } = 14;
    public IReadOnlyList<CategoryInventoryDay> Days { get; init; } = [];
    public InventoryReconciliationResult? Reconciliation { get; init; }
    public string? Error { get; init; }
}
