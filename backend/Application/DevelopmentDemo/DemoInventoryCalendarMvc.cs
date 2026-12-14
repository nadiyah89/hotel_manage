using System.Security.Claims;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.ViewModels.Inventory;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public static class DemoInventoryCalendarMvc
{
    public static IActionResult Handle(ResourceExecutingContext context)
    {
        var c = context.HttpContext;
        var services = c.RequestServices;
        var sessions = services.GetRequiredService<DemoSessions>();
        var session = sessions.Require(c.User.FindFirstValue(DemoSessions.SessionClaim), true);
        DemoSessions.AuthorizeStaff(session, HotelPermissions.InventoryRead);
        var state = services.GetRequiredService<DemoWorkspace>();
        var property = state.Properties().Single(p => p.Id == DemoSessions.StaffProperty);
        var categories = property.Rooms.Select((r, i) => new InventoryCategoryOption(i + 1, r.Name)).ToArray();
        var query = c.Request.Query;
        var categoryKey = int.TryParse(query["categoryId"], out var selected) ? selected : 1;
        if (categoryKey < 1 || categoryKey > property.Rooms.Length) throw new DemoFault(404, "category", "Demo room category not found.");
        var first = DateOnly.TryParse(query["startDate"], out var parsed) ? parsed : state.Today();
        var nights = int.TryParse(query["nights"], out var length) ? length : 14;
        string? error = null;
        if (first < state.Today() || first > state.Today().AddYears(1)) error = "Choose a date between today and one year from now.";
        else if (nights is < 1 or > 31) error = "Choose between 1 and 31 nights.";
        var days = error == null ? state.InventoryDays(property.Id, property.Rooms[categoryKey - 1].Id, first, nights) : [];
        InventoryReconciliationResult? scan = null;
        if (error == null && query["scan"] == "true")
        {
            var shortages = property.Rooms.SelectMany((r, i) => state.InventoryDays(property.Id, r.Id, first, nights)
                .Where(d => d.AvailableRooms < 0).Select(d => new InventoryShortage(i + 1, r.Name, d)))
                .OrderBy(x => x.Day.Date).ToArray();
            scan = new InventoryReconciliationResult(property.Rooms.Length, shortages);
        }
        var model = new InventoryCalendarViewModel
        {
            Categories = categories, CategoryId = categoryKey, StartDate = first.ToDateTime(TimeOnly.MinValue),
            Nights = nights, Days = days, Reconciliation = scan, Error = error
        };
        var data = new ViewDataDictionary(services.GetRequiredService<IModelMetadataProvider>(), context.ModelState) { Model = model };
        return new ViewResult
        {
            ViewName = "~/Views/InventoryCalendar/Index.cshtml", ViewData = data,
            TempData = new TempDataDictionary(c, services.GetRequiredService<ITempDataProvider>())
        };
    }
}
