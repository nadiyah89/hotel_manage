using System;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dotnetdashboard;

public static class Gate3DemoDataSeeder
{
    public static async Task SeedGate3LiveDemoOrdersAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var env = scope.ServiceProvider.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>();
        if (env != null && env.IsProduction())
        {
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var workflow = scope.ServiceProvider.GetRequiredService<RoomServiceWorkflowService>();

        // Check if Gate 3 demo orders already exist
        if (await db.FoodOrders.AnyAsync(o => o.Notes.Contains("GATE3-DEMO")))
        {
            return;
        }

        var irdVenue = await db.DiningVenues.FirstOrDefaultAsync(v => v.Code == "IRD");
        var allDayVenue = await db.DiningVenues.FirstOrDefaultAsync(v => v.Code == "ALLDAY");

        var items = await db.FoodItems.ToListAsync();
        var butterChicken = items.FirstOrDefault(i => i.Name.Contains("Butter Chicken")) ?? items.FirstOrDefault();
        var dalMakhani = items.FirstOrDefault(i => i.Name.Contains("Dal Makhani")) ?? items.FirstOrDefault();
        var naan = items.FirstOrDefault(i => i.Name.Contains("Naan") || i.Name.Contains("Bread")) ?? items.FirstOrDefault();
        var kebab = items.FirstOrDefault(i => i.KitchenStation == "Tandoor" || i.Name.Contains("Tikka") || i.Name.Contains("Kebab")) ?? items.FirstOrDefault();
        var mocktail = items.FirstOrDefault(i => i.KitchenStation == "Bar" || i.Category.Contains("Beverage")) ?? items.FirstOrDefault();
        var dessert = items.FirstOrDefault(i => i.KitchenStation == "Pastry" || i.KitchenStation == "Bakery" || i.Category.Contains("Dessert")) ?? items.FirstOrDefault();

        // 1. Multi-Station Active Order (Room 402 - Maharaja Suite, VIP)
        // Contains Bar, Tandoor, Indian, and Pastry items
        var o1 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 402,
            RoomName = "402",
            GuestName = "Maharaja Arvind Singh",
            MobileNo = "9876543210",
            Notes = "VIP - Anniversary Celebration. GATE3-DEMO-MULTI",
            Status = RoomServiceStatus.Preparing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-14)
        };
        o1.Items.Add(new FoodOrderItem
        {
            FoodItemId = mocktail?.Id ?? 1,
            ItemName = mocktail?.Name ?? "Royal Saffron Shikanji",
            Price = 350m,
            BasePrice = 350m,
            Quantity = 2,
            Amount = 700m,
            KitchenStatus = KitchenItemStatus.Ready,
            KitchenStationSnapshot = "Bar",
            CourseType = KitchenCourseType.Beverage,
            PreparationStartedAt = DateTime.UtcNow.AddMinutes(-12),
            ReadyAt = DateTime.UtcNow.AddMinutes(-4)
        });
        o1.Items.Add(new FoodOrderItem
        {
            FoodItemId = kebab?.Id ?? 2,
            ItemName = kebab?.Name ?? "Murgh Malai Kebab",
            Price = 650m,
            BasePrice = 650m,
            Quantity = 1,
            Amount = 650m,
            KitchenStatus = KitchenItemStatus.Preparing,
            KitchenStationSnapshot = "Tandoor",
            CourseType = KitchenCourseType.Starter,
            PreparationStartedAt = DateTime.UtcNow.AddMinutes(-10)
        });
        o1.Items.Add(new FoodOrderItem
        {
            FoodItemId = butterChicken?.Id ?? 3,
            ItemName = butterChicken?.Name ?? "Murgh Makhani (Butter Chicken)",
            Price = 750m,
            BasePrice = 750m,
            Quantity = 1,
            Amount = 750m,
            KitchenStatus = KitchenItemStatus.Preparing,
            KitchenStationSnapshot = "Indian",
            CourseType = KitchenCourseType.Main,
            PreparationStartedAt = DateTime.UtcNow.AddMinutes(-8)
        });
        o1.Items.Add(new FoodOrderItem
        {
            FoodItemId = dessert?.Id ?? 4,
            ItemName = dessert?.Name ?? "Kesari Rasmalai Tres Leches",
            Price = 450m,
            BasePrice = 450m,
            Quantity = 2,
            Amount = 900m,
            KitchenStatus = KitchenItemStatus.Queued,
            KitchenStationSnapshot = "Pastry",
            CourseType = KitchenCourseType.Dessert
        });
        o1.SubTotal = o1.Items.Sum(i => i.Amount);
        o1.TotalAmount = o1.SubTotal;
        db.FoodOrders.Add(o1);

        // 2. Allergy-Heavy Order (Room 305)
        var o2 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 305,
            RoomName = "305",
            GuestName = "Lady Eleanor Vance",
            MobileNo = "9988776655",
            Notes = "ALLERGY ALERT: Strict Peanut, Tree Nut, and Shellfish allergy. GATE3-DEMO-ALLERGY",
            Status = RoomServiceStatus.Ordered,
            CreatedAt = DateTime.UtcNow.AddMinutes(-6)
        };
        o2.Items.Add(new FoodOrderItem
        {
            FoodItemId = dalMakhani?.Id ?? 5,
            ItemName = dalMakhani?.Name ?? "Dal Makhani Palace Style",
            Price = 520m,
            BasePrice = 520m,
            Quantity = 1,
            Amount = 520m,
            KitchenStatus = KitchenItemStatus.Queued,
            KitchenStationSnapshot = "Indian",
            CourseType = KitchenCourseType.Main,
            SpecialInstructions = "Zero nut or peanut garnish. Prepare in separate sterilized pan."
        });
        o2.Items.Add(new FoodOrderItem
        {
            FoodItemId = naan?.Id ?? 6,
            ItemName = naan?.Name ?? "Roti & Naan Basket",
            Price = 220m,
            BasePrice = 220m,
            Quantity = 2,
            Amount = 440m,
            KitchenStatus = KitchenItemStatus.Queued,
            KitchenStationSnapshot = "Tandoor",
            CourseType = KitchenCourseType.Main
        });
        o2.SubTotal = o2.Items.Sum(i => i.Amount);
        o2.TotalAmount = o2.SubTotal;
        db.FoodOrders.Add(o2);

        // 3. Overdue Order (Room 214)
        var o3 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 214,
            RoomName = "214",
            GuestName = "Vikramaditya Singhania",
            MobileNo = "9112233445",
            Notes = "GATE3-DEMO-OVERDUE",
            Status = RoomServiceStatus.Preparing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-32) // > 25m target -> Overdue!
        };
        o3.Items.Add(new FoodOrderItem
        {
            FoodItemId = butterChicken?.Id ?? 3,
            ItemName = butterChicken?.Name ?? "Murgh Makhani (Butter Chicken)",
            Price = 750m,
            BasePrice = 750m,
            Quantity = 1,
            Amount = 750m,
            KitchenStatus = KitchenItemStatus.Preparing,
            KitchenStationSnapshot = "Indian",
            CourseType = KitchenCourseType.Main,
            PreparationStartedAt = DateTime.UtcNow.AddMinutes(-25)
        });
        o3.SubTotal = o3.Items.Sum(i => i.Amount);
        o3.TotalAmount = o3.SubTotal;
        db.FoodOrders.Add(o3);

        // 4. Staged at Pass (Ready for IRD Dispatch) (Room 510)
        var o4 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 510,
            RoomName = "510",
            GuestName = "Dr. Sameer Kapoor",
            MobileNo = "9445566778",
            Notes = "GATE3-DEMO-READY",
            Status = RoomServiceStatus.Ready,
            CreatedAt = DateTime.UtcNow.AddMinutes(-18)
        };
        o4.Items.Add(new FoodOrderItem
        {
            FoodItemId = kebab?.Id ?? 2,
            ItemName = kebab?.Name ?? "Tandoori Jheenga",
            Price = 850m,
            BasePrice = 850m,
            Quantity = 1,
            Amount = 850m,
            KitchenStatus = KitchenItemStatus.Ready,
            KitchenStationSnapshot = "Tandoor",
            CourseType = KitchenCourseType.Starter,
            PreparationStartedAt = DateTime.UtcNow.AddMinutes(-16),
            ReadyAt = DateTime.UtcNow.AddMinutes(-2)
        });
        o4.SubTotal = o4.Items.Sum(i => i.Amount);
        o4.TotalAmount = o4.SubTotal;
        db.FoodOrders.Add(o4);

        // 5. Out For Delivery (Room 108) with Assigned Runner
        var o5 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 108,
            RoomName = "108",
            GuestName = "Ananya Sen",
            MobileNo = "9001122334",
            Notes = "GATE3-DEMO-OUT",
            Status = RoomServiceStatus.OutForDelivery,
            AssignedRunnerName = "Ramesh Kumar (Staff #408)",
            DispatchedAt = DateTime.UtcNow.AddMinutes(-5),
            CreatedAt = DateTime.UtcNow.AddMinutes(-22)
        };
        o5.Items.Add(new FoodOrderItem
        {
            FoodItemId = mocktail?.Id ?? 1,
            ItemName = mocktail?.Name ?? "Fresh Mint Lemonade",
            Price = 280m,
            BasePrice = 280m,
            Quantity = 2,
            Amount = 560m,
            KitchenStatus = KitchenItemStatus.Ready,
            KitchenStationSnapshot = "Bar",
            CourseType = KitchenCourseType.Beverage
        });
        o5.SubTotal = o5.Items.Sum(i => i.Amount);
        o5.TotalAmount = o5.SubTotal;
        db.FoodOrders.Add(o5);

        // 6. Delivered Order with Tray Pickup Requested (Room 202)
        var o6 = new FoodOrder
        {
            PropertyId = 1,
            VenueId = irdVenue?.Id,
            RoomId = 202,
            RoomName = "202",
            GuestName = "Col. Rajesh Rathore",
            MobileNo = "9887766554",
            Notes = "GATE3-DEMO-TRAY",
            Status = RoomServiceStatus.Delivered,
            AssignedRunnerName = "Sunita Rao",
            TrayStatus = TrayClearanceStatus.PickupRequested,
            TrayRequestedAt = DateTime.UtcNow.AddMinutes(-15),
            CreatedAt = DateTime.UtcNow.AddMinutes(-50)
        };
        o6.Items.Add(new FoodOrderItem
        {
            FoodItemId = dalMakhani?.Id ?? 5,
            ItemName = dalMakhani?.Name ?? "Dal Makhani",
            Price = 520m,
            BasePrice = 520m,
            Quantity = 1,
            Amount = 520m,
            KitchenStatus = KitchenItemStatus.Completed,
            KitchenStationSnapshot = "Indian",
            CourseType = KitchenCourseType.Main
        });
        o6.SubTotal = o6.Items.Sum(i => i.Amount);
        o6.TotalAmount = o6.SubTotal;
        db.FoodOrders.Add(o6);

        await db.SaveChangesAsync();
    }
}
