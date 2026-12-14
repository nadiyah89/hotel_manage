using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Housekeeping;

public class LostAndFoundService(ApplicationDbContext db, ILogger<LostAndFoundService>? logger = null)
{
    public async Task<LostAndFoundItem> RegisterItemAsync(LostAndFoundItem item, string actor = "Staff")
    {
        item.DateFound = DateTime.UtcNow;
        item.Status = "Found";
        if (string.IsNullOrWhiteSpace(item.ReferenceNumber))
        {
            item.ReferenceNumber = $"LF-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        }
        item.HandledBy = actor;

        db.LostAndFoundItems.Add(item);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS LostAndFound] Item {Ref} ('{Item}') registered by {Actor} at {Location}.",
            item.ReferenceNumber, item.ItemName, actor, item.LocationFound);

        return item;
    }

    public async Task<string?> ClaimAndReturnItemAsync(
        int itemId,
        string returnedTo,
        string proofOrNotes,
        string actor = "Staff")
    {
        var item = await db.LostAndFoundItems.FindAsync(itemId);
        if (item == null) return "Lost and found item not found.";

        if (item.Status == "Claimed") return "Item has already been claimed.";

        item.Status = "Claimed";
        item.ClaimedAt = DateTime.UtcNow;
        item.ReturnedTo = returnedTo.Trim();
        item.ProofOfIdentityOrNotes = proofOrNotes.Trim();
        item.HandledBy = actor;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS LostAndFound] Item {Ref} returned to {ReturnedTo} by {Actor}.",
            item.ReferenceNumber, returnedTo, actor);

        return null;
    }

    public async Task<List<LostAndFoundItem>> GetUnclaimedItemsAsync()
    {
        return await db.LostAndFoundItems
            .Where(i => i.Status == "Found")
            .OrderByDescending(i => i.DateFound)
            .ToListAsync();
    }
}
