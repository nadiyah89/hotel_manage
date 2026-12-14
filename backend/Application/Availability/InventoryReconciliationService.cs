using Dotnetdashboard.Data;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Availability;

public sealed record InventoryShortage(int CategoryId, string CategoryName, CategoryInventoryDay Day)
{
    public int MissingRooms => -Day.AvailableRooms;
}

public sealed record InventoryReconciliationResult(int CategoriesChecked, IReadOnlyList<InventoryShortage> Shortages);

public sealed class InventoryReconciliationService(ApplicationDbContext db, RoomAvailabilityService availability)
{
    public async Task<InventoryReconciliationResult> ScanAsync(int propertyId, DateTime startDate, int nights)
    {
        if (nights is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(nights), "Choose between 1 and 31 nights.");

        var categories = await db.RoomCategories.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.IsActive)
            .OrderBy(c => c.CategoryName)
            .Select(c => new { c.Id, c.CategoryName })
            .ToListAsync();

        var shortages = new List<InventoryShortage>();
        foreach (var category in categories)
        {
            var days = await availability.GetCategoryInventoryDaysAsync(
                category.Id, propertyId, startDate, nights);
            shortages.AddRange(days.Where(d => d.AvailableRooms < 0)
                .Select(d => new InventoryShortage(category.Id, category.CategoryName, d)));
        }

        return new InventoryReconciliationResult(categories.Count,
            shortages.OrderBy(s => s.Day.Date).ThenBy(s => s.CategoryName).ToList());
    }
}
