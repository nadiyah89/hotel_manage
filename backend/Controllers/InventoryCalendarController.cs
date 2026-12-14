using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.ViewModels.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
public sealed class InventoryCalendarController(
    ApplicationDbContext db,
    RoomAvailabilityService availability,
    InventoryReconciliationService reconciliation,
    ITenantContext? tenantContext = null) : Controller
{
    [HotelScopedEndpoint(HotelPermissions.InventoryRead, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> Index(int? categoryId = null, DateTime? startDate = null,
        int nights = 14, bool scan = false)
    {
        var propertyId = tenantContext == null ? throw new HotelScopeUnavailableException() : (await tenantContext.GetCurrentAsync()).PropertyId;
        var categories = await db.RoomCategories.AsNoTracking()
            .Where(c => c.PropertyId == propertyId && c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.CategoryName)
            .Select(c => new InventoryCategoryOption(c.Id, c.CategoryName))
            .ToListAsync();

        if (categoryId.HasValue && categories.All(c => c.Id != categoryId.Value))
            return NotFound();

        var selectedId = categoryId ?? categories.FirstOrDefault()?.Id;
        var firstNight = (startDate ?? DateTime.UtcNow.Date).Date;
        string? error = null;
        if (firstNight < DateTime.UtcNow.Date || firstNight > DateTime.UtcNow.Date.AddYears(1))
            error = "Choose a date between today and one year from now.";
        else if (nights is < 1 or > 31)
            error = "Choose between 1 and 31 nights.";

        var days = error == null && selectedId.HasValue
            ? await availability.GetCategoryInventoryDaysAsync(selectedId.Value, propertyId, firstNight, nights)
            : [];
        var reconciliationResult = error == null && scan
            ? await reconciliation.ScanAsync(propertyId, firstNight, nights)
            : null;
        return View(new InventoryCalendarViewModel
        {
            Categories = categories,
            CategoryId = selectedId,
            StartDate = firstNight,
            Nights = nights,
            Days = days,
            Reconciliation = reconciliationResult,
            Error = error
        });
    }
}
