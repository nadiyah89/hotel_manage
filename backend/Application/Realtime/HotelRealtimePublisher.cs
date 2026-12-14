using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Realtime;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Realtime;

public class HotelRealtimePublisher(
    IHubContext<HotelOperationsHub> hubContext,
    IServiceScopeFactory scopeFactory,
    ILogger<HotelRealtimePublisher> logger) : IHotelRealtimePublisher
{
    public async Task PublishAsync(HotelRealtimeEvent evt, bool persist = true, CancellationToken cancellationToken = default)
    {
        try
        {
            if (persist)
            {
                await PersistNotificationAsync(evt, cancellationToken);
            }

            await BroadcastSignalRAsync(evt, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "[SharannOS RealTime] Non-fatal delivery failure for Event {EventType} #{EventId} at Property #{PropertyId}. Core business operation preserved.",
                evt.EventType, evt.EventId, evt.PropertyId);
        }
    }

    private async Task PersistNotificationAsync(HotelRealtimeEvent evt, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Idempotency: verify this EventId has not already been persisted for this property
        var exists = await db.StaffNotifications.AsNoTracking()
            .AnyAsync(n => n.PropertyId == evt.PropertyId && n.EventId == evt.EventId, cancellationToken);

        if (exists)
        {
            logger.LogDebug("[SharannOS RealTime] Event #{EventId} already persisted for Property #{PropertyId}. Skipping duplicate insertion.",
                evt.EventId, evt.PropertyId);
            return;
        }

        var notification = new StaffNotification
        {
            TenantId = evt.TenantId,
            PropertyId = evt.PropertyId,
            EventId = evt.EventId,
            Category = evt.EventType,
            Department = string.IsNullOrWhiteSpace(evt.Department) ? RealtimeDepartments.All : evt.Department.ToLowerInvariant(),
            Severity = string.IsNullOrWhiteSpace(evt.Severity) ? RealtimeSeverities.Info : evt.Severity,
            Title = evt.Title,
            Message = evt.Message,
            EntityType = evt.EntityType,
            EntityId = evt.EntityId,
            ActionUrl = evt.ActionUrl,
            CreatedAtUtc = evt.OccurredAtUtc,
            IsResolved = false
        };

        db.StaffNotifications.Add(notification);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task BroadcastSignalRAsync(HotelRealtimeEvent evt, CancellationToken cancellationToken)
    {
        var targetDepartment = string.IsNullOrWhiteSpace(evt.Department) ? RealtimeDepartments.All : evt.Department.ToLowerInvariant();

        if (targetDepartment == RealtimeDepartments.All)
        {
            // Broadcast to all authenticated staff at this property
            var propertyGroup = $"property:{evt.PropertyId}";
            await hubContext.Clients.Group(propertyGroup).SendAsync("ReceiveHotelEvent", evt, cancellationToken);
        }
        else
        {
            // Broadcast to the target department group
            var departmentGroup = $"property:{evt.PropertyId}:{targetDepartment}";
            await hubContext.Clients.Group(departmentGroup).SendAsync("ReceiveHotelEvent", evt, cancellationToken);

            // Also broadcast to the property manager group so management has full operational visibility
            if (targetDepartment != RealtimeDepartments.Manager)
            {
                var managerGroup = $"property:{evt.PropertyId}:{RealtimeDepartments.Manager}";
                await hubContext.Clients.Group(managerGroup).SendAsync("ReceiveHotelEvent", evt, cancellationToken);
            }
        }
    }
}
