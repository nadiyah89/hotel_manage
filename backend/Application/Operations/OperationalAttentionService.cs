using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.ViewModels.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Operations;

public class OperationalAttentionService(
    ApplicationDbContext db,
    ILogger<OperationalAttentionService>? logger = null,
    INightAuditService? nightAuditService = null,
    Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null)
{
    private static readonly string[] ClosedGuestRequestStatuses =
    [
        GuestRequestStatus.Completed,
        GuestRequestStatus.Cancelled
    ];

    public async Task<List<OperationalAttentionItem>> EvaluateAsync(DateTime? asOf = null, int? propertyId = null)
    {
        var now = asOf ?? DateTime.UtcNow;

        await EvaluateArrivalReadinessAsync(now, propertyId);
        await EvaluateServiceSlaAsync(now, propertyId);
        await EvaluateDiningAsync(now, propertyId);
        await EvaluateLaundryAsync(now, propertyId);
        await EvaluateTransportAssignmentAsync(now, propertyId);
        await EvaluateSupplierDueAsync(now, propertyId);
        await EvaluateNightAuditReadinessAsync(propertyId);
        await EvaluateHousekeepingTurnoversAsync(now, propertyId);
        await EvaluateDepartureReadinessAsync(now, propertyId);

        await db.SaveChangesAsync();

        var query = db.OperationalAttentionItems
            .AsNoTracking()
            .Where(i => i.Status == OperationalAttentionStatus.Open);

        if (propertyId.HasValue)
        {
            query = query.Where(i => i.PropertyId == propertyId.Value);
        }

        return await query
            .OrderByDescending(i => i.Severity == OperationalAttentionSeverity.Critical)
            .ThenByDescending(i => i.Severity == OperationalAttentionSeverity.High)
            .ThenBy(i => i.DueAt ?? i.CreatedAt)
            .ToListAsync();
    }

    public async Task<OperationalAttentionItem> UpsertOpenAsync(
        string idempotencyKey,
        string kind,
        string department,
        string severity,
        string entityName,
        string entityId,
        string reason,
        string recommendedAction,
        DateTime? dueAt,
        int propertyId = 1)
    {
        var item = await db.OperationalAttentionItems
            .FirstOrDefaultAsync(i => i.IdempotencyKey == idempotencyKey);

        if (item == null)
        {
            item = new OperationalAttentionItem
            {
                IdempotencyKey = idempotencyKey,
                CreatedAt = DateTime.UtcNow
            };
            db.OperationalAttentionItems.Add(item);
        }

        item.PropertyId = propertyId;
        item.Kind = kind;
        item.Department = department;
        item.Severity = severity;
        item.EntityName = entityName;
        item.EntityId = entityId;
        item.Reason = reason;
        item.RecommendedAction = recommendedAction;
        item.DueAt = dueAt;
        item.Status = OperationalAttentionStatus.Open;
        item.ResolvedAt = null;
        item.UpdatedAt = DateTime.UtcNow;

        if (realtimePublisher != null && (severity == OperationalAttentionSeverity.Critical || severity == OperationalAttentionSeverity.High))
        {
            try
            {
                var tenantId = db.HotelProperties.AsNoTracking()
                    .Where(p => p.Id == propertyId)
                    .Select(p => p.TenantId)
                    .FirstOrDefault();

                var targetDept = department?.ToLowerInvariant() switch
                {
                    "frontdesk" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                    "housekeeping" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping,
                    "engineering" or "maintenance" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Maintenance,
                    "kitchen" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Kitchen,
                    "fnb" or "dining" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Fnb,
                    "transport" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Transport,
                    "finance" or "accounts" => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Accounts,
                    _ => Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk
                };

                _ = realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                {
                    EventId = idempotencyKey,
                    TenantId = tenantId,
                    PropertyId = propertyId,
                    EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.OperationalAttention,
                    Department = targetDept,
                    Severity = severity == OperationalAttentionSeverity.Critical ? Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Critical : Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning,
                    Title = $"{kind}: Attention Required",
                    Message = reason,
                    EntityType = entityName,
                    EntityId = entityId,
                    ActionUrl = "/Dashboard?mode=quickops",
                    RequiresAttention = true
                });
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS RealTime] Failed to publish attention event for {Key}", idempotencyKey);
            }
        }

        return item;
    }

    public async Task ResolveAsync(string idempotencyKey)
    {
        var item = await db.OperationalAttentionItems
            .FirstOrDefaultAsync(i => i.IdempotencyKey == idempotencyKey);

        if (item == null || item.Status == OperationalAttentionStatus.Resolved)
        {
            return;
        }

        item.Status = OperationalAttentionStatus.Resolved;
        item.ResolvedAt = DateTime.UtcNow;
        item.UpdatedAt = DateTime.UtcNow;
    }

    private async Task EvaluateArrivalReadinessAsync(DateTime now, int? propertyId = null)
    {
        var windowEnd = now.AddHours(4);
        var arrivalsQuery = db.GuestBookings
            .AsNoTracking()
            .Where(b =>
                (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending) &&
                b.CheckInDate <= windowEnd &&
                b.CheckOutDate > now);

        if (propertyId.HasValue)
        {
            arrivalsQuery = arrivalsQuery.Where(b => b.PropertyId == propertyId.Value);
        }

        var arrivals = await arrivalsQuery.ToListAsync();

        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var booking in arrivals)
        {
            var roomId = booking.AssignedRoomId ?? booking.RoomId;
            if (!roomId.HasValue)
            {
                continue;
            }

            var key = AttentionKey(OperationalAttentionKind.ArrivalReadiness, nameof(GuestBooking), booking.Id);
            var roomOp = await db.RoomOperations.AsNoTracking().FirstOrDefaultAsync(r => r.RoomId == roomId.Value);
            var isReady = CleaningStatus.IsReadyForGuest(roomOp?.CleaningStatus)
                || roomOp?.CleaningStatus == CleaningStatus.Occupied;

            if (isReady)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.ArrivalReadiness,
                "Housekeeping",
                OperationalAttentionSeverity.High,
                nameof(GuestBooking),
                booking.Id.ToString(),
                $"Arrival for {booking.GuestName} is approaching but Room {booking.AssignedRoomName.NullIfWhiteSpace() ?? booking.RoomName.NullIfWhiteSpace() ?? roomId.Value.ToString()} is {roomOp?.CleaningStatus ?? CleaningStatus.Uninspected}.",
                "Prioritize cleaning and inspection before check-in.",
                booking.CheckInDate,
                booking.PropertyId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.ArrivalReadiness, activeKeys, propertyId);
    }

    private async Task EvaluateServiceSlaAsync(DateTime now, int? propertyId = null)
    {
        var activeRequestsQuery = db.GuestServiceRequests
            .Where(r => !ClosedGuestRequestStatuses.Contains(r.Status));

        if (propertyId.HasValue)
        {
            activeRequestsQuery = activeRequestsQuery.Where(r =>
                (r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId.Value)));
        }

        var activeRequests = await activeRequestsQuery.ToListAsync();

        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var request in activeRequests)
        {
            var key = AttentionKey(OperationalAttentionKind.ServiceSla, nameof(GuestServiceRequest), request.Id);
            if (request.DueAt >= now)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            var minutesLate = Math.Max(1, (int)(now - request.DueAt).TotalMinutes);
            var severity = minutesLate >= request.TargetResolutionMinutes
                ? OperationalAttentionSeverity.Critical
                : OperationalAttentionSeverity.High;

            int reqPropId = propertyId ?? 1;
            if (request.CheckInId.HasValue)
            {
                var stay = await db.CheckIns.FindAsync(request.CheckInId.Value);
                if (stay != null) reqPropId = stay.PropertyId;
            }
            else if (request.RoomId.HasValue)
            {
                var room = await db.Room.FindAsync(request.RoomId.Value);
                if (room != null) reqPropId = room.PropertyId;
            }

            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.ServiceSla,
                request.Department,
                severity,
                nameof(GuestServiceRequest),
                request.Id.ToString(),
                $"{request.Category} request for Room {request.RoomName} is {minutesLate} minutes overdue.",
                "Acknowledge, assign, or escalate the service request.",
                request.DueAt,
                reqPropId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.ServiceSla, activeKeys, propertyId);
    }

    private async Task EvaluateDiningAsync(DateTime now, int? propertyId = null)
    {
        var activeOrdersQuery = db.FoodOrders
            .Include(o => o.Items)
            .Where(o => o.Status == RoomServiceStatus.Ordered ||
                        o.Status == "New" ||
                        o.Status == RoomServiceStatus.Accepted ||
                        o.Status == RoomServiceStatus.Preparing ||
                        o.Status == RoomServiceStatus.Ready ||
                        o.Status == RoomServiceStatus.OutForDelivery ||
                        o.TrayStatus == TrayClearanceStatus.Pending ||
                        o.TrayStatus == TrayClearanceStatus.PickupRequested);

        if (propertyId.HasValue)
        {
            activeOrdersQuery = activeOrdersQuery.Where(o => o.PropertyId == propertyId.Value);
        }

        var activeOrders = await activeOrdersQuery.ToListAsync();

        var kitchenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var readyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deliveryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trayKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var order in activeOrders)
        {
            var kitchenKey = AttentionKey(OperationalAttentionKind.DiningKitchenSla, nameof(FoodOrder), order.Id);
            var readyKey = AttentionKey(OperationalAttentionKind.DiningReadyAtPass, nameof(FoodOrder), order.Id);
            var deliveryKey = AttentionKey(OperationalAttentionKind.DiningRunnerDelivery, nameof(FoodOrder), order.Id);
            var trayKey = AttentionKey(OperationalAttentionKind.DiningTrayClearance, nameof(FoodOrder), order.Id);
            var source = DiningSourceLabel(order);

            if (order.Status is RoomServiceStatus.Ordered or "New" or RoomServiceStatus.Accepted or RoomServiceStatus.Preparing)
            {
                var dueAt = order.CreatedAt.AddMinutes(30);
                if (dueAt < now)
                {
                    kitchenKeys.Add(kitchenKey);
                    await UpsertOpenAsync(
                        kitchenKey,
                        OperationalAttentionKind.DiningKitchenSla,
                        "FoodAndBeverage",
                        now >= dueAt.AddMinutes(15) ? OperationalAttentionSeverity.Critical : OperationalAttentionSeverity.High,
                        nameof(FoodOrder),
                        order.Id.ToString(),
                        $"Dining order #{order.Id} for {source} is still {order.Status} after kitchen SLA.",
                        "Review KDS station progress and escalate with the chef or IRD captain.",
                        dueAt,
                        order.PropertyId);
                }
                else
                {
                    await ResolveAsync(kitchenKey);
                }
            }
            else
            {
                await ResolveAsync(kitchenKey);
            }

            if (order.Status == RoomServiceStatus.Ready)
            {
                var readyAt = order.Items
                    .Where(i => i.ReadyAt.HasValue)
                    .Select(i => i.ReadyAt!.Value)
                    .DefaultIfEmpty(order.CreatedAt)
                    .Max();
                var dueAt = readyAt.AddMinutes(10);
                if (dueAt < now)
                {
                    readyKeys.Add(readyKey);
                    await UpsertOpenAsync(
                        readyKey,
                        OperationalAttentionKind.DiningReadyAtPass,
                        "FoodAndBeverage",
                        OperationalAttentionSeverity.High,
                        nameof(FoodOrder),
                        order.Id.ToString(),
                        $"Dining order #{order.Id} for {source} is ready at pass but not dispatched.",
                        "Assign a runner and dispatch before food quality degrades.",
                        dueAt,
                        order.PropertyId);
                }
                else
                {
                    await ResolveAsync(readyKey);
                }
            }
            else
            {
                await ResolveAsync(readyKey);
            }

            if (order.Status == RoomServiceStatus.OutForDelivery)
            {
                var dueAt = (order.DispatchedAt ?? order.CreatedAt).AddMinutes(20);
                if (dueAt < now)
                {
                    deliveryKeys.Add(deliveryKey);
                    await UpsertOpenAsync(
                        deliveryKey,
                        OperationalAttentionKind.DiningRunnerDelivery,
                        "FoodAndBeverage",
                        OperationalAttentionSeverity.High,
                        nameof(FoodOrder),
                        order.Id.ToString(),
                        $"Dining order #{order.Id} for {source} is out for delivery but not completed.",
                        "Check runner status and close the delivery when handed over.",
                        dueAt,
                        order.PropertyId);
                }
                else
                {
                    await ResolveAsync(deliveryKey);
                }
            }
            else
            {
                await ResolveAsync(deliveryKey);
            }

            if (order.TrayStatus == TrayClearanceStatus.Pending || order.TrayStatus == TrayClearanceStatus.PickupRequested)
            {
                var requestedAt = order.TrayRequestedAt ?? order.CreatedAt;
                var dueAt = requestedAt.AddMinutes(30);
                if (dueAt < now)
                {
                    trayKeys.Add(trayKey);
                    await UpsertOpenAsync(
                        trayKey,
                        OperationalAttentionKind.DiningTrayClearance,
                        "FoodAndBeverage",
                        OperationalAttentionSeverity.High,
                        nameof(FoodOrder),
                        order.Id.ToString(),
                        $"Tray clearance for {source} is pending.",
                        "Collect the tray and mark it collected in IRD operations.",
                        dueAt,
                        order.PropertyId);
                }
                else
                {
                    await ResolveAsync(trayKey);
                }
            }
            else
            {
                await ResolveAsync(trayKey);
            }
        }

        await ResolveStaleAsync(OperationalAttentionKind.DiningKitchenSla, kitchenKeys, propertyId);
        await ResolveStaleAsync(OperationalAttentionKind.DiningReadyAtPass, readyKeys, propertyId);
        await ResolveStaleAsync(OperationalAttentionKind.DiningRunnerDelivery, deliveryKeys, propertyId);
        await ResolveStaleAsync(OperationalAttentionKind.DiningTrayClearance, trayKeys, propertyId);
    }

    private static string DiningSourceLabel(FoodOrder order)
    {
        if (!string.IsNullOrWhiteSpace(order.RoomName))
        {
            return $"Room {order.RoomName}";
        }

        return !string.IsNullOrWhiteSpace(order.TableNumber)
            ? $"Table {order.TableNumber}"
            : "venue dining";
    }

    private async Task EvaluateTransportAssignmentAsync(DateTime now, int? propertyId = null)
    {
        var windowEnd = now.AddHours(1);
        var bookingsQuery = db.TransportBookings
            .Where(t =>
                t.Status == "Scheduled" &&
                t.ScheduledDateTime <= windowEnd &&
                t.ScheduledDateTime >= now.AddMinutes(-15));

        if (propertyId.HasValue)
        {
            bookingsQuery = bookingsQuery.Where(t =>
                t.PropertyId == propertyId.Value || (!t.PropertyId.HasValue &&
                ((t.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == t.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                 (t.RoomId.HasValue && db.Room.Any(room => room.ID == t.RoomId.Value && room.PropertyId == propertyId.Value)))));
        }

        var bookings = await bookingsQuery.ToListAsync();

        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var booking in bookings)
        {
            var key = AttentionKey(OperationalAttentionKind.TransportAssignment, nameof(TransportBooking), booking.Id);
            var hasAssignment = !string.IsNullOrWhiteSpace(booking.DriverName) &&
                !string.IsNullOrWhiteSpace(booking.VehicleNumber);

            if (hasAssignment)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            int transPropId = booking.PropertyId ?? propertyId ?? 1;
            if (booking.CheckInId.HasValue)
            {
                var stay = await db.CheckIns.FindAsync(booking.CheckInId.Value);
                if (stay != null) transPropId = stay.PropertyId;
            }
            else if (booking.RoomId.HasValue)
            {
                var room = await db.Room.FindAsync(booking.RoomId.Value);
                if (room != null) transPropId = room.PropertyId;
            }

            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.TransportAssignment,
                "Transport",
                OperationalAttentionSeverity.High,
                nameof(TransportBooking),
                booking.Id.ToString(),
                $"{booking.BookingType} for {booking.GuestName} is approaching without driver and vehicle assignment.",
                "Assign driver, vehicle, and contact details before dispatch.",
                booking.ScheduledDateTime,
                transPropId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.TransportAssignment, activeKeys, propertyId);
    }

    private async Task EvaluateLaundryAsync(DateTime now, int? propertyId = null)
    {
        var collectionThreshold = now.AddHours(-2);
        var deliveryThreshold = now.AddHours(-4);
        var openOrdersQuery = db.LaundryOrders
            .Where(o => o.Status != LaundryOrderStatus.Delivered && o.Status != LaundryOrderStatus.Cancelled);

        if (propertyId.HasValue)
        {
            openOrdersQuery = openOrdersQuery.Where(o =>
                (o.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == o.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                (o.RoomId.HasValue && db.Room.Any(room => room.ID == o.RoomId.Value && room.PropertyId == propertyId.Value)));
        }

        var openOrders = await openOrdersQuery.ToListAsync();

        var collectionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deliveryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var order in openOrders)
        {
            var collectionKey = AttentionKey(OperationalAttentionKind.LaundryCollection, nameof(LaundryOrder), order.Id);
            var deliveryKey = AttentionKey(OperationalAttentionKind.LaundryDelivery, nameof(LaundryOrder), order.Id);

            int lndPropId = propertyId ?? 1;
            if (order.CheckInId.HasValue)
            {
                var stay = await db.CheckIns.FindAsync(order.CheckInId.Value);
                if (stay != null) lndPropId = stay.PropertyId;
            }
            else if (order.RoomId.HasValue)
            {
                var room = await db.Room.FindAsync(order.RoomId.Value);
                if (room != null) lndPropId = room.PropertyId;
            }

            if (order.Status == LaundryOrderStatus.PickupRequested && order.CreatedAt <= collectionThreshold)
            {
                collectionKeys.Add(collectionKey);
                await UpsertOpenAsync(
                    collectionKey,
                    OperationalAttentionKind.LaundryCollection,
                    "Housekeeping",
                    OperationalAttentionSeverity.High,
                    nameof(LaundryOrder),
                    order.Id.ToString(),
                    $"Laundry pickup for Room {order.RoomName} has not been collected.",
                    "Collect garments and mark the laundry order as Collected.",
                    order.CreatedAt.AddHours(2),
                    lndPropId);
            }
            else
            {
                await ResolveAsync(collectionKey);
            }

            if ((order.Status == LaundryOrderStatus.Ready || order.Status == LaundryOrderStatus.DeliveryRequired) &&
                order.CreatedAt <= deliveryThreshold)
            {
                deliveryKeys.Add(deliveryKey);
                await UpsertOpenAsync(
                    deliveryKey,
                    OperationalAttentionKind.LaundryDelivery,
                    "Housekeeping",
                    OperationalAttentionSeverity.High,
                    nameof(LaundryOrder),
                    order.Id.ToString(),
                    $"Laundry order for Room {order.RoomName} is ready but not delivered.",
                    "Deliver garments to the guest and complete the laundry order.",
                    order.CreatedAt.AddHours(4),
                    lndPropId);
            }
            else
            {
                await ResolveAsync(deliveryKey);
            }
        }

        await ResolveStaleAsync(OperationalAttentionKind.LaundryCollection, collectionKeys, propertyId);
        await ResolveStaleAsync(OperationalAttentionKind.LaundryDelivery, deliveryKeys, propertyId);
    }

    private async Task EvaluateSupplierDueAsync(DateTime now, int? propertyId = null)
    {
        var businessDate = now.Date;
        if (nightAuditService != null)
        {
            businessDate = (await nightAuditService.GetCurrentBusinessDateAsync()).CurrentBusinessDate.Date;
        }

        var dueSoonDate = businessDate.AddDays(3);
        var purchasesQuery = db.Purchases
            .Where(p => p.PaymentStatus != "Paid" && p.DueDate.HasValue);

        if (propertyId.HasValue)
        {
            purchasesQuery = purchasesQuery.Where(p => p.PropertyId == propertyId.Value);
        }

        var purchases = await purchasesQuery.ToListAsync();

        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var purchase in purchases)
        {
            var key = AttentionKey(OperationalAttentionKind.SupplierDue, nameof(Purchase), purchase.Id);
            if (purchase.DueDate!.Value.Date > dueSoonDate)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            var overdue = purchase.DueDate.Value.Date < businessDate;
            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.SupplierDue,
                "Finance",
                overdue ? OperationalAttentionSeverity.Critical : OperationalAttentionSeverity.High,
                nameof(Purchase),
                purchase.Id.ToString(),
                overdue
                    ? $"Supplier invoice {purchase.InvoiceNo} from {purchase.Supplier} is overdue."
                    : $"Supplier invoice {purchase.InvoiceNo} from {purchase.Supplier} is due soon.",
                "Review supplier invoice and record payment when settled.",
                purchase.DueDate,
                purchase.PropertyId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.SupplierDue, activeKeys, propertyId);
    }

    private async Task EvaluateNightAuditReadinessAsync(int? propertyId = null)
    {
        if (nightAuditService == null)
        {
            return;
        }

        var validation = await nightAuditService.ValidatePreCloseAuditAsync(propertyId);
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var exception in validation.Exceptions.Where(e => e.Severity == "Blocker"))
        {
            var key = AttentionKey(OperationalAttentionKind.NightAuditReadiness, exception.EntityType, exception.EntityId);
            activeKeys.Add(key);
            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.NightAuditReadiness,
                "Night Audit",
                OperationalAttentionSeverity.Critical,
                exception.EntityType,
                exception.EntityId,
                exception.Description,
                "Resolve the blocker or use authorized Night Audit override.",
                null,
                propertyId ?? 1);
        }

        await ResolveStaleAsync(OperationalAttentionKind.NightAuditReadiness, activeKeys, propertyId);
    }

    private async Task ResolveStaleAsync(string kind, HashSet<string> activeKeys, int? propertyId = null)
    {
        var staleItemsQuery = db.OperationalAttentionItems
            .Where(i => i.Kind == kind && i.Status == OperationalAttentionStatus.Open &&
                        i.IdempotencyKey.StartsWith(kind + ":") && !activeKeys.Contains(i.IdempotencyKey));

        if (propertyId.HasValue)
        {
            staleItemsQuery = staleItemsQuery.Where(i => i.PropertyId == propertyId.Value);
        }

        var staleItems = await staleItemsQuery.ToListAsync();

        foreach (var item in staleItems)
        {
            item.Status = OperationalAttentionStatus.Resolved;
            item.ResolvedAt = DateTime.UtcNow;
            item.UpdatedAt = DateTime.UtcNow;
        }

        if (staleItems.Count > 0)
        {
            logger?.LogInformation("[SharannOS Operations] Resolved {Count} stale {Kind} attention items.", staleItems.Count, kind);
        }
    }

    private async Task EvaluateHousekeepingTurnoversAsync(DateTime now, int? propertyId = null)
    {
        var turnoverTasksQuery = db.HousekeepingTasks
            .Where(t => t.TaskType == HousekeepingTaskType.CheckOutCleaning &&
                        (t.Status == HousekeepingTaskStatus.Pending || t.Status == HousekeepingTaskStatus.InProgress));

        if (propertyId.HasValue)
        {
            turnoverTasksQuery = turnoverTasksQuery.Where(t => db.Room.Any(r => r.ID == t.RoomId && r.PropertyId == propertyId.Value));
        }

        var tasks = await turnoverTasksQuery.ToListAsync();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var today = now.Date;
        var upcomingArrivalsQuery = db.GuestBookings
            .AsNoTracking()
            .Where(b => (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending) &&
                        b.CheckInDate.Date == today &&
                        b.AssignedRoomId.HasValue);

        if (propertyId.HasValue)
        {
            upcomingArrivalsQuery = upcomingArrivalsQuery.Where(b => b.PropertyId == propertyId.Value);
        }

        var upcomingArrivals = (await upcomingArrivalsQuery
                .OrderBy(b => b.CheckInDate)
                .ThenBy(b => b.Id)
                .ToListAsync())
            .GroupBy(b => b.AssignedRoomId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var task in tasks)
        {
            var key = AttentionKey(OperationalAttentionKind.HousekeepingTurnover, nameof(HousekeepingTask), task.Id);
            var ageMinutes = Math.Max(0, (int)(now - task.CreatedAt).TotalMinutes);
            var hasArrival = upcomingArrivals.TryGetValue(task.RoomId, out var arrival);

            if (ageMinutes < 45 && !hasArrival)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            var isCritical = (ageMinutes >= 60 && hasArrival) || ageMinutes >= 90;
            var severity = isCritical
                ? OperationalAttentionSeverity.Critical
                : (ageMinutes >= 60 || hasArrival ? OperationalAttentionSeverity.High : OperationalAttentionSeverity.Normal);

            var reason = hasArrival
                ? $"Turnover for Room {task.RoomName} is {ageMinutes}m old with incoming arrival ({arrival!.GuestName}) scheduled today."
                : $"Turnover for Room {task.RoomName} is {ageMinutes} minutes old (Target turnaround SLA: 60m).";

            var recAction = hasArrival
                ? "Immediate priority cleaning required to prevent guest arrival delay."
                : "Assign housekeeping attendant and expedite room turnaround.";

            var targetDueAt = task.CreatedAt.AddMinutes(60);

            var roomPropId = propertyId ?? 1;
            var room = await db.Room.FindAsync(task.RoomId);
            if (room != null) roomPropId = room.PropertyId;

            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.HousekeepingTurnover,
                "Housekeeping",
                severity,
                nameof(HousekeepingTask),
                task.Id.ToString(),
                reason,
                recAction,
                targetDueAt,
                roomPropId);

            if (hasArrival && realtimePublisher != null && isCritical)
            {
                try
                {
                    _ = realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = Guid.NewGuid().ToString("N"),
                        PropertyId = roomPropId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.OperationalAttention,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Critical,
                        Title = "Arrival At Risk: Turnover Overdue",
                        Message = $"Room {task.RoomName} turnover is overdue for {arrival!.GuestName}'s arrival today.",
                        EntityType = nameof(HousekeepingTask),
                        EntityId = task.Id.ToString(),
                        ActionUrl = "/Housekeeping/Index",
                        RequiresAttention = true
                    });
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "[SharannOS] Failed to publish turnover arrival risk alert");
                }
            }
        }

        var maintenanceRoomsQuery = db.RoomOperations
            .Where(ro => ro.CleaningStatus == CleaningStatus.Maintenance);

        if (propertyId.HasValue)
        {
            maintenanceRoomsQuery = maintenanceRoomsQuery.Where(ro => db.Room.Any(r => r.ID == ro.RoomId && r.PropertyId == propertyId.Value));
        }

        var maintRooms = await maintenanceRoomsQuery.ToListAsync();
        var maintKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ro in maintRooms)
        {
            var key = AttentionKey(OperationalAttentionKind.MaintenanceBlocker, nameof(RoomOperation), ro.RoomId);
            maintKeys.Add(key);
            var room = await db.Room.FindAsync(ro.RoomId);
            var roomName = room?.Name ?? $"Room #{ro.RoomId}";
            var roomPropId = room?.PropertyId ?? propertyId ?? 1;

            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.MaintenanceBlocker,
                "Maintenance",
                OperationalAttentionSeverity.High,
                nameof(RoomOperation),
                ro.RoomId.ToString(),
                $"Room {roomName} is blocked in Maintenance. Notes: {ro.Notes.NullIfWhiteSpace() ?? "Under repair"}.",
                "Complete repair and return room to Dirty for Housekeeping turnover.",
                null,
                roomPropId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.HousekeepingTurnover, activeKeys, propertyId);
        await ResolveStaleAsync(OperationalAttentionKind.MaintenanceBlocker, maintKeys, propertyId);
    }

    private async Task EvaluateDepartureReadinessAsync(DateTime now, int? propertyId = null)
    {
        var today = now.Date;
        var departingStaysQuery = db.CheckIns
            .Where(c => c.CheckOutDate.Date <= today &&
                        !db.StayDepartures.Any(d => d.CheckInId == c.Id));

        if (propertyId.HasValue)
        {
            departingStaysQuery = departingStaysQuery.Where(c => c.PropertyId == propertyId.Value);
        }

        var departingStays = await departingStaysQuery.ToListAsync();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var stay in departingStays)
        {
            var key = AttentionKey(OperationalAttentionKind.DepartureReadiness, nameof(CheckIn), stay.Id);

            var blockers = new List<string>();

            var folio = await db.Folios.AsNoTracking()
                .Include(f => f.Items)
                .Include(f => f.Payments)
                .FirstOrDefaultAsync(f => f.CheckInId == stay.Id);
            if (folio != null && folio.OutstandingBalance > 0.05m)
            {
                blockers.Add($"Unsettled folio balance: ₹{folio.OutstandingBalance:N2}");
            }

            var hasOpenDining = await db.FoodOrders.AsNoTracking()
                .AnyAsync(o => o.RoomId == stay.RoomId &&
                               o.PropertyId == stay.PropertyId &&
                               o.Status != RoomServiceStatus.Delivered &&
                               o.Status != RoomServiceStatus.BilledToRoom &&
                               o.Status != RoomServiceStatus.Cancelled);
            if (hasOpenDining)
            {
                blockers.Add("Active dining order in progress");
            }

            var hasValet = await db.ValetParkingRecords.AsNoTracking()
                .AnyAsync(v => v.CheckInId == stay.Id && v.Status != "ReturnedToGuest");
            if (hasValet)
            {
                blockers.Add("Vehicle in valet custody");
            }

            var hasLuggage = await db.LuggageRecords.AsNoTracking()
                .AnyAsync(l => l.CheckInId == stay.Id && (l.Status == "Stored" || l.Status == "InTransit"));
            if (hasLuggage)
            {
                blockers.Add("Luggage stored with bell desk");
            }

            var hasLaundry = await db.LaundryOrders.AsNoTracking()
                .AnyAsync(o => o.CheckInId == stay.Id &&
                    o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Delivered &&
                    o.Status != Dotnetdashboard.Domain.Operations.LaundryOrderStatus.Cancelled);
            if (hasLaundry)
            {
                blockers.Add("Laundry in custody");
            }

            if (blockers.Count == 0)
            {
                await ResolveAsync(key);
                continue;
            }

            activeKeys.Add(key);
            var isOverdue = now.Hour >= 12;
            var severity = isOverdue ? OperationalAttentionSeverity.Critical : OperationalAttentionSeverity.High;

            var room = await db.Room.FindAsync(stay.RoomId);
            var roomLabel = room?.Name ?? stay.RoomId.ToString();

            await UpsertOpenAsync(
                key,
                OperationalAttentionKind.DepartureReadiness,
                "FrontDesk",
                severity,
                nameof(CheckIn),
                stay.Id.ToString(),
                $"Departure for {stay.GuestName} (Room {roomLabel}) has blockers: {string.Join("; ", blockers)}.",
                "Settle outstanding items before proceeding with final departure checkout.",
                stay.CheckOutDate.Date.AddHours(12),
                stay.PropertyId);
        }

        await ResolveStaleAsync(OperationalAttentionKind.DepartureReadiness, activeKeys, propertyId);
    }

    public async Task<ControlTowerSummaryViewModel> GetControlTowerSummaryAsync(
        int propertyId,
        DateTime? asOf = null,
        System.Security.Claims.ClaimsPrincipal? user = null)
    {
        var now = asOf ?? DateTime.UtcNow;
        var attentionItems = await EvaluateAsync(now, propertyId);
        if (user != null)
            attentionItems = attentionItems.Where(i => Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(user, i.Department, i.Kind)).ToList();

        var property = await db.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId);
        var settings = await db.PropertyFeatureSettings.AsNoTracking().FirstOrDefaultAsync(s => s.PropertyId == propertyId);

        var enableSpa = settings?.EnableSpaModule ?? true;
        var enableTransport = settings?.EnableTransportService ?? true;
        var enableValet = settings?.EnableValetParking ?? true;
        var enableRoomService = settings?.EnableRoomService ?? true;

        var model = new ControlTowerSummaryViewModel
        {
            PropertyId = propertyId,
            PropertyName = property?.Name ?? $"Property #{propertyId}",
            AsOfUtc = now,
            EnableSpaModule = enableSpa,
            EnableTransportService = enableTransport,
            EnableValetParking = enableValet,
            EnableRoomService = enableRoomService
        };

        var twoHoursAgo = now.AddHours(-2);
        var recentlyCompletedTasks = await db.HousekeepingTasks
            .AsNoTracking()
            .Where(t => db.Room.Any(r => r.ID == t.RoomId && r.PropertyId == propertyId) &&
                        (t.Status == HousekeepingTaskStatus.Completed || t.Status == HousekeepingTaskStatus.Inspected) &&
                        (t.CompletedAt >= twoHoursAgo || t.InspectedAt >= twoHoursAgo))
            .CountAsync();

        var recentlyResolvedAttentions = await db.OperationalAttentionItems
            .AsNoTracking()
            .Where(i => i.PropertyId == propertyId &&
                        i.Status == OperationalAttentionStatus.Resolved &&
                        i.ResolvedAt >= twoHoursAgo)
            .CountAsync();

        model.RecentlyCompletedCount = recentlyCompletedTasks + recentlyResolvedAttentions;
        if (user != null && !Dotnetdashboard.Domain.Security.HotelRoleAccess.CanManageHotel(user))
        {
            var resolved = await db.OperationalAttentionItems.AsNoTracking()
                .Where(i => i.PropertyId == propertyId && i.Status == OperationalAttentionStatus.Resolved && i.ResolvedAt >= twoHoursAgo).ToListAsync();
            model.RecentlyCompletedCount = resolved.Count(i => Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(user, i.Department, i.Kind));
        }

        var workItems = new List<ControlTowerWorkItemViewModel>();

        foreach (var item in attentionItems)
        {
            var classification = item.Kind switch
            {
                OperationalAttentionKind.DepartureReadiness => ActionClassifications.Blocked,
                OperationalAttentionKind.ArrivalReadiness => ActionClassifications.Blocked,
                OperationalAttentionKind.MaintenanceBlocker => ActionClassifications.Blocked,
                OperationalAttentionKind.NightAuditReadiness => ActionClassifications.ApprovalRequired,
                OperationalAttentionKind.HousekeepingTurnover => ActionClassifications.ExternalPhysicalAction,
                OperationalAttentionKind.DiningTrayClearance => ActionClassifications.ExternalPhysicalAction,
                OperationalAttentionKind.LaundryCollection => ActionClassifications.ExternalPhysicalAction,
                OperationalAttentionKind.LaundryDelivery => ActionClassifications.ExternalPhysicalAction,
                OperationalAttentionKind.SupplierDue => ActionClassifications.ApprovalRequired,
                _ => ActionClassifications.StaffActionRequired
            };

            var actionUrl = item.Kind is OperationalAttentionKind.LaundryCollection or OperationalAttentionKind.LaundryDelivery
                ? "/Laundry/Index"
                : item.Department?.ToLowerInvariant() switch
            {
                "housekeeping" => "/Housekeeping/Index",
                "maintenance" or "engineering" => "/Housekeeping/Index?filterTaskType=Maintenance",
                "frontdesk" => "/RoomService/CheckIn",
                "foodandbeverage" or "dining" => "/FoodOrders/Kds",
                "transport" => "/Transport/Index?tab=transport",
                "valet" => "/Transport/Index?tab=valet",
                "finance" or "accounts" => "/Finance/Index",
                "spa" or "wellness" => "/Spa/Index",
                "laundry" => "/Laundry/Index",
                "night audit" => "/NightAudit/Index",
                _ => "/GuestServices/Index"
            };

            var vm = new ControlTowerWorkItemViewModel
            {
                Id = item.Id,
                IdempotencyKey = item.IdempotencyKey,
                Kind = item.Kind ?? string.Empty,
                Department = item.Department ?? "FrontDesk",
                Severity = item.Severity ?? OperationalAttentionSeverity.Normal,
                EntityName = item.EntityName ?? string.Empty,
                EntityId = item.EntityId ?? string.Empty,
                Title = $"{item.Kind}: {item.EntityName} #{item.EntityId}",
                Reason = item.Reason ?? string.Empty,
                RecommendedAction = item.RecommendedAction ?? string.Empty,
                ActionClassification = classification,
                DueAt = item.DueAt,
                Status = item.Status,
                CreatedAt = item.CreatedAt,
                ActionUrl = actionUrl,
                PropertyId = item.PropertyId,
                Timeline = new List<WorkItemTimelineEntry>
                {
                    new()
                    {
                        Timestamp = item.CreatedAt,
                        Actor = "System",
                        Action = "Created",
                        Details = $"Work triggered for {item.EntityName} #{item.EntityId}.",
                        IsSystem = true
                    },
                    new()
                    {
                        Timestamp = item.CreatedAt.AddSeconds(1),
                        Actor = "System",
                        Action = "Auto-routed",
                        Details = $"Deterministic operational routing to {item.Department}.",
                        IsSystem = true
                    }
                }
            };

            if (item.Severity == OperationalAttentionSeverity.Critical || item.Severity == OperationalAttentionSeverity.High)
            {
                vm.Timeline.Add(new WorkItemTimelineEntry
                {
                    Timestamp = item.UpdatedAt,
                    Actor = "System",
                    Action = "Escalated",
                    Details = $"Escalated to {item.Severity} severity due to operational SLA threshold.",
                    IsSystem = true
                });
            }

            workItems.Add(vm);
        }

        model.Items = workItems;

        model.OpenWorkCount = workItems.Count;
        model.DueSoonCount = workItems.Count(i => i.IsDueSoon);
        model.OverdueCount = workItems.Count(i => i.IsOverdue);
        model.EscalatedCount = workItems.Count(i => i.Severity == OperationalAttentionSeverity.Critical);
        model.BlockedCount = workItems.Count(i => i.ActionClassification == ActionClassifications.Blocked);
        model.AwaitingStaffCount = workItems.Count(i => i.ActionClassification == ActionClassifications.StaffActionRequired);
        model.AwaitingApprovalCount = workItems.Count(i => i.ActionClassification == ActionClassifications.ApprovalRequired);
        model.AwaitingGuestCount = workItems.Count(i => i.Kind == OperationalAttentionKind.DiningTrayClearance);

        var standardDepts = new (string Name, string ModuleKey, bool Enabled)[]
        {
            ("Front Office", "FrontOffice", true),
            ("Housekeeping", "Housekeeping", true),
            ("Maintenance", "Maintenance", true),
            ("Dining / IRD", "Dining", enableRoomService),
            ("Guest Services", "GuestServices", true),
            ("Transport", "Transport", enableTransport),
            ("Valet", "Valet", enableValet),
            ("Laundry", "Laundry", true),
            ("Spa", "Spa", enableSpa),
            ("Finance", "Finance", true)
        };

        foreach (var (name, key, enabled) in standardDepts)
        {
            if (!enabled) continue;
            if (user != null && !Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(user, name, "")) continue;

            var deptItems = workItems.Where(i =>
                string.Equals(i.Department, name, StringComparison.OrdinalIgnoreCase) ||
                (name == "Front Office" && (i.Department == "FrontDesk" || i.Department == "Night Audit")) ||
                (name == "Maintenance" && (i.Department == "Engineering" || i.Department == "Maintenance")) ||
                (name == "Dining / IRD" && (i.Department == "FoodAndBeverage" || i.Department == "Kitchen" || i.Department == "Dining")) ||
                (name == "Finance" && (i.Department == "Accounts" || i.Department == "Finance"))).ToList();

            model.DepartmentSummaries.Add(new DepartmentWorkloadSummary
            {
                DepartmentName = name,
                ModuleKey = key,
                IsEnabled = enabled,
                TotalOpen = deptItems.Count,
                CriticalCount = deptItems.Count(d => d.Severity == OperationalAttentionSeverity.Critical),
                HighCount = deptItems.Count(d => d.Severity == OperationalAttentionSeverity.High),
                OverdueCount = deptItems.Count(d => d.IsOverdue)
            });
        }

        return model;
    }

    public async Task<bool> AcknowledgeAsync(int itemId, string actor, int? propertyId = null)
    {
        var item = await db.OperationalAttentionItems.FirstOrDefaultAsync(i => i.Id == itemId && (!propertyId.HasValue || i.PropertyId == propertyId.Value));
        if (item == null) return false;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> EscalateAsync(int itemId, string actor, string reason, int? propertyId = null)
    {
        var item = await db.OperationalAttentionItems.FirstOrDefaultAsync(i => i.Id == itemId && (!propertyId.HasValue || i.PropertyId == propertyId.Value));
        if (item == null) return false;
        item.Severity = OperationalAttentionSeverity.Critical;
        item.Reason = $"{item.Reason} [Escalated by {actor}: {reason}]";
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (realtimePublisher != null)
        {
            try
            {
                _ = realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                {
                    EventId = Guid.NewGuid().ToString("N"),
                    PropertyId = item.PropertyId,
                    EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.OperationalAttention,
                    Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                    Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Critical,
                    Title = $"Escalated Work Item: {item.Kind}",
                    Message = item.Reason,
                    EntityType = item.EntityName,
                    EntityId = item.EntityId,
                    ActionUrl = "/OperationalAttention/Index",
                    RequiresAttention = true
                });
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to publish escalated attention event");
            }
        }

        return true;
    }

    private static string AttentionKey(string kind, string entityName, object entityId)
    {
        return $"{kind}:{entityName}:{entityId}";
    }
}

internal static class OperationalAttentionStringExtensions
{
    public static string? NullIfWhiteSpace(this string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
