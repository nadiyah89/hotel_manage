using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class Phase3KdsItemExecutionTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        // Ensure active business date exists
        if (!await db.HotelBusinessDates.AnyAsync())
        {
            db.HotelBusinessDates.Add(new HotelBusinessDate
            {
                CurrentBusinessDate = new DateTime(2026, 9, 12),
                IsOpen = true,
                OpenedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return (db, connection);
    }

    private static RoomServiceWorkflowService CreateWorkflow(ApplicationDbContext db)
    {
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var taxOptions = Microsoft.Extensions.Options.Options.Create(new TaxOptions
        {
            RoomStandardRate = 0.12m,
            RoomLuxuryRate = 0.18m,
            LuxuryThreshold = 7500m,
            FoodRate = 0.05m,
            ServiceRate = 0.05m
        });
        var taxService = new TaxService(taxOptions);
        var ledgerService = new FolioLedgerService(db, taxService, auditService, NullLogger<FolioLedgerService>.Instance);
        var folioPosting = new FolioPostingService(db, ledgerService, auditService, NullLogger<FolioPostingService>.Instance);
        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        return new RoomServiceWorkflowService(db, folioPosting, NullLogger<RoomServiceWorkflowService>.Instance, nightAudit, auditService);
    }

    private static Room CreateTestRoom(int id, string name) =>
        new()
        {
            ID = id,
            Name = name,
            Floor = 4,
            RoomType = "Deluxe",
            BedType = "King Size",
            Price = 6000,
            Occupancy = 2,
            Extension = id,
            Adult = 2,
            Children = 0,
            ExtraAdult = 1000,
            Status = 1
        };

    [Fact]
    public async Task ItemStationSnapshot_PreservedWhenMenuDishEditedLater()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(402, "Palace Suite 402");
            db.Room.Add(room);

            var dish = new FoodItem
            {
                Id = 501,
                Name = "Murgh Malai Kebab",
                Price = 650m,
                KitchenStation = "Tandoor",
                Category = "Starters",
                IsAvailable = true
            };
            db.FoodItems.Add(dish);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (err, order) = await workflow.CreateRoomServiceOrderAsync(
                roomId: 402,
                guestName: "Maharaja Arvind",
                mobile: "9988776655",
                items: new[] { (501, 1) },
                notes: "Less spicy",
                actor: "Butler");

            Assert.Null(err);
            Assert.NotNull(order);

            var createdItem = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id);
            Assert.Equal("Tandoor", createdItem.KitchenStationSnapshot);
            Assert.Equal(KitchenCourseType.Starter, createdItem.CourseType);
            Assert.Equal(KitchenItemStatus.Queued, createdItem.KitchenStatus);

            // Chef later edits the menu dish and reassigns it to "Main Kitchen"
            dish.KitchenStation = "Main Kitchen";
            await db.SaveChangesAsync();

            // Historical in-flight order item snapshot remains 100% immutable
            var reloadedItem = await db.FoodOrderItems.AsNoTracking().FirstAsync(i => i.Id == createdItem.Id);
            Assert.Equal("Tandoor", reloadedItem.KitchenStationSnapshot);
        }
    }

    [Fact]
    public async Task IndependentItemTransitions_And_DeterministicOrderAggregation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(403, "Deluxe 403");
            db.Room.Add(room);

            var drink = new FoodItem { Id = 601, Name = "Saffron Shikanji", Price = 350m, KitchenStation = "Bar", Category = "Beverages", IsAvailable = true };
            var main = new FoodItem { Id = 602, Name = "Paneer Butter Masala", Price = 550m, KitchenStation = "Indian", Category = "Main Course", IsAvailable = true };
            db.FoodItems.AddRange(drink, main);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(403, "Rohan Verma", "9811223344", new[] { (601, 1), (602, 1) });
            Assert.NotNull(order);
            Assert.Equal(RoomServiceStatus.Ordered, order.Status);

            var drinkItem = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id && i.FoodItemId == 601);
            var mainItem = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id && i.FoodItemId == 602);

            // 1. Bar starts preparing the drink -> Order becomes Preparing
            var (err1, itemStatus1, orderStatus1) = await workflow.TransitionItemStatusAsync(drinkItem.Id, KitchenItemStatus.Preparing, "Bartender Alex");
            Assert.Null(err1);
            Assert.Equal(KitchenItemStatus.Preparing, itemStatus1);
            Assert.Equal(RoomServiceStatus.Preparing, orderStatus1);

            // 2. Bar finishes drink and marks it Ready -> Order remains Preparing because main is still Queued!
            var (err2, itemStatus2, orderStatus2) = await workflow.TransitionItemStatusAsync(drinkItem.Id, KitchenItemStatus.Ready, "Bartender Alex");
            Assert.Null(err2);
            Assert.Equal(KitchenItemStatus.Ready, itemStatus2);
            Assert.Equal(RoomServiceStatus.Preparing, orderStatus2);

            // 3. Indian station starts main -> Order remains Preparing
            await workflow.TransitionItemStatusAsync(mainItem.Id, KitchenItemStatus.Preparing, "Chef Sharma");
            var currentOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.Preparing, currentOrder!.Status);

            // 4. Indian station marks main Ready -> NOW all items are Ready! Order deterministically flips to Ready!
            var (err4, itemStatus4, orderStatus4) = await workflow.TransitionItemStatusAsync(mainItem.Id, KitchenItemStatus.Ready, "Chef Sharma");
            Assert.Null(err4);
            Assert.Equal(KitchenItemStatus.Ready, itemStatus4);
            Assert.Equal(RoomServiceStatus.Ready, orderStatus4);
        }
    }

    [Fact]
    public async Task MasterOrderAggregation_IgnoresCancelledItems()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(404, "Deluxe 404");
            db.Room.Add(room);

            var d1 = new FoodItem { Id = 701, Name = "Item 1", Price = 200m, KitchenStation = "Pantry", Category = "Starters", IsAvailable = true };
            var d2 = new FoodItem { Id = 702, Name = "Item 2", Price = 300m, KitchenStation = "Pastry", Category = "Desserts", IsAvailable = true };
            db.FoodItems.AddRange(d1, d2);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(404, "Pooja Hegde", "9112233445", new[] { (701, 1), (702, 1) });
            Assert.NotNull(order);

            var item1 = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id && i.FoodItemId == 701);
            var item2 = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id && i.FoodItemId == 702);

            // Item 1 is cancelled due to 86
            await workflow.TransitionItemStatusAsync(item1.Id, KitchenItemStatus.Cancelled, "Chef");

            // Item 2 is marked Ready
            var (_, _, orderStatus) = await workflow.TransitionItemStatusAsync(item2.Id, KitchenItemStatus.Ready, "Pastry Chef");

            // Master order should become Ready because all non-cancelled items are ready
            Assert.Equal(RoomServiceStatus.Ready, orderStatus);
        }
    }

    [Fact]
    public async Task IRDDispatch_BlockedUntilAllActiveItemsReady()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(405, "Deluxe 405");
            db.Room.Add(room);

            var dish = new FoodItem { Id = 801, Name = "Tandoori Roti", Price = 60m, KitchenStation = "Tandoor", Category = "Breads", IsAvailable = true };
            db.FoodItems.Add(dish);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(405, "Vikramaditya", "9445566778", new[] { (801, 2) });
            Assert.NotNull(order);

            var item = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id);

            // Item is still Queued; attempting to dispatch must fail
            var dispatchErr1 = await workflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.OutForDelivery, "Dispatcher", "Runner 101");
            Assert.NotNull(dispatchErr1);
            Assert.Contains("must be Ready at the pass before dispatch", dispatchErr1);

            // Mark item Ready
            await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Ready, "Chef");

            // Dispatch now succeeds
            var dispatchErr2 = await workflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.OutForDelivery, "Dispatcher", "Runner Rajesh K");
            Assert.Null(dispatchErr2);

            var dispatchedOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.OutForDelivery, dispatchedOrder!.Status);
            Assert.Equal("Runner Rajesh K", dispatchedOrder.AssignedRunnerName);
            Assert.NotNull(dispatchedOrder.DispatchedAt);
        }
    }

    [Fact]
    public async Task RunnerPersistence_SurvivesReadModelReconstruction()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(406, "Royal Villa 406");
            db.Room.Add(room);

            var dish = new FoodItem { Id = 901, Name = "Dal Makhani", Price = 450m, KitchenStation = "Indian", Category = "Main Course", IsAvailable = true };
            db.FoodItems.Add(dish);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(406, "Lord Sterling", "9000011111", new[] { (901, 1) });
            Assert.NotNull(order);

            var item = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order.Id);
            await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Ready, "Chef");
            await workflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.OutForDelivery, "Dispatcher", "Staff #504 - Sunita R");

            // Query via clean fresh context to test persistence
            var freshOrder = await db.FoodOrders.AsNoTracking().FirstAsync(o => o.Id == order.Id);
            Assert.Equal("Staff #504 - Sunita R", freshOrder.AssignedRunnerName);
            Assert.NotNull(freshOrder.DispatchedAt);

            // Delivery queue projection includes runner
            var deliveryQueue = await workflow.GetDeliveryQueueAsync();
            var queueEntry = deliveryQueue.First(o => o.Id == order.Id);
            Assert.Equal("Staff #504 - Sunita R", queueEntry.AssignedRunnerName);
        }
    }

    [Fact]
    public async Task IdempotentItemTransition_DoubleTapProtected()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(407, "Deluxe 407");
            db.Room.Add(room);

            var dish = new FoodItem { Id = 1001, Name = "Filter Coffee", Price = 180m, KitchenStation = "Bar", Category = "Beverages", IsAvailable = true };
            db.FoodItems.Add(dish);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(407, "Ananya Roy", "9123456780", new[] { (1001, 1) });
            var item = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order!.Id);

            // First tap: Preparing
            var (err1, status1, _) = await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Preparing, "Chef");
            Assert.Null(err1);
            Assert.Equal(KitchenItemStatus.Preparing, status1);

            // Rapid second tap: Preparing
            var (err2, status2, _) = await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Preparing, "Chef");
            Assert.Null(err2);
            Assert.Equal(KitchenItemStatus.Preparing, status2);
        }
    }

    [Fact]
    public async Task TrayClearance_RemainsCompletelyIndependentOfFoodOrderStatus()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var room = CreateTestRoom(408, "Deluxe 408");
            db.Room.Add(room);

            var dish = new FoodItem { Id = 1101, Name = "Club Sandwich", Price = 420m, KitchenStation = "Pantry", Category = "Snacks", IsAvailable = true };
            db.FoodItems.Add(dish);
            await db.SaveChangesAsync();

            var workflow = CreateWorkflow(db);
            var (_, order) = await workflow.CreateRoomServiceOrderAsync(408, "Kavita Rao", "9876500000", new[] { (1101, 1) });
            var item = await db.FoodOrderItems.FirstAsync(i => i.FoodOrderId == order!.Id);

            await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Ready, "Chef");
            await workflow.TransitionOrderStatusAsync(order!.Id, RoomServiceStatus.OutForDelivery, "Dispatcher", "Runner Dev");
            await workflow.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.Delivered, "Runner Dev");

            var deliveredOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.Delivered, deliveredOrder!.Status);
            Assert.Equal(TrayClearanceStatus.Pending, deliveredOrder.TrayStatus);

            // Guest requests tray pickup
            await workflow.RequestTrayPickupAsync(order.Id, "Guest Kavita");
            var requestedOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.Delivered, requestedOrder!.Status); // Order status NEVER changed!
            Assert.Equal(TrayClearanceStatus.PickupRequested, requestedOrder.TrayStatus);
            Assert.NotNull(requestedOrder.TrayRequestedAt);

            // Staff collects tray
            await workflow.MarkTrayCollectedAsync(order.Id, "Houseman Vijay");
            var collectedOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.Delivered, collectedOrder!.Status); // Remains Delivered!
            Assert.Equal(TrayClearanceStatus.Collected, collectedOrder.TrayStatus);
            Assert.Equal("Houseman Vijay", collectedOrder.TrayCollectedBy);
            Assert.NotNull(collectedOrder.TrayCollectedAt);
        }
    }

    [Fact]
    public async Task DatabaseUpgrader_SecondRunIsFullyIdempotent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            // Initial counts
            var count1 = await db.FoodOrderItems.CountAsync();

            // Run second upgrade
            await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

            var count2 = await db.FoodOrderItems.CountAsync();
            Assert.Equal(count1, count2);
        }
    }
}
