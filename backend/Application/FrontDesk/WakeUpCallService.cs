using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.FrontDesk;

public class WakeUpCallService(
    ApplicationDbContext db,
    ILogger<WakeUpCallService>? logger = null,
    OperationalAttentionService? attentionService = null,
    HotelAuditService? auditService = null,
    Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null)
{
    private const int DueSoonWindowMinutes = 15;
    private const int DefaultRetryMinutes = 5;
    private const int EscalationAttemptThreshold = 2;

    private static readonly string[] ClosedStatuses =
    [
        WakeUpCallStatus.Completed,
        WakeUpCallStatus.Cancelled,
        WakeUpCallStatus.Suppressed
    ];

    private static readonly string[] ActiveStatuses =
    [
        WakeUpCallStatus.Scheduled,
        WakeUpCallStatus.DueSoon,
        WakeUpCallStatus.DueNow,
        WakeUpCallStatus.RetryRequired,
        WakeUpCallStatus.Missed
    ];

    public async Task<WakeUpCall> ScheduleWakeUpCallAsync(WakeUpCall call, int? propertyId = null)
    {
        if (!await ScopeMatchesAsync(call, propertyId))
        {
            throw new UnauthorizedAccessException("Wake-up call does not belong to the selected property.");
        }

        var now = DateTime.UtcNow;
        call.CreatedAt = now;
        call.Status = WakeUpCallStatus.Scheduled;
        call.AttemptCount = 0;
        call.LastOutcome = string.Empty;
        call.LastAttemptAt = null;
        call.NextRetryAt = null;
        call.CompletedAt = null;
        call.CompletedBy = string.Empty;
        call.CancelledAt = null;
        call.CancelledBy = string.Empty;
        call.CancellationReason = string.Empty;
        call.UpdatedAt = now;
        call.UpdatedBy = call.CreatedBy;

        await ApplyAuthoritativeStayAsync(call);

        db.WakeUpCalls.Add(call);
        await db.SaveChangesAsync();
        await AuditAsync(call, "WakeUpScheduled", call.CreatedBy, new { call.RoomName, call.GuestName, call.ScheduledTime });

        logger?.LogInformation("[SharannOS WakeUp] Call {CallId} scheduled for Room {RoomName} at {Time:yyyy-MM-dd HH:mm}.",
            call.Id, call.RoomName, call.ScheduledTime);

        return call;
    }

    public async Task<string?> MarkCompletedAsync(int callId, string completedBy = "FrontDesk", int? propertyId = null)
    {
        return await RecordAttemptAsync(callId, WakeUpCallOutcome.Answered, completedBy, "Guest answered. Wake-up completed.", propertyId);
    }

    public async Task<string?> RecordAttemptAsync(int callId, string outcome, string staff = "FrontDesk", string? notes = null, int? propertyId = null)
    {
        var call = await LoadScopedAsync(callId, propertyId);
        if (call == null) return "Wake-up call not found.";
        if (call.Status == WakeUpCallStatus.Completed) return null;
        if (call.Status == WakeUpCallStatus.Cancelled) return "Cannot record an attempt on a cancelled wake-up call.";
        if (call.Status == WakeUpCallStatus.Suppressed) return "This wake-up call was suppressed because the stay is no longer active.";

        var now = DateTime.UtcNow;
        var normalizedOutcome = NormalizeOutcome(outcome);
        var attempt = new WakeUpCallAttempt
        {
            WakeUpCallId = call.Id,
            AttemptNumber = call.AttemptCount + 1,
            AttemptedAt = now,
            Staff = staff,
            Outcome = normalizedOutcome,
            Notes = notes?.Trim() ?? string.Empty
        };

        db.WakeUpCallAttempts.Add(attempt);
        call.AttemptCount++;
        call.LastOutcome = normalizedOutcome;
        call.LastAttemptAt = now;
        call.UpdatedAt = now;
        call.UpdatedBy = staff;

        if (normalizedOutcome == WakeUpCallOutcome.Answered)
        {
            call.Status = WakeUpCallStatus.Completed;
            call.CompletedAt = now;
            call.CompletedBy = staff;
            call.NextRetryAt = null;
            await ResolveAttentionAsync(call);
        }
        else if (normalizedOutcome == WakeUpCallOutcome.GuestCancelled)
        {
            call.Status = WakeUpCallStatus.Cancelled;
            call.CancelledAt = now;
            call.CancelledBy = staff;
            call.CancellationReason = notes?.Trim() ?? "Guest cancelled during wake-up attempt.";
            call.NextRetryAt = null;
            await ResolveAttentionAsync(call);
        }
        else
        {
            call.Status = WakeUpCallStatus.RetryRequired;
            call.NextRetryAt = now.AddMinutes(DefaultRetryMinutes);
            if (call.AttemptCount >= EscalationAttemptThreshold)
            {
                await UpsertAttentionAsync(call, OperationalAttentionSeverity.High,
                    $"Wake-up call for Room {call.RoomName} remains unresolved after {call.AttemptCount} attempts.",
                    "Retry the call, visit the room if required, then record the final outcome.");
            }
        }

        await db.SaveChangesAsync();
        await AuditAsync(call, "WakeUpAttemptRecorded", staff, new { call.AttemptCount, Outcome = normalizedOutcome, call.NextRetryAt });

        if (realtimePublisher != null && call.Status == WakeUpCallStatus.RetryRequired)
        {
            try
            {
                var resolvedPropertyId = propertyId ?? 1;
                var tenantId = db.HotelProperties.AsNoTracking().Where(p => p.Id == resolvedPropertyId).Select(p => p.TenantId).FirstOrDefault();
                _ = realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                {
                    EventId = Guid.NewGuid().ToString("N"),
                    TenantId = tenantId,
                    PropertyId = resolvedPropertyId,
                    EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.WakeUpRetryRequired,
                    Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                    Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Critical,
                    Title = "Wake-Up Call Retry Required",
                    Message = $"Wake-up call for Room {call.RoomName} was unanswered ({call.LastOutcome}). Retry required in {DefaultRetryMinutes}m.",
                    EntityType = "WakeUpCall",
                    EntityId = call.Id.ToString(),
                    ActionUrl = "/FrontDesk/WakeUpCalls",
                    RequiresAttention = true
                });
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS RealTime] Failed to publish WakeUpRetryRequired event for Call #{CallId}", call.Id);
            }
        }

        logger?.LogInformation("[SharannOS WakeUp] Call {CallId} attempt {Attempt} recorded as {Outcome} by {Actor}.",
            callId, call.AttemptCount, normalizedOutcome, staff);

        return null;
    }

    public async Task<string?> SnoozeCallAsync(int callId, int minutes = 10, string actor = "FrontDesk", int? propertyId = null)
    {
        var call = await LoadScopedAsync(callId, propertyId);
        if (call == null) return "Wake-up call not found.";
        if (ClosedStatuses.Contains(call.Status)) return "Cannot retry a closed wake-up call.";

        var retryMinutes = Math.Clamp(minutes, 1, 120);
        call.Status = WakeUpCallStatus.RetryRequired;
        call.SnoozeCount++;
        call.NextRetryAt = DateTime.UtcNow.AddMinutes(retryMinutes);
        call.UpdatedAt = DateTime.UtcNow;
        call.UpdatedBy = actor;

        await db.SaveChangesAsync();
        await AuditAsync(call, "WakeUpRetryScheduled", actor, new { RetryMinutes = retryMinutes, call.NextRetryAt });
        logger?.LogInformation("[SharannOS WakeUp] Call {CallId} for Room {RoomName} retry scheduled by {Minutes}m.",
            callId, call.RoomName, retryMinutes);

        return null;
    }

    public async Task<string?> RescheduleCallAsync(int callId, DateTime scheduledTime, string actor = "FrontDesk", string? instructions = null, int? propertyId = null)
    {
        var call = await LoadScopedAsync(callId, propertyId);
        if (call == null) return "Wake-up call not found.";
        if (ClosedStatuses.Contains(call.Status)) return "Cannot reschedule a closed wake-up call.";

        call.ScheduledTime = scheduledTime;
        call.SpecialInstructions = instructions?.Trim() ?? call.SpecialInstructions;
        call.Status = WakeUpCallStatus.Scheduled;
        call.NextRetryAt = null;
        call.UpdatedAt = DateTime.UtcNow;
        call.UpdatedBy = actor;

        await db.SaveChangesAsync();
        await ResolveAttentionAsync(call);
        await AuditAsync(call, "WakeUpRescheduled", actor, new { call.ScheduledTime, call.SpecialInstructions });
        return null;
    }

    public async Task<string?> CancelCallAsync(int callId, string actor = "FrontDesk", string? reason = null, int? propertyId = null)
    {
        var call = await LoadScopedAsync(callId, propertyId);
        if (call == null) return "Wake-up call not found.";
        if (call.Status == WakeUpCallStatus.Completed) return "Cannot cancel a completed wake-up call.";
        if (call.Status == WakeUpCallStatus.Suppressed) return null;

        call.Status = WakeUpCallStatus.Cancelled;
        call.CancelledAt = DateTime.UtcNow;
        call.CancelledBy = actor;
        call.CancellationReason = string.IsNullOrWhiteSpace(reason) ? "Cancelled by Front Desk." : reason.Trim();
        call.UpdatedAt = call.CancelledAt;
        call.UpdatedBy = actor;
        call.NextRetryAt = null;

        await db.SaveChangesAsync();
        await ResolveAttentionAsync(call);
        await AuditAsync(call, "WakeUpCancelled", actor, new { call.CancellationReason });
        logger?.LogInformation("[SharannOS WakeUp] Call {CallId} cancelled by {Actor}.", callId, actor);
        return null;
    }

    public async Task<int> SuppressForCheckoutAsync(int checkInId, string actor = "Checkout")
    {
        var calls = await db.WakeUpCalls
            .Where(c => c.CheckInId == checkInId && ActiveStatuses.Contains(c.Status))
            .ToListAsync();

        foreach (var call in calls)
        {
            call.Status = WakeUpCallStatus.Suppressed;
            call.UpdatedAt = DateTime.UtcNow;
            call.UpdatedBy = actor;
            call.CancellationReason = "Suppressed automatically after checkout.";
            call.NextRetryAt = null;
            await ResolveAttentionAsync(call);
            await AuditAsync(call, "WakeUpSuppressedOnCheckout", actor, new { call.RoomName, call.GuestName });
        }

        await db.SaveChangesAsync();
        return calls.Count;
    }

    public async Task<int> PropagateRoomChangeAsync(int checkInId, int newRoomId, string newRoomName, string actor = "FrontDesk")
    {
        var calls = await db.WakeUpCalls
            .Where(c => c.CheckInId == checkInId && ActiveStatuses.Contains(c.Status))
            .ToListAsync();

        foreach (var call in calls)
        {
            call.RoomId = newRoomId;
            call.RoomName = newRoomName;
            call.UpdatedAt = DateTime.UtcNow;
            call.UpdatedBy = actor;
            await AuditAsync(call, "WakeUpRoomChanged", actor, new { newRoomId, newRoomName });
        }

        await db.SaveChangesAsync();
        return calls.Count;
    }

    public async Task RefreshOperationalStatesAsync(DateTime? asOf = null)
    {
        var now = asOf ?? DateTime.UtcNow;
        var calls = await db.WakeUpCalls
            .Where(c => !ClosedStatuses.Contains(c.Status))
            .ToListAsync();

        foreach (var call in calls)
        {
            if (call.CheckInId.HasValue)
            {
                var stayActive = await db.CheckIns
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == call.CheckInId.Value && c.CheckOutDate >= now.Date);
                if (!stayActive)
                {
                    call.Status = WakeUpCallStatus.Suppressed;
                    call.UpdatedAt = now;
                    call.UpdatedBy = "System";
                    call.CancellationReason = "Suppressed because the stay is no longer active.";
                    await ResolveAttentionAsync(call);
                    continue;
                }
            }

            if (call.Status == WakeUpCallStatus.RetryRequired)
            {
                if (call.NextRetryAt.HasValue && call.NextRetryAt.Value <= now)
                {
                    await UpsertAttentionAsync(call, OperationalAttentionSeverity.High,
                        $"Wake-up retry for Room {call.RoomName} is due now.",
                        "Call again and record Answered, No Answer, Busy, or Guest Cancelled.");
                }
                continue;
            }

            if (call.ScheduledTime <= now.AddMinutes(-DefaultRetryMinutes))
            {
                call.Status = WakeUpCallStatus.Missed;
                call.UpdatedAt = now;
                call.UpdatedBy = "System";
                await UpsertAttentionAsync(call, OperationalAttentionSeverity.Critical,
                    $"Wake-up call for Room {call.RoomName} is overdue and unresolved.",
                    "Contact the guest immediately and record the final outcome.");
            }
            else if (call.ScheduledTime <= now)
            {
                call.Status = WakeUpCallStatus.DueNow;
                call.UpdatedAt = now;
                call.UpdatedBy = "System";
            }
            else if (call.ScheduledTime <= now.AddMinutes(DueSoonWindowMinutes))
            {
                call.Status = WakeUpCallStatus.DueSoon;
                call.UpdatedAt = now;
                call.UpdatedBy = "System";
            }
            else if (call.Status is WakeUpCallStatus.DueSoon or WakeUpCallStatus.DueNow or WakeUpCallStatus.Missed)
            {
                call.Status = WakeUpCallStatus.Scheduled;
                call.UpdatedAt = now;
                call.UpdatedBy = "System";
                await ResolveAttentionAsync(call);
            }
        }

        await db.SaveChangesAsync();
    }

    public async Task<List<WakeUpCall>> GetPendingCallsForWindowAsync(DateTime fromTime, DateTime toTime, int? propertyId = null)
    {
        await RefreshOperationalStatesAsync();
        return await ApplyScope(db.WakeUpCalls.AsQueryable(), propertyId)
            .Where(c => ActiveStatuses.Contains(c.Status) &&
                        c.ScheduledTime >= fromTime && c.ScheduledTime <= toTime)
            .OrderBy(c => c.ScheduledTime)
            .ToListAsync();
    }

    public async Task<List<WakeUpCall>> GetTodayCallsAsync(DateTime? date = null, int? propertyId = null)
    {
        var targetDate = (date ?? DateTime.UtcNow).Date;
        return await GetCallsForDateAsync(targetDate, propertyId);
    }

    public async Task<List<WakeUpCall>> GetCallsForDateAsync(DateTime date, int? propertyId = null)
    {
        await RefreshOperationalStatesAsync();
        var start = date.Date;
        var end = start.AddDays(1);

        return await ApplyScope(db.WakeUpCalls.AsQueryable(), propertyId)
            .Where(c => c.ScheduledTime >= start && c.ScheduledTime < end)
            .OrderBy(c => c.ScheduledTime)
            .ThenBy(c => c.RoomName)
            .ToListAsync();
    }

    public async Task<List<WakeUpCall>> GetFutureCallsAsync(DateTime fromDate, int take = 50, int? propertyId = null)
    {
        await RefreshOperationalStatesAsync();
        return await ApplyScope(db.WakeUpCalls.AsQueryable(), propertyId)
            .Where(c => c.ScheduledTime >= fromDate.Date && !ClosedStatuses.Contains(c.Status))
            .OrderBy(c => c.ScheduledTime)
            .Take(take)
            .ToListAsync();
    }

    public async Task<List<WakeUpCall>> GetRecentlyClosedCallsAsync(DateTime fromDate, int take = 30, int? propertyId = null)
    {
        return await ApplyScope(db.WakeUpCalls.AsQueryable(), propertyId)
            .Where(c => c.ScheduledTime >= fromDate.Date && ClosedStatuses.Contains(c.Status))
            .OrderByDescending(c => c.CompletedAt ?? c.CancelledAt ?? c.UpdatedAt ?? c.ScheduledTime)
            .Take(take)
            .ToListAsync();
    }

    private async Task<WakeUpCall?> LoadScopedAsync(int id, int? propertyId)
    {
        var call = await db.WakeUpCalls.FirstOrDefaultAsync(c => c.Id == id);
        return call != null && await ScopeMatchesAsync(call, propertyId) ? call : null;
    }

    private IQueryable<WakeUpCall> ApplyScope(IQueryable<WakeUpCall> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(c =>
            (c.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == c.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (c.RoomId.HasValue && db.Room.Any(room => room.ID == c.RoomId.Value && room.PropertyId == propertyId.Value)));
    }

    private async Task<bool> ScopeMatchesAsync(WakeUpCall call, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        if (call.Id > 0) return await ApplyScope(db.WakeUpCalls.Where(c => c.Id == call.Id), propertyId).AnyAsync();
        if (call.CheckInId.HasValue) return await db.CheckIns.AnyAsync(s => s.Id == call.CheckInId.Value && s.PropertyId == propertyId.Value);
        if (call.RoomId.HasValue) return await db.Room.AnyAsync(r => r.ID == call.RoomId.Value && r.PropertyId == propertyId.Value);
        return false;
    }

    public async Task<Dictionary<int, List<WakeUpCallAttempt>>> GetAttemptHistoryAsync(IEnumerable<int> callIds)
    {
        var ids = callIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await db.WakeUpCallAttempts
            .Where(a => ids.Contains(a.WakeUpCallId))
            .OrderBy(a => a.AttemptNumber)
            .GroupBy(a => a.WakeUpCallId)
            .ToDictionaryAsync(g => g.Key, g => g.ToList());
    }

    private async Task ApplyAuthoritativeStayAsync(WakeUpCall call)
    {
        if (!call.CheckInId.HasValue)
        {
            return;
        }

        var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(c => c.Id == call.CheckInId.Value);
        if (stay == null || stay.CheckOutDate.Date < DateTime.UtcNow.Date)
        {
            if (!string.IsNullOrWhiteSpace(call.RoomName) && !string.IsNullOrWhiteSpace(call.GuestName))
            {
                call.CheckInId = null;
                return;
            }

            throw new InvalidOperationException("Wake-up calls can only be scheduled for an active in-house stay, or with explicit room and guest details.");
        }

        call.RoomId = stay.RoomId;
        call.GuestName = stay.GuestName;
        var roomName = await db.Room.AsNoTracking()
            .Where(r => r.ID == stay.RoomId)
            .Select(r => r.Name)
            .FirstOrDefaultAsync();
        call.RoomName = string.IsNullOrWhiteSpace(roomName) ? $"Room #{stay.RoomId}" : roomName;
    }

    private async Task UpsertAttentionAsync(WakeUpCall call, string severity, string reason, string action)
    {
        if (attentionService == null)
        {
            return;
        }

        await attentionService.UpsertOpenAsync(
            AttentionKey(call.Id),
            OperationalAttentionKind.WakeUpUnresolved,
            "FrontDesk",
            severity,
            nameof(WakeUpCall),
            call.Id.ToString(),
            reason,
            action,
            call.NextRetryAt ?? call.ScheduledTime);
    }

    private async Task ResolveAttentionAsync(WakeUpCall call)
    {
        if (attentionService == null)
        {
            return;
        }

        await attentionService.ResolveAsync(AttentionKey(call.Id));
    }

    private async Task AuditAsync(WakeUpCall call, string action, string actor, object details)
    {
        if (auditService == null)
        {
            return;
        }

        await auditService.LogAsync(nameof(WakeUpCall), call.Id.ToString(), action, actor, details);
    }

    private static string AttentionKey(int callId)
    {
        return $"{OperationalAttentionKind.WakeUpUnresolved}:{nameof(WakeUpCall)}:{callId}";
    }

    private static string NormalizeOutcome(string outcome)
    {
        return outcome switch
        {
            WakeUpCallOutcome.Answered => WakeUpCallOutcome.Answered,
            WakeUpCallOutcome.Busy => WakeUpCallOutcome.Busy,
            WakeUpCallOutcome.GuestCancelled => WakeUpCallOutcome.GuestCancelled,
            WakeUpCallOutcome.RetryRequired => WakeUpCallOutcome.RetryRequired,
            _ => WakeUpCallOutcome.NoAnswer
        };
    }
}
