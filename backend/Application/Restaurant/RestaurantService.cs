using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Restaurant;

public class RestaurantService(ApplicationDbContext db)
{
    public async Task<string?> OrderAsync(int? roomId, string guestName, string? mobile, int[] itemIds, int[] quantities)
    {
        if (string.IsNullOrWhiteSpace(guestName) || guestName.Length > 120 || itemIds.Length != quantities.Length || itemIds.Length > 100) return "Enter a guest name and valid order.";
        var room = roomId.HasValue ? await db.Room.FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1) : null;
        if (roomId.HasValue && room == null) return "Room not found.";
        var menu = await db.FoodItems.Where(f => f.IsAvailable && itemIds.Contains(f.Id)).ToListAsync();
        var order = new FoodOrder { RoomId = roomId, RoomName = room?.Name ?? "Restaurant", GuestName = guestName.Trim(), MobileNo = mobile?.Trim() ?? "", PaymentMethod = "Pay At Hotel" };
        for (var i = 0; i < itemIds.Length; i++)
        {
            if (quantities[i] == 0) continue;
            var item = menu.FirstOrDefault(f => f.Id == itemIds[i]);
            if (item == null || quantities[i] < 0 || quantities[i] > 50) return "An item is unavailable or has an invalid quantity.";
            order.Items.Add(new FoodOrderItem { FoodItemId = item.Id, ItemName = item.Name, Price = item.Price, Quantity = quantities[i], Amount = item.Price * quantities[i] });
        }
        if (order.Items.Count == 0) return "Add at least one item.";
        order.SubTotal = order.Items.Sum(i => i.Amount);
        order.TotalAmount = order.SubTotal;
        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();
        return null;
    }
}
