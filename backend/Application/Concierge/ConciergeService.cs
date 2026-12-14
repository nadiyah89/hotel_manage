using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Concierge;

/// <summary>
/// Authoritative application service for Concierge operations.
/// </summary>
public class ConciergeService(
    ApplicationDbContext db,
    ILogger<ConciergeService>? logger = null,
    HotelAuditService? auditService = null)
{
    public async Task<ConciergeRequest> CreateRequestAsync(ConciergeRequest request, int? propertyId = null)
    {
        if (!await ScopeMatchesAsync(request, propertyId))
        {
            throw new UnauthorizedAccessException("Concierge request does not belong to the selected property.");
        }

        request.Status = "Open";
        request.CreatedAt = DateTime.UtcNow;

        db.ConciergeRequests.Add(request);
        await db.SaveChangesAsync();
        await LinkParentAsync(request, "ConciergeCreated", request.CreatedBy);

        logger?.LogInformation("[SharannOS Concierge] Request {RequestId} ({Category}) created for {GuestName}.",
            request.Id, request.Category, request.GuestName);

        return request;
    }

    public async Task<string?> AssignOwnerAsync(int requestId, string owner, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedAsync(requestId, propertyId);
        if (request == null) return "Concierge request not found.";

        request.ConciergeOwner = owner.Trim();
        request.Status = "InProgress";
        await db.SaveChangesAsync();
        await LinkParentAsync(request, "ConciergeAssigned", actor);

        logger?.LogInformation("[SharannOS Concierge] Request {RequestId} assigned to {Owner} by {Actor}.",
            requestId, owner, actor);
        return null;
    }

    public async Task<string?> StartProgressAsync(int requestId, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedAsync(requestId, propertyId);
        if (request == null) return "Concierge request not found.";
        if (request.Status is "Completed" or "Cancelled") return $"Cannot start a {request.Status} concierge request.";

        request.Status = "InProgress";
        await db.SaveChangesAsync();
        await LinkParentAsync(request, "ConciergeStarted", actor);
        return null;
    }

    public async Task<string?> CompleteRequestAsync(int requestId, string confirmationDetails, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedAsync(requestId, propertyId);
        if (request == null) return "Concierge request not found.";

        request.Status = "Completed";
        request.ConfirmationDetails = confirmationDetails.Trim();
        request.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await CompleteParentAsync(request, confirmationDetails, actor);

        logger?.LogInformation("[SharannOS Concierge] Request {RequestId} completed by {Actor}.", requestId, actor);
        return null;
    }

    public async Task<string?> CancelRequestAsync(int requestId, string reason, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedAsync(requestId, propertyId);
        if (request == null) return "Concierge request not found.";
        if (request.Status == "Completed") return "Cannot cancel a completed concierge request.";
        if (request.Status == "Cancelled") return null;

        request.Status = "Cancelled";
        request.CancelledAt = DateTime.UtcNow;
        request.Notes = string.IsNullOrWhiteSpace(request.Notes) ? $"Cancelled: {reason}" : $"{request.Notes} | Cancelled: {reason}";
        await db.SaveChangesAsync();
        await CancelParentAsync(request, reason, actor);
        return null;
    }

    public async Task<List<ConciergeRequest>> GetActiveRequestsAsync(int? propertyId = null)
    {
        return await ApplyScope(db.ConciergeRequests.AsQueryable(), propertyId)
            .Where(r => r.Status == "Open" || r.Status == "InProgress")
            .OrderBy(r => r.TargetDateTime ?? r.CreatedAt)
            .ToListAsync();
    }

    private async Task<ConciergeRequest?> LoadScopedAsync(int requestId, int? propertyId)
    {
        var request = await db.ConciergeRequests.FirstOrDefaultAsync(r => r.Id == requestId);
        if (request == null || !await ScopeMatchesAsync(request, propertyId))
        {
            return null;
        }

        return request;
    }

    private IQueryable<ConciergeRequest> ApplyScope(IQueryable<ConciergeRequest> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(r =>
            (r.StayId.HasValue && db.CheckIns.Any(s => s.Id == r.StayId.Value && s.PropertyId == propertyId.Value)) ||
            (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId.Value)) ||
            (r.GuestServiceRequestId.HasValue && db.GuestServiceRequests.Any(g => g.Id == r.GuestServiceRequestId.Value &&
                ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                 (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))))));
    }

    private async Task<bool> ScopeMatchesAsync(ConciergeRequest request, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        return await ApplyScope(db.ConciergeRequests.Where(r => r.Id == request.Id), propertyId).AnyAsync()
            || (request.Id == 0 && (
                (request.StayId.HasValue && await db.CheckIns.AnyAsync(s => s.Id == request.StayId.Value && s.PropertyId == propertyId.Value)) ||
                (request.RoomId.HasValue && await db.Room.AnyAsync(r => r.ID == request.RoomId.Value && r.PropertyId == propertyId.Value)) ||
                (request.GuestServiceRequestId.HasValue && await db.GuestServiceRequests.AnyAsync(g => g.Id == request.GuestServiceRequestId.Value &&
                    ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                     (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value)))))));
    }

    private async Task LinkParentAsync(ConciergeRequest request, string action, string actor)
    {
        if (request.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(request);
            if (parent != null)
            {
                parent.LinkedEntityType = nameof(ConciergeRequest);
                parent.LinkedEntityId = request.Id;
                if (parent.Status == GuestRequestStatus.New && request.Status == "InProgress")
                {
                    parent.Status = GuestRequestStatus.InProgress;
                    parent.StartedAt ??= DateTime.UtcNow;
                }
                await db.SaveChangesAsync();
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(ConciergeRequest), request.Id.ToString(), action, actor, new { request.Status, request.ConciergeOwner, request.GuestServiceRequestId });
        }
    }

    private async Task CompleteParentAsync(ConciergeRequest request, string details, string actor)
    {
        if (request.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(request);
            if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
            {
                parent.Status = GuestRequestStatus.Completed;
                parent.CompletedAt = DateTime.UtcNow;
                parent.ResolutionDetails = string.IsNullOrWhiteSpace(details) ? "Concierge request completed." : details.Trim();
                parent.LinkedEntityType = nameof(ConciergeRequest);
                parent.LinkedEntityId = request.Id;
                await db.SaveChangesAsync();
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(ConciergeRequest), request.Id.ToString(), "ConciergeCompleted", actor, new { request.ConfirmationDetails, request.GuestServiceRequestId });
        }
    }

    private async Task CancelParentAsync(ConciergeRequest request, string reason, string actor)
    {
        if (request.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(request);
            if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
            {
                parent.Status = GuestRequestStatus.Cancelled;
                parent.CancelledAt = DateTime.UtcNow;
                parent.Notes = string.IsNullOrWhiteSpace(parent.Notes) ? $"Cancelled: {reason}" : $"{parent.Notes} | Cancelled: {reason}";
                await db.SaveChangesAsync();
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(ConciergeRequest), request.Id.ToString(), "ConciergeCancelled", actor, new { Reason = reason, request.GuestServiceRequestId });
        }
    }

    private async Task<GuestServiceRequest?> LoadParentForChildAsync(ConciergeRequest request)
    {
        if (!request.GuestServiceRequestId.HasValue)
        {
            return null;
        }

        return await db.GuestServiceRequests.FirstOrDefaultAsync(parent =>
            parent.Id == request.GuestServiceRequestId.Value &&
            ((request.StayId.HasValue && parent.CheckInId == request.StayId) ||
             (request.RoomId.HasValue && parent.RoomId == request.RoomId) ||
             (!request.StayId.HasValue &&
              !request.RoomId.HasValue &&
              parent.GuestName == request.GuestName &&
              parent.RoomName == request.RoomName)));
    }
}
