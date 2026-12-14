using Dotnetdashboard.Application.Availability;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed partial class DemoWorkspace
{
    public CategoryInventoryDay[] InventoryDays(string property, string categoryId, DateOnly first, int nights)
    {
        lock (gate)
        {
            if (nights is < 1 or > 31) throw new DemoFault(400, "nights", "Choose 1–31 Demo nights.");
            var category = catalogue.SingleOrDefault(p => p.Id == property)?.Rooms.SingleOrDefault(c => c.Id == categoryId)
                ?? throw new DemoFault(404, "category", "Demo room category not found in this property.");
            Expire();
            var blocked = category.RoomIds.Count(id => RoomState(id).Status == "Blocked");
            var result = new List<CategoryInventoryDay>();
            for (var i = 0; i < nights; i++)
            {
                var day = first.AddDays(i);
                var active = reservations.Values.Where(b => b.Stay.PropertyId == property && b.Stay.CategoryId == categoryId &&
                    b.Stay.CheckIn <= day && b.Stay.CheckOut > day).ToArray();
                var stays = active.Where(b => b.Status == "Checked in").Sum(b => b.Stay.Rooms);
                var booked = active.Where(b => b.Status is "Pending" or "Confirmed").Sum(b => b.Stay.Rooms);
                var held = holds.Values.Where(h => h.Expires > Now && !submissions.ContainsKey(h.Id))
                    .Select(h => quotes[h.QuoteId].Stay).Where(s => s.PropertyId == property && s.CategoryId == categoryId &&
                        s.CheckIn <= day && s.CheckOut > day).Sum(s => s.Rooms);
                result.Add(new CategoryInventoryDay(day.ToDateTime(TimeOnly.MinValue), category.RoomIds.Length,
                    0, stays, booked, held, 0, blocked));
            }
            return result.ToArray();
        }
    }
}
