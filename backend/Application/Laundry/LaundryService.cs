using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Laundry;

/// <summary>
/// Authoritative application service for guest laundry operations, catalog management, and folio posting.
/// </summary>
public class LaundryService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    ILogger<LaundryService>? logger = null,
    PropertyConfigurationService? propertyConfig = null,
    Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null,
    Dotnetdashboard.Application.Operations.OperationalAttentionService? attentionService = null)
{
    public async Task<LaundryOrder> RequestLaundryPickupAsync(LaundryOrder order, int? propertyId = null)
    {
        var targetPropertyId = propertyId ?? (order.RoomId.HasValue
            ? await db.Room.Where(r => r.ID == order.RoomId.Value).Select(r => r.PropertyId).FirstOrDefaultAsync()
            : 1);

        if (propertyConfig != null && !await propertyConfig.IsFeatureEnabledAsync(p => p.EnableLaundryService, targetPropertyId))
        {
            throw new InvalidOperationException("Laundry service is currently disabled for this property.");
        }

        if (!await ScopeMatchesAsync(order, targetPropertyId))
        {
            throw new UnauthorizedAccessException("Laundry order does not belong to the selected property.");
        }

        if (!order.CheckInId.HasValue && order.RoomId.HasValue)
        {
            var activeStay = await db.CheckIns
                .Where(s => s.RoomId == order.RoomId.Value && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
                .OrderByDescending(s => s.CheckInDate)
                .FirstOrDefaultAsync();

            if (activeStay != null)
            {
                order.CheckInId = activeStay.Id;
                order.GuestName = string.IsNullOrWhiteSpace(order.GuestName) ? activeStay.GuestName : order.GuestName;
                order.RoomName = string.IsNullOrWhiteSpace(order.RoomName) ? activeStay.RoomId.ToString() : order.RoomName;
            }
        }

        order.Status = LaundryOrderStatus.PickupRequested;
        order.CreatedAt = DateTime.UtcNow;
        order.TotalAmount = order.Amount + order.TaxAmount;

        db.LaundryOrders.Add(order);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Laundry] Laundry order {OrderId} requested for Room {RoomName}.",
            order.Id, order.RoomName);

        // Operational Attention for Pickup
        if (attentionService != null)
        {
            try
            {
                await attentionService.UpsertOpenAsync(
                    idempotencyKey: $"laundry-pickup-{order.Id}",
                    kind: OperationalAttentionKind.LaundryCollection,
                    department: "Housekeeping",
                    severity: OperationalAttentionSeverity.Normal,
                    entityName: nameof(LaundryOrder),
                    entityId: order.Id.ToString(),
                    reason: $"Laundry pickup requested for Room {order.RoomName} ({order.ItemCount} item(s)).",
                    recommendedAction: "Collect laundry items from resident room and transport to laundry bay.",
                    dueAt: order.CreatedAt.AddHours(2),
                    propertyId: targetPropertyId);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS Laundry] Failed to record operational attention for order {OrderId}", order.Id);
            }
        }

        // Realtime SignalR notification
        if (realtimePublisher != null)
        {
            try
            {
                var tenantId = await db.HotelProperties
                    .Where(p => p.Id == targetPropertyId)
                    .Select(p => p.TenantId)
                    .FirstOrDefaultAsync();

                await realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                {
                    EventId = $"lnd-req-{order.Id}-{Guid.NewGuid():N}",
                    TenantId = tenantId,
                    PropertyId = targetPropertyId,
                    EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.LaundryUpdated,
                    Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping,
                    Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                    Title = "Laundry Pickup Requested",
                    Message = $"Room {order.RoomName}: {order.ItemCount} item(s) requested for {order.ServiceType}.",
                    EntityType = nameof(LaundryOrder),
                    EntityId = order.Id.ToString(),
                    ActionUrl = "/Laundry"
                });
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS Laundry] Failed to dispatch realtime event for order {OrderId}", order.Id);
            }
        }

        // Automation Engine event
        if (automationEngine != null)
        {
            try
            {
                await automationEngine.PublishAsync(
                    eventType: Dotnetdashboard.Domain.Automation.AutomationEventTypes.LaundryRequestCreated,
                    entityName: nameof(LaundryOrder),
                    entityId: order.Id.ToString(),
                    payload: new
                    {
                        order.Id,
                        order.RoomName,
                        order.GuestName,
                        order.ItemCount,
                        order.ServiceType,
                        order.TotalAmount
                    },
                    propertyId: targetPropertyId);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS Laundry] Failed to record automation event for order {OrderId}", order.Id);
            }
        }

        return order;
    }

    public Task<LaundryOrder> CreateOrderAsync(LaundryOrder order, string actor = "Staff", int? propertyId = null)
        => RequestLaundryPickupAsync(order, propertyId);

    public async Task<string?> UpdateStatusAsync(int orderId, string newStatus, string actor = "Staff", int? propertyId = null)
    {
        var order = await LoadScopedAsync(orderId, propertyId);
        if (order == null) return "Laundry order not found.";

        var normalizedStatus = newStatus.Trim();
        if (!LaundryOrderStatus.OrderedFlow.Contains(normalizedStatus) && normalizedStatus != LaundryOrderStatus.Cancelled)
        {
            return $"Unsupported laundry status '{newStatus}'.";
        }

        if (order.Status == LaundryOrderStatus.Delivered && normalizedStatus == LaundryOrderStatus.Delivered)
        {
            return null; // Idempotent
        }

        order.Status = normalizedStatus;
        order.ProcessedBy = actor;

        if (normalizedStatus == LaundryOrderStatus.Collected)
        {
            order.CollectedAt = DateTime.UtcNow;
            if (attentionService != null)
            {
                try { await attentionService.ResolveAsync($"laundry-pickup-{order.Id}"); } catch { }
            }
        }
        else if (normalizedStatus is LaundryOrderStatus.Ready or LaundryOrderStatus.DeliveryRequired)
        {
            if (attentionService != null)
            {
                try
                {
                    var targetPropId = propertyId ?? (order.RoomId.HasValue
                        ? await db.Room.Where(r => r.ID == order.RoomId.Value).Select(r => r.PropertyId).FirstOrDefaultAsync()
                        : 1);

                    await attentionService.UpsertOpenAsync(
                        idempotencyKey: $"laundry-delivery-{order.Id}",
                        kind: OperationalAttentionKind.LaundryDelivery,
                        department: "Housekeeping",
                        severity: OperationalAttentionSeverity.Normal,
                        entityName: nameof(LaundryOrder),
                        entityId: order.Id.ToString(),
                        reason: $"Cleaned laundry ready for delivery to Room {order.RoomName}.",
                        recommendedAction: "Deliver freshly laundered and pressed garments to guest room.",
                        dueAt: DateTime.UtcNow.AddHours(1),
                        propertyId: targetPropId);
                }
                catch { }
            }
        }
        else if (normalizedStatus == LaundryOrderStatus.Delivered)
        {
            order.DeliveredAt = DateTime.UtcNow;
            if (order.TotalAmount <= 0 && order.Amount > 0)
            {
                order.TotalAmount = order.Amount + order.TaxAmount;
            }

            if (!order.IsBilledToFolio && (order.TotalAmount > 0 || order.Amount > 0))
            {
                var posting = await BillToRoomFolioAsync(order.Id, actor, propertyId);
                if (!posting.Success)
                {
                    logger?.LogWarning("[SharannOS Laundry] Delivered order {OrderId} could not be posted to folio: {Error}",
                        order.Id, posting.ErrorMessage);
                }
            }

            if (attentionService != null)
            {
                try
                {
                    await attentionService.ResolveAsync($"laundry-pickup-{order.Id}");
                    await attentionService.ResolveAsync($"laundry-delivery-{order.Id}");
                }
                catch { }
            }

            if (automationEngine != null)
            {
                try
                {
                    var targetPropId = propertyId ?? (order.RoomId.HasValue
                        ? await db.Room.Where(r => r.ID == order.RoomId.Value).Select(r => r.PropertyId).FirstOrDefaultAsync()
                        : 1);

                    await automationEngine.PublishAsync(
                        eventType: Dotnetdashboard.Domain.Automation.AutomationEventTypes.LaundryCompleted,
                        entityName: nameof(LaundryOrder),
                        entityId: order.Id.ToString(),
                        payload: new
                        {
                            order.Id,
                            order.RoomName,
                            order.GuestName,
                            order.TotalAmount,
                            order.IsBilledToFolio,
                            order.FolioItemId
                        },
                        propertyId: targetPropId);
                }
                catch { }
            }
        }
        else if (normalizedStatus == LaundryOrderStatus.Cancelled)
        {
            if (attentionService != null)
            {
                try
                {
                    await attentionService.ResolveAsync($"laundry-pickup-{order.Id}");
                    await attentionService.ResolveAsync($"laundry-delivery-{order.Id}");
                }
                catch { }
            }
        }

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Laundry] Order {OrderId} status updated to {Status} by {Actor}.",
            orderId, newStatus, actor);

        // SignalR event
        if (realtimePublisher != null)
        {
            try
            {
                var targetPropId = propertyId ?? (order.RoomId.HasValue
                    ? await db.Room.Where(r => r.ID == order.RoomId.Value).Select(r => r.PropertyId).FirstOrDefaultAsync()
                    : 1);

                var tenantId = await db.HotelProperties
                    .Where(p => p.Id == targetPropId)
                    .Select(p => p.TenantId)
                    .FirstOrDefaultAsync();

                await realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                {
                    EventId = $"lnd-status-{order.Id}-{Guid.NewGuid():N}",
                    TenantId = tenantId,
                    PropertyId = targetPropId,
                    EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.LaundryUpdated,
                    Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping,
                    Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                    Title = $"Laundry Order #{order.Id}: {normalizedStatus}",
                    Message = $"Room {order.RoomName} laundry order transitioned to {normalizedStatus} by {actor}.",
                    EntityType = nameof(LaundryOrder),
                    EntityId = order.Id.ToString(),
                    ActionUrl = "/Laundry"
                });
            }
            catch { }
        }

        return null;
    }

    public async Task<FolioPostingResult> BillToRoomFolioAsync(int orderId, string actor = "Staff", int? propertyId = null)
    {
        if (await LoadScopedAsync(orderId, propertyId) == null)
        {
            return new FolioPostingResult(false, "Laundry order not found.", null, null, 0m);
        }

        return await folioPostingService.PostLaundryOrderToFolioAsync(orderId, actor);
    }

    public async Task<List<LaundryOrder>> GetActiveOrdersAsync(int? propertyId = null)
    {
        return await ApplyScope(db.LaundryOrders.AsQueryable(), propertyId)
            .Where(o => o.Status != LaundryOrderStatus.Delivered && o.Status != LaundryOrderStatus.Cancelled)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<LaundryOrder>> GetAllOrdersForPropertyAsync(int propertyId)
    {
        return await ApplyScope(db.LaundryOrders.AsQueryable(), propertyId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<PropertyLaundryItem>> GetCatalogItemsAsync(int propertyId)
    {
        var items = await db.PropertyLaundryItems
            .Where(i => i.PropertyId == propertyId)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.DisplayName)
            .ToListAsync();

        // Empty master data stays empty; explicit catalogue writes require the existing catalogue permission.
        return items;
    }

    public async Task SaveCatalogItemAsync(PropertyLaundryItem item, string actor = "Admin")
    {
        if (item.Id > 0)
        {
            var existing = await db.PropertyLaundryItems.FirstOrDefaultAsync(i => i.Id == item.Id && i.PropertyId == item.PropertyId);
            if (existing != null)
            {
                existing.DisplayName = item.DisplayName;
                existing.ServiceType = item.ServiceType;
                existing.Price = item.Price;
                existing.EstimatedTurnaroundHours = item.EstimatedTurnaroundHours;
                existing.IsActive = item.IsActive;
                existing.SortOrder = item.SortOrder;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(item.ItemCode))
            {
                item.ItemCode = item.DisplayName.Replace(" ", "_").ToUpperInvariant();
            }
            db.PropertyLaundryItems.Add(item);
        }
        await db.SaveChangesAsync();
    }

    public async Task<bool> ToggleCatalogItemAsync(int itemId, int propertyId, string actor = "Admin")
    {
        var existing = await db.PropertyLaundryItems.FirstOrDefaultAsync(i => i.Id == itemId && i.PropertyId == propertyId);
        if (existing == null) return false;

        existing.IsActive = !existing.IsActive;
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<LaundryOrder?> LoadScopedAsync(int id, int? propertyId)
    {
        var order = await db.LaundryOrders.FirstOrDefaultAsync(o => o.Id == id);
        return order != null && await ScopeMatchesAsync(order, propertyId) ? order : null;
    }

    private IQueryable<LaundryOrder> ApplyScope(IQueryable<LaundryOrder> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(o =>
            (o.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == o.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (o.RoomId.HasValue && db.Room.Any(room => room.ID == o.RoomId.Value && room.PropertyId == propertyId.Value)));
    }

    private async Task<bool> ScopeMatchesAsync(LaundryOrder order, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        if (order.Id > 0) return await ApplyScope(db.LaundryOrders.Where(o => o.Id == order.Id), propertyId).AnyAsync();
        if (order.CheckInId.HasValue) return await db.CheckIns.AnyAsync(s => s.Id == order.CheckInId.Value && s.PropertyId == propertyId.Value);
        if (order.RoomId.HasValue) return await db.Room.AnyAsync(r => r.ID == order.RoomId.Value && r.PropertyId == propertyId.Value);
        return false;
    }
}
