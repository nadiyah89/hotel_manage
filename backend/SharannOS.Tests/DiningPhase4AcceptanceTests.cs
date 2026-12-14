using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class DiningPhase4AcceptanceTests
{
    private sealed class RecordingAutomationEngine : IAutomationEngine
    {
        public List<(string EventType, string EntityName, string EntityId)> Published { get; } = new();

        public Task<AutomationEvent> PublishAsync(
            string eventType,
            string entityName,
            string entityId,
            object? payload = null,
            int propertyId = 1,
            string actor = "System",
            bool dispatchImmediately = true)
        {
            Published.Add((eventType, entityName, entityId));
            return Task.FromResult(new AutomationEvent
            {
                EventType = eventType,
                EntityName = entityName,
                EntityId = entityId,
                PropertyId = propertyId,
                EmittedBy = actor
            });
        }

        public Task<List<AutomationRule>> GetRulesAsync(int propertyId = 1) => Task.FromResult(new List<AutomationRule>());
        public Task<AutomationRule?> GetRuleByIdAsync(int ruleId) => Task.FromResult<AutomationRule?>(null);
        public Task<bool> UpdateRuleAsync(AutomationRule rule) => Task.FromResult(true);
        public Task EnsureDefaultRulesAsync(int propertyId = 1) => Task.CompletedTask;
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);
        return (db, connection);
    }

    private static RoomServiceWorkflowService CreateWorkflow(ApplicationDbContext db, IAutomationEngine? automationEngine = null)
    {
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var tax = new TaxService();
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        return new RoomServiceWorkflowService(
            db,
            posting,
            NullLogger<RoomServiceWorkflowService>.Instance,
            null,
            audit,
            automationEngine);
    }

    [Fact]
    public async Task FoodOrderLifecycle_PublishesExistingAutomationEvents()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 402, Name = "402", Status = 1, PropertyId = 1 });
        db.FoodItems.Add(new FoodItem
        {
            Id = 9101,
            Name = "Truffle Khichdi",
            Price = 850m,
            IsAvailable = true,
            KitchenStation = "Indian"
        });
        await db.SaveChangesAsync();

        var automation = new RecordingAutomationEngine();
        var workflow = CreateWorkflow(db, automation);

        var (error, order) = await workflow.CreateRoomServiceOrderAsync(402, "Guest A", "9999999999", new[] { (9101, 1) });
        Assert.Null(error);
        Assert.NotNull(order);

        var item = await db.FoodOrderItems.SingleAsync(i => i.FoodOrderId == order!.Id);
        await workflow.TransitionItemStatusAsync(item.Id, KitchenItemStatus.Ready, "Chef");
        await workflow.TransitionOrderStatusAsync(order!.Id, RoomServiceStatus.Delivered, "Runner");

        Assert.Contains(automation.Published, e => e.EventType == AutomationEventTypes.FoodOrderPlaced && e.EntityId == order.Id.ToString());
        Assert.Contains(automation.Published, e => e.EventType == AutomationEventTypes.FoodOrderReady && e.EntityId == order.Id.ToString());
        Assert.Contains(automation.Published, e => e.EventType == AutomationEventTypes.FoodOrderDelivered && e.EntityId == order.Id.ToString());
    }

    [Fact]
    public async Task DiningOperationalAttention_OpensAndResolvesKitchenReadyDeliveryAndTrayGaps()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        var kitchenOrder = new FoodOrder
        {
            Id = 9201,
            RoomName = "402",
            GuestName = "Kitchen Delay",
            MobileNo = "9999999999",
            Status = RoomServiceStatus.Preparing,
            CreatedAt = now.AddMinutes(-50),
            PropertyId = 1
        };
        var readyOrder = new FoodOrder
        {
            Id = 9202,
            VenueId = 1,
            TableNumber = "12",
            OrderSource = "TableDining",
            GuestName = "Table Guest",
            MobileNo = "",
            Status = RoomServiceStatus.Ready,
            CreatedAt = now.AddMinutes(-25),
            PropertyId = 1,
            Items =
            {
                new FoodOrderItem
                {
                    FoodItemId = 1,
                    ItemName = "Soup",
                    Quantity = 1,
                    Price = 100,
                    Amount = 100,
                    KitchenStatus = KitchenItemStatus.Ready,
                    ReadyAt = now.AddMinutes(-15)
                }
            }
        };
        var deliveryOrder = new FoodOrder
        {
            Id = 9203,
            RoomName = "604",
            GuestName = "Runner Delay",
            MobileNo = "9999999999",
            Status = RoomServiceStatus.OutForDelivery,
            CreatedAt = now.AddMinutes(-40),
            DispatchedAt = now.AddMinutes(-25),
            PropertyId = 1
        };
        var trayOrder = new FoodOrder
        {
            Id = 9204,
            RoomName = "701",
            GuestName = "Tray Guest",
            MobileNo = "9999999999",
            Status = RoomServiceStatus.Delivered,
            CreatedAt = now.AddHours(-2),
            TrayStatus = TrayClearanceStatus.PickupRequested,
            TrayRequestedAt = now.AddMinutes(-45),
            PropertyId = 1
        };

        db.FoodOrders.AddRange(kitchenOrder, readyOrder, deliveryOrder, trayOrder);
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);

        Assert.Contains(open, i => i.Kind == OperationalAttentionKind.DiningKitchenSla && i.EntityId == "9201");
        Assert.Contains(open, i => i.Kind == OperationalAttentionKind.DiningReadyAtPass && i.EntityId == "9202");
        Assert.Contains(open, i => i.Kind == OperationalAttentionKind.DiningRunnerDelivery && i.EntityId == "9203");
        Assert.Contains(open, i => i.Kind == OperationalAttentionKind.DiningTrayClearance && i.EntityId == "9204");

        kitchenOrder.Status = RoomServiceStatus.Ready;
        kitchenOrder.CreatedAt = now;
        readyOrder.Status = RoomServiceStatus.OutForDelivery;
        readyOrder.DispatchedAt = now;
        deliveryOrder.Status = RoomServiceStatus.Delivered;
        trayOrder.TrayStatus = TrayClearanceStatus.Collected;
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(now.AddMinutes(1));

        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.DiningKitchenSla && i.EntityId == "9201");
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.DiningReadyAtPass && i.EntityId == "9202");
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.DiningRunnerDelivery && i.EntityId == "9203");
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.DiningTrayClearance && i.EntityId == "9204");
    }

    [Fact]
    public void KdsJsonMutations_RequireAntiforgery()
    {
        Assert.Contains(typeof(ValidateAntiForgeryTokenAttribute), typeof(FoodOrdersController).GetMethod(nameof(FoodOrdersController.UpdateItemStatus))!.GetCustomAttributes(false).Select(a => a.GetType()));
        Assert.Contains(typeof(ValidateAntiForgeryTokenAttribute), typeof(FoodOrdersController).GetMethod(nameof(FoodOrdersController.UpdateOrderStatus))!.GetCustomAttributes(false).Select(a => a.GetType()));
        Assert.Contains(typeof(ValidateAntiForgeryTokenAttribute), typeof(FoodOrdersController).GetMethod(nameof(FoodOrdersController.UpdateTrayStatus))!.GetCustomAttributes(false).Select(a => a.GetType()));

        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "wwwroot", "js", "kds.js"));
        Assert.Contains("RequestVerificationToken", script);
        Assert.Contains("__RequestVerificationToken", script);
    }
}
