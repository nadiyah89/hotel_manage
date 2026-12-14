using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.FrontDesk;

public class SpecialOccasionService(ApplicationDbContext db, ILogger<SpecialOccasionService>? logger = null)
{
    public async Task<SpecialOccasion> RegisterOccasionAsync(SpecialOccasion occasion, int? propertyId = null)
    {
        if (propertyId.HasValue)
        {
            if ((occasion.PropertyId.HasValue && occasion.PropertyId != propertyId) ||
                (occasion.CheckInId.HasValue && !await db.CheckIns.AnyAsync(s =>
                    s.Id == occasion.CheckInId && s.PropertyId == propertyId)) ||
                (occasion.RoomId.HasValue && !await db.Room.AnyAsync(r =>
                    r.ID == occasion.RoomId && r.PropertyId == propertyId)))
                throw new UnauthorizedAccessException("Special occasion does not belong to the selected property.");
            occasion.PropertyId = propertyId;
        }
        else if (!occasion.PropertyId.HasValue && occasion.CheckInId.HasValue)
            occasion.PropertyId = await db.CheckIns.Where(s => s.Id == occasion.CheckInId)
                .Select(s => (int?)s.PropertyId).FirstOrDefaultAsync();
        else if (!occasion.PropertyId.HasValue && occasion.RoomId.HasValue)
            occasion.PropertyId = await db.Room.Where(r => r.ID == occasion.RoomId)
                .Select(r => (int?)r.PropertyId).FirstOrDefaultAsync();

        occasion.CreatedAt = DateTime.UtcNow;
        occasion.Status = "Planned";

        db.SpecialOccasions.Add(occasion);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Occasion] Occasion '{Type}' registered for {GuestName} (Room {RoomName}) on {Date:yyyy-MM-dd}.",
            occasion.OccasionType, occasion.GuestName, occasion.RoomName, occasion.OccasionDate);

        return occasion;
    }

    public async Task<string?> MarkFulfilledAsync(int occasionId, string actor = "Staff", int? propertyId = null)
    {
        var occasion = await ApplyScope(db.SpecialOccasions, propertyId)
            .FirstOrDefaultAsync(o => o.Id == occasionId);
        if (occasion == null) return "Special occasion not found.";
        if (occasion.Status != "Planned") return $"Cannot fulfil a {occasion.Status} occasion.";

        occasion.Status = "Fulfilled";
        occasion.FulfilledAt = DateTime.UtcNow;
        occasion.FulfilledBy = actor;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Occasion] Occasion {OccasionId} marked fulfilled by {Actor}.",
            occasionId, actor);

        return null;
    }

    public async Task<List<SpecialOccasion>> GetUpcomingOccasionsAsync(DateTime fromDate, DateTime toDate, int? propertyId = null)
    {
        return await ApplyScope(db.SpecialOccasions, propertyId)
            .Where(o => o.Status == "Planned" && o.OccasionDate.Date >= fromDate.Date && o.OccasionDate.Date <= toDate.Date)
            .OrderBy(o => o.OccasionDate)
            .ToListAsync();
    }

    private IQueryable<SpecialOccasion> ApplyScope(IQueryable<SpecialOccasion> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(o => o.PropertyId == propertyId.Value || (!o.PropertyId.HasValue &&
            ((o.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == o.CheckInId && s.PropertyId == propertyId.Value)) ||
             (o.RoomId.HasValue && db.Room.Any(r => r.ID == o.RoomId && r.PropertyId == propertyId.Value)))));
    }
}
