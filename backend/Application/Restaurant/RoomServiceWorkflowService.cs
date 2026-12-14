using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Restaurant;

public static class RoomServiceStatus
{
    public const string Ordered = "Ordered";
    public const string Accepted = "Accepted";
    public const string Preparing = "Preparing";
    public const string Ready = "Ready";
    public const string OutForDelivery = "OutForDelivery";
    public const string Delivered = "Delivered";
    public const string BilledToRoom = "BilledToRoom";
    public const string Cancelled = "Cancelled";

    public static readonly string[] ActiveStatuses = [Ordered, Accepted, Preparing, Ready, OutForDelivery];
}

/// <summary>
/// Authoritative application service governing Room Service and Kitchen Display System (KDS) workflows.
/// Supports independent item-level kitchen station execution, deterministic order aggregation,
/// runner persistence, and folio posting.
/// </summary>
public class RoomServiceWorkflowService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    ILogger<RoomServiceWorkflowService>? logger = null,
    INightAuditService? nightAuditService = null,
    HotelAuditService? auditService = null,
    IAutomationEngine? automationEngine = null)
{
    public async Task<(string? Error, FoodOrder? Order)> CreateRoomServiceOrderAsync(
        int roomId,
        string guestName,
        string? mobile,
        (int ItemId, int Quantity)[] items,
        string? notes = null,
        string actor = "Guest",
        int? propertyId = null)
    {
        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1 && (!propertyId.HasValue || r.PropertyId == propertyId.Value));
        if (room == null) return ("Selected room does not exist or is inactive.", null);

        if (items.Length == 0) return ("Order must contain at least one item.", null);

        var itemIds = items.Select(i => i.ItemId).ToList();
        var menuItems = await db.FoodItems
            .Include(f => f.MenuCategory)
            .Where(f => f.IsAvailable && itemIds.Contains(f.Id) &&
                        (!propertyId.HasValue ||
                         (f.VenueId.HasValue && db.DiningVenues.Any(v => v.Id == f.VenueId.Value && v.PropertyId == propertyId.Value)) ||
                         (f.MenuId.HasValue && db.DiningMenus.Any(m => m.Id == f.MenuId.Value && m.Venue != null && m.Venue.PropertyId == propertyId.Value)) ||
                         (f.CategoryId.HasValue && db.MenuCategories.Any(c => c.Id == f.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == propertyId.Value))))
            .ToDictionaryAsync(f => f.Id);

        var order = new FoodOrder
        {
            PropertyId = room.PropertyId,
            RoomId = roomId,
            RoomName = room.Name,
            GuestName = guestName.Trim(),
            MobileNo = mobile?.Trim() ?? string.Empty,
            Notes = notes?.Trim() ?? string.Empty,
            Status = RoomServiceStatus.Ordered,
            PaymentMethod = "Bill To Room",
            PaymentStatus = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        foreach (var reqItem in items)
        {
            if (reqItem.Quantity <= 0) continue;
            if (!menuItems.TryGetValue(reqItem.ItemId, out var menuItem))
                return ($"Menu item #{reqItem.ItemId} is unavailable.", null);

            var lineAmount = menuItem.Price * reqItem.Quantity;

            // Safe course determination for new orders
            var course = DetermineCourse(menuItem);

            order.Items.Add(new FoodOrderItem
            {
                FoodItemId = menuItem.Id,
                ItemName = menuItem.Name,
                Price = menuItem.Price,
                BasePrice = menuItem.Price,
                Quantity = reqItem.Quantity,
                Amount = lineAmount,
                KitchenStatus = KitchenItemStatus.Queued,
                KitchenStationSnapshot = !string.IsNullOrWhiteSpace(menuItem.KitchenStation) ? menuItem.KitchenStation.Trim() : "Main Kitchen",
                CourseType = course
            });
        }

        if (order.Items.Count == 0)
            return ("All order items had zero quantity.", null);

        order.SubTotal = order.Items.Sum(i => i.Amount);
        order.TotalAmount = order.SubTotal;

        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();

        // Audit order creation
        if (auditService != null)
        {
            var bizDate = nightAuditService != null 
                ? (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.ToString("yyyy-MM-dd")
                : DateTime.UtcNow.ToString("yyyy-MM-dd");

            await auditService.LogAsync(
                entityName: "FoodOrder",
                entityId: order.Id.ToString(),
                action: "OrderCreated",
                actor: actor,
                details: new { order.Id, order.RoomName, order.GuestName, ItemCount = order.Items.Count, order.TotalAmount, BusinessDate = bizDate });
        }

        logger?.LogInformation("[SharannOS Dining] Room service order {OrderId} placed for Room {RoomName} by {Actor}. Total: {Total}.",
            order.Id, room.Name, actor, order.TotalAmount);

        await PublishFoodOrderEventAsync(AutomationEventTypes.FoodOrderPlaced, order, actor);

        return (null, order);
    }

    /// <summary>
    /// Independent item status transition performed by a kitchen station chef.
    /// Recalculates and deterministically aggregates master FoodOrder.Status.
    /// </summary>
    public async Task<(string? Error, string? NewItemStatus, string? NewOrderStatus)> TransitionItemStatusAsync(
        int orderItemId,
        string targetStatus,
        string actor = "KitchenStaff",
        int? propertyId = null)
    {
        var item = await db.FoodOrderItems
            .Include(i => i.FoodOrder)
            .ThenInclude(o => o!.Items)
            .FirstOrDefaultAsync(i => i.Id == orderItemId && (!propertyId.HasValue || (i.FoodOrder != null && i.FoodOrder.PropertyId == propertyId.Value)));

        if (item == null || item.FoodOrder == null)
            return ("Order item not found.", null, null);

        var order = item.FoodOrder;
        if (order.Status == RoomServiceStatus.Cancelled)
            return ("Cannot update item for a cancelled order.", null, null);

        if (order.Status == RoomServiceStatus.Delivered || order.Status == RoomServiceStatus.BilledToRoom)
            return ("Cannot modify items on an already delivered or billed order.", null, null);

        targetStatus = targetStatus.Trim();

        // Idempotency: same status retry is safe
        if (item.KitchenStatus == targetStatus)
            return (null, item.KitchenStatus, order.Status);

        // Transition validity checks
        if (item.KitchenStatus == KitchenItemStatus.Completed && targetStatus != KitchenItemStatus.Completed)
            return ("Cannot transition a completed item.", null, null);

        if (item.KitchenStatus == KitchenItemStatus.Cancelled && targetStatus != KitchenItemStatus.Cancelled)
            return ("Cannot transition a cancelled item.", null, null);

        var previousStatus = item.KitchenStatus;
        item.KitchenStatus = targetStatus;

        if (targetStatus == KitchenItemStatus.Preparing && item.PreparationStartedAt == null)
        {
            item.PreparationStartedAt = DateTime.UtcNow;
        }
        else if (targetStatus == KitchenItemStatus.Ready)
        {
            item.ReadyAt = DateTime.UtcNow;
        }

        // Recalculate Master Order Status Aggregation
        var previousOrderStatus = order.Status;
        RecalculateMasterOrderStatus(order);

        await db.SaveChangesAsync();

        if (order.Status == RoomServiceStatus.Ready && previousOrderStatus != RoomServiceStatus.Ready)
        {
            await PublishFoodOrderEventAsync(AutomationEventTypes.FoodOrderReady, order, actor);
        }

        // Audit item transition
        if (auditService != null)
        {
            var bizDate = nightAuditService != null
                ? (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.ToString("yyyy-MM-dd")
                : DateTime.UtcNow.ToString("yyyy-MM-dd");

            await auditService.LogAsync(
                entityName: "FoodOrderItem",
                entityId: item.Id.ToString(),
                action: "ItemStatusChanged",
                actor: actor,
                details: new
                {
                    OrderId = order.Id,
                    item.ItemName,
                    Station = item.KitchenStationSnapshot,
                    PreviousStatus = previousStatus,
                    NewStatus = targetStatus,
                    PreviousOrderStatus = previousOrderStatus,
                    NewOrderStatus = order.Status,
                    BusinessDate = bizDate
                });
        }

        logger?.LogInformation("[SharannOS Dining] Item {ItemId} ({ItemName}) in Order #{OrderId} changed: {Prev} -> {New}. Order status: {OrderStatus}",
            item.Id, item.ItemName, order.Id, previousStatus, targetStatus, order.Status);

        return (null, item.KitchenStatus, order.Status);
    }

    /// <summary>
    /// Master FoodOrder status transition (e.g. Accept, Dispatch, Deliver, Cancel).
    /// Enforces dispatch prerequisites (all non-cancelled items must be Ready/Completed).
    /// </summary>
    public async Task<string?> TransitionOrderStatusAsync(
        int orderId,
        string targetStatus,
        string actor = "Staff",
        string? runnerName = null,
        int? propertyId = null)
    {
        var order = await db.FoodOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && (!propertyId.HasValue || o.PropertyId == propertyId.Value));

        if (order == null) return "Food order not found.";

        if (order.Status == RoomServiceStatus.Cancelled)
            return "Cannot update status of a cancelled order.";

        if (order.Status == RoomServiceStatus.BilledToRoom && targetStatus != RoomServiceStatus.BilledToRoom)
            return "Cannot modify an order that has already been billed to a room.";

        targetStatus = targetStatus.Trim();

        // Idempotency: same status retry
        if (order.Status == targetStatus)
            return null;

        // Validation for OutForDelivery (IRD Dispatch)
        if (targetStatus == RoomServiceStatus.OutForDelivery)
        {
            var nonCancelledItems = order.Items.Where(i => i.KitchenStatus != KitchenItemStatus.Cancelled).ToList();
            if (nonCancelledItems.Count > 0)
            {
                var anyNotReady = nonCancelledItems.Any(i => i.KitchenStatus != KitchenItemStatus.Ready && i.KitchenStatus != KitchenItemStatus.Completed);
                if (anyNotReady)
                    return "Cannot dispatch order: all kitchen items must be Ready at the pass before dispatch.";
            }

            order.DispatchedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(runnerName))
            {
                order.AssignedRunnerName = runnerName.Trim();
            }
        }

        // Validation for Delivered: Advance all active items to Completed
        if (targetStatus == RoomServiceStatus.Delivered)
        {
            foreach (var it in order.Items.Where(i => i.KitchenStatus != KitchenItemStatus.Cancelled))
            {
                it.KitchenStatus = KitchenItemStatus.Completed;
            }

            if (order.TrayStatus == TrayClearanceStatus.NotRequired)
            {
                order.TrayStatus = TrayClearanceStatus.Pending;
            }
        }

        // Validation for Cancelled: Cancel all items
        if (targetStatus == RoomServiceStatus.Cancelled)
        {
            foreach (var it in order.Items)
            {
                it.KitchenStatus = KitchenItemStatus.Cancelled;
            }
        }

        // Validation for Accepted: If master is accepted, Queued items remain Queued but order reflects Accepted
        var prevStatus = order.Status;
        order.Status = targetStatus;
        await db.SaveChangesAsync();

        if (targetStatus == RoomServiceStatus.Ready && prevStatus != RoomServiceStatus.Ready)
        {
            await PublishFoodOrderEventAsync(AutomationEventTypes.FoodOrderReady, order, actor);
        }
        else if (targetStatus == RoomServiceStatus.Delivered && prevStatus != RoomServiceStatus.Delivered)
        {
            await PublishFoodOrderEventAsync(AutomationEventTypes.FoodOrderDelivered, order, actor);
        }

        // Audit status transition
        if (auditService != null)
        {
            var bizDate = nightAuditService != null
                ? (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.ToString("yyyy-MM-dd")
                : DateTime.UtcNow.ToString("yyyy-MM-dd");

            await auditService.LogAsync(
                entityName: "FoodOrder",
                entityId: order.Id.ToString(),
                action: "StatusChanged",
                actor: actor,
                details: new
                {
                    order.Id,
                    PreviousStatus = prevStatus,
                    NewStatus = targetStatus,
                    Runner = order.AssignedRunnerName,
                    BusinessDate = bizDate
                });
        }

        logger?.LogInformation("[SharannOS Dining] Order {OrderId} transitioned to {Status} by {Actor} (Runner: {Runner}).",
            orderId, targetStatus, actor, order.AssignedRunnerName);

        return null;
    }

    /// <summary>
    /// Deterministic aggregation of master FoodOrder status from its child items.
    /// </summary>
    public static void RecalculateMasterOrderStatus(FoodOrder order)
    {
        // Terminal order statuses remain locked
        if (order.Status == RoomServiceStatus.BilledToRoom ||
            order.Status == RoomServiceStatus.Delivered ||
            order.Status == RoomServiceStatus.OutForDelivery)
        {
            return;
        }

        var activeItems = order.Items.Where(i => i.KitchenStatus != KitchenItemStatus.Cancelled).ToList();

        // 1. All items cancelled
        if (activeItems.Count == 0)
        {
            order.Status = RoomServiceStatus.Cancelled;
            return;
        }

        // 2. All active items Ready or Completed -> Master is Ready
        if (activeItems.All(i => i.KitchenStatus == KitchenItemStatus.Ready || i.KitchenStatus == KitchenItemStatus.Completed))
        {
            order.Status = RoomServiceStatus.Ready;
            return;
        }

        // 3. At least one item Preparing -> Master is Preparing
        if (activeItems.Any(i => i.KitchenStatus == KitchenItemStatus.Preparing || i.KitchenStatus == KitchenItemStatus.Ready))
        {
            order.Status = RoomServiceStatus.Preparing;
            return;
        }

        // 4. All active items are Queued -> Keep Ordered or Accepted
        if (activeItems.All(i => i.KitchenStatus == KitchenItemStatus.Queued))
        {
            if (order.Status != RoomServiceStatus.Accepted)
            {
                order.Status = RoomServiceStatus.Ordered;
            }
        }
    }

    public async Task<string?> RequestTrayPickupAsync(int orderId, string actor = "Guest", int? propertyId = null)
    {
        var order = await LoadOrderAsync(orderId, propertyId);
        if (order == null) return "Food order not found.";

        order.TrayStatus = TrayClearanceStatus.PickupRequested;
        order.TrayRequestedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (auditService != null)
        {
            var bizDate = nightAuditService != null
                ? (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.ToString("yyyy-MM-dd")
                : DateTime.UtcNow.ToString("yyyy-MM-dd");

            await auditService.LogAsync(
                entityName: "FoodOrder",
                entityId: order.Id.ToString(),
                action: "TrayPickupRequested",
                actor: actor,
                details: new { order.Id, order.RoomName, BusinessDate = bizDate });
        }

        logger?.LogInformation("[SharannOS Dining] Tray pickup requested for Order #{OrderId} (Room {Room}) by {Actor}.",
            orderId, order.RoomName, actor);

        return null;
    }

    public async Task<string?> MarkTrayCollectedAsync(int orderId, string actor = "Staff", int? propertyId = null)
    {
        var order = await LoadOrderAsync(orderId, propertyId);
        if (order == null) return "Food order not found.";

        order.TrayStatus = TrayClearanceStatus.Collected;
        order.TrayCollectedAt = DateTime.UtcNow;
        order.TrayCollectedBy = actor.Trim();
        await db.SaveChangesAsync();

        if (auditService != null)
        {
            var bizDate = nightAuditService != null
                ? (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.ToString("yyyy-MM-dd")
                : DateTime.UtcNow.ToString("yyyy-MM-dd");

            await auditService.LogAsync(
                entityName: "FoodOrder",
                entityId: order.Id.ToString(),
                action: "TrayCollected",
                actor: actor,
                details: new { order.Id, order.RoomName, CollectedBy = actor, BusinessDate = bizDate });
        }

        logger?.LogInformation("[SharannOS Dining] Tray collected for Order #{OrderId} by {Actor}.",
            orderId, actor);

        return null;
    }

    public async Task<FolioPostingResult> BillOrderToRoomFolioAsync(int orderId, string actor = "Staff", int? propertyId = null)
    {
        var result = await folioPostingService.PostFoodOrderToFolioAsync(orderId, actor, propertyId: propertyId);
        if (result.Success)
        {
            var order = await LoadOrderAsync(orderId, propertyId);
            if (order != null)
            {
                order.Status = RoomServiceStatus.BilledToRoom;
                order.PaymentStatus = "BilledToRoom";
                await db.SaveChangesAsync();
            }
        }
        return result;
    }

    public async Task<List<FoodOrder>> GetKitchenQueueAsync(string? stationFilter = null)
    {
        var query = db.FoodOrders
            .Include(o => o.Items)
            .Where(o => o.Status == RoomServiceStatus.Ordered ||
                        o.Status == RoomServiceStatus.Accepted ||
                        o.Status == RoomServiceStatus.Preparing ||
                        o.Status == RoomServiceStatus.Ready);

        if (!string.IsNullOrWhiteSpace(stationFilter) && !stationFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(o => o.Items.Any(i => i.KitchenStationSnapshot == stationFilter));
        }

        return await query.OrderBy(o => o.CreatedAt).ToListAsync();
    }

    public async Task<List<FoodOrder>> GetDeliveryQueueAsync()
    {
        return await db.FoodOrders
            .Include(o => o.Items)
            .Where(o => o.Status == RoomServiceStatus.Ready ||
                        o.Status == RoomServiceStatus.OutForDelivery)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<FoodOrder>> GetTrayClearanceQueueAsync()
    {
        return await db.FoodOrders
            .Where(o => o.TrayStatus == TrayClearanceStatus.PickupRequested ||
                        o.TrayStatus == TrayClearanceStatus.Pending)
            .OrderByDescending(o => o.TrayRequestedAt ?? o.CreatedAt)
            .ToListAsync();
    }

    private async Task<FoodOrder?> LoadOrderAsync(int orderId, int? propertyId)
    {
        return await db.FoodOrders.FirstOrDefaultAsync(o => o.Id == orderId && (!propertyId.HasValue || o.PropertyId == propertyId.Value));
    }

    private static string DetermineCourse(FoodItem item)
    {
        var cat = (item.Category ?? string.Empty).ToLowerInvariant();
        var menuCat = (item.MenuCategory?.Name ?? string.Empty).ToLowerInvariant();
        var station = (item.KitchenStation ?? string.Empty).ToLowerInvariant();

        if (cat.Contains("beverage") || cat.Contains("drink") || menuCat.Contains("beverage") || station == "bar")
            return KitchenCourseType.Beverage;

        if (cat.Contains("starter") || cat.Contains("appetizer") || cat.Contains("snack") || menuCat.Contains("starter") || menuCat.Contains("appetizer") || station == "tandoor")
            return KitchenCourseType.Starter;

        if (cat.Contains("soup") || menuCat.Contains("soup"))
            return KitchenCourseType.Soup;

        if (cat.Contains("dessert") || menuCat.Contains("dessert") || station == "pastry" || station == "bakery")
            return KitchenCourseType.Dessert;

        if (cat.Contains("main") || menuCat.Contains("main") || station == "main kitchen" || station == "indian" || station == "continental")
            return KitchenCourseType.Main;

        return KitchenCourseType.Unknown;
    }

    private async Task PublishFoodOrderEventAsync(string eventType, FoodOrder order, string actor)
    {
        if (automationEngine == null)
        {
            return;
        }

        await automationEngine.PublishAsync(
            eventType,
            nameof(FoodOrder),
            order.Id.ToString(),
            new
            {
                order.Id,
                OrderNumber = $"ORD-{order.Id:D4}",
                order.PropertyId,
                order.RoomId,
                order.RoomName,
                order.VenueId,
                order.DiningTableId,
                order.TableNumber,
                order.OrderSource,
                order.GuestName,
                order.Status,
                order.TotalAmount
            },
            order.PropertyId,
            actor);
    }
}
