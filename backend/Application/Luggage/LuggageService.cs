using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Luggage;

/// <summary>
/// Authoritative application service for Bell Desk & Luggage tracking.
/// </summary>
public class LuggageService(
    ApplicationDbContext db,
    ILogger<LuggageService>? logger = null,
    HotelAuditService? auditService = null)
{
    public async Task<LuggageRecord> CheckInLuggageAsync(LuggageRecord record, string actor = "Staff", int? propertyId = null)
    {
        if (!await ScopeMatchesAsync(record, propertyId))
        {
            throw new UnauthorizedAccessException("Luggage record does not belong to the selected property.");
        }

        record.CreatedAt = DateTime.UtcNow;
        record.CreatedBy = actor;
        if (string.IsNullOrWhiteSpace(record.TagReference))
        {
            record.TagReference = $"BAG-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        }

        db.LuggageRecords.Add(record);
        await db.SaveChangesAsync();
        await LinkParentAsync(record, "LuggageCreated", actor);

        logger?.LogInformation("[SharannOS BellDesk] Tag {Tag} ({Bags} bags) created for {GuestName} (Room {RoomName}).",
            record.TagReference, record.BagCount, record.GuestName, record.RoomName);

        return record;
    }

    public async Task<string?> MarkDeliveredToRoomAsync(int luggageId, string staffName, string actor = "Staff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(luggageId, propertyId);
        if (record == null) return "Luggage record not found.";

        record.Status = "DeliveredToRoom";
        record.AssignedStaff = staffName.Trim();
        record.CompletedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        await CompleteParentAsync(record, $"Luggage {record.TagReference} delivered to room.", actor);
        logger?.LogInformation("[SharannOS BellDesk] Luggage {Tag} delivered to Room {RoomName} by {Staff}.",
            record.TagReference, record.RoomName, staffName);

        return null;
    }

    public async Task<string?> MarkPickupCompletedAsync(int luggageId, string storageLocation, string actor = "Staff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(luggageId, propertyId);
        if (record == null) return "Luggage record not found.";

        record.Status = "Stored";
        record.StorageLocation = storageLocation.Trim();
        record.CompletedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        await LinkParentAsync(record, "LuggageStored", actor);
        logger?.LogInformation("[SharannOS BellDesk] Luggage {Tag} picked up and stored at {Location} by {Actor}.",
            record.TagReference, storageLocation, actor);

        return null;
    }

    public async Task<string?> ReleaseToGuestAsync(int luggageId, string actor = "Staff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(luggageId, propertyId);
        if (record == null) return "Luggage record not found.";

        record.Status = "ReleasedToGuest";
        record.CompletedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        await CompleteParentAsync(record, $"Luggage {record.TagReference} released to guest.", actor);
        logger?.LogInformation("[SharannOS BellDesk] Luggage {Tag} released to guest by {Actor}.",
            record.TagReference, actor);

        return null;
    }

    public async Task<string?> MarkInTransitAsync(int luggageId, string staffName, string actor = "Staff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(luggageId, propertyId);
        if (record == null) return "Luggage record not found.";

        record.Status = "InTransit";
        record.AssignedStaff = staffName.Trim();

        await db.SaveChangesAsync();
        await LinkParentAsync(record, "LuggageInTransit", actor);
        logger?.LogInformation("[SharannOS BellDesk] Luggage {Tag} marked InTransit by {Staff} ({Actor}).",
            record.TagReference, staffName, actor);

        return null;
    }

    public async Task<List<LuggageRecord>> GetActiveDeliveriesAsync(int? propertyId = null)
    {
        return await ApplyScope(db.LuggageRecords.AsQueryable(), propertyId)
            .Where(r => r.Status == "CheckedIn" || r.Status == "InTransit")
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<LuggageRecord>> GetActiveStoredLuggageAsync(int? propertyId = null)
    {
        return await ApplyScope(db.LuggageRecords.AsQueryable(), propertyId)
            .Where(r => r.Status == "Stored")
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<LuggageRecord>> GetAllLuggageAsync(int limit = 50, int? propertyId = null)
    {
        return await ApplyScope(db.LuggageRecords.AsQueryable(), propertyId)
            .OrderByDescending(r => r.CreatedAt)
            .Take(limit)
            .ToListAsync();
    }

    private async Task<LuggageRecord?> LoadScopedAsync(int id, int? propertyId)
    {
        var record = await db.LuggageRecords.FirstOrDefaultAsync(r => r.Id == id);
        return record != null && await ScopeMatchesAsync(record, propertyId) ? record : null;
    }

    private IQueryable<LuggageRecord> ApplyScope(IQueryable<LuggageRecord> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(r =>
            (r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId.Value)) ||
            (r.GuestServiceRequestId.HasValue && db.GuestServiceRequests.Any(g => g.Id == r.GuestServiceRequestId.Value &&
                ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                 (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))))));
    }

    private async Task<bool> ScopeMatchesAsync(LuggageRecord record, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        if (record.Id > 0) return await ApplyScope(db.LuggageRecords.Where(r => r.Id == record.Id), propertyId).AnyAsync();
        if (record.CheckInId.HasValue) return await db.CheckIns.AnyAsync(s => s.Id == record.CheckInId.Value && s.PropertyId == propertyId.Value);
        if (record.RoomId.HasValue) return await db.Room.AnyAsync(r => r.ID == record.RoomId.Value && r.PropertyId == propertyId.Value);
        if (record.GuestServiceRequestId.HasValue) return await db.GuestServiceRequests.AnyAsync(g => g.Id == record.GuestServiceRequestId.Value &&
            ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
             (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))));
        return false;
    }

    private async Task LinkParentAsync(LuggageRecord record, string action, string actor)
    {
        if (record.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(record);
            if (parent != null)
            {
                parent.LinkedEntityType = nameof(LuggageRecord);
                parent.LinkedEntityId = record.Id;
                if (record.Status == "InTransit" && parent.Status is GuestRequestStatus.New or GuestRequestStatus.Acknowledged)
                {
                    parent.Status = GuestRequestStatus.InProgress;
                    parent.StartedAt ??= DateTime.UtcNow;
                }
                await db.SaveChangesAsync();
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(LuggageRecord), record.Id.ToString(), action, actor, new { record.Status, record.TagReference, record.GuestServiceRequestId });
        }
    }

    private async Task CompleteParentAsync(LuggageRecord record, string details, string actor)
    {
        if (record.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(record);
            if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
            {
                parent.Status = GuestRequestStatus.Completed;
                parent.CompletedAt = DateTime.UtcNow;
                parent.ResolutionDetails = details;
                parent.LinkedEntityType = nameof(LuggageRecord);
                parent.LinkedEntityId = record.Id;
                await db.SaveChangesAsync();
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(LuggageRecord), record.Id.ToString(), "LuggageCompleted", actor, new { record.Status, record.TagReference, record.GuestServiceRequestId });
        }
    }

    private async Task<GuestServiceRequest?> LoadParentForChildAsync(LuggageRecord record)
    {
        if (!record.GuestServiceRequestId.HasValue)
        {
            return null;
        }

        return await db.GuestServiceRequests.FirstOrDefaultAsync(parent =>
            parent.Id == record.GuestServiceRequestId.Value &&
            ((record.CheckInId.HasValue && parent.CheckInId == record.CheckInId) ||
             (record.RoomId.HasValue && parent.RoomId == record.RoomId) ||
             (!record.CheckInId.HasValue &&
              !record.RoomId.HasValue &&
              parent.GuestName == record.GuestName &&
              parent.RoomName == record.RoomName)));
    }
}
