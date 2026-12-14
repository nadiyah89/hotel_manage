using System.Data;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reservations;

public sealed class InventoryHoldService(ApplicationDbContext db, RoomAvailabilityService availability)
{
    public async Task<InventoryHold?> TryCreateAsync(
        int propertyId,
        int categoryId,
        DateTime checkIn,
        DateTime checkOut,
        decimal quotedTotal,
        string? replaceHoldId = null,
        string? idempotencyKey = null,
        string? quoteSnapshotJson = null)
    {
        if (idempotencyKey != null && !Guid.TryParseExact(idempotencyKey, "N", out _))
            throw new ArgumentException("A valid review key is required.", nameof(idempotencyKey));

        var holdId = idempotencyKey ?? Guid.NewGuid().ToString("N");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var existing = await db.InventoryHolds.AsNoTracking().FirstOrDefaultAsync(h => h.Id == holdId);
        if (existing != null)
        {
            if (existing.PropertyId != propertyId || existing.RoomCategoryId != categoryId ||
                existing.CheckInDate != checkIn.Date || existing.CheckOutDate != checkOut.Date ||
                existing.QuotedTotal != quotedTotal ||
                existing.QuoteSnapshotJson != (quoteSnapshotJson ?? string.Empty))
                throw new InvalidOperationException("This booking review key was already used for different details.");

            return existing.Status == InventoryHold.Active && existing.ExpiresAtUtc > DateTime.UtcNow
                ? existing
                : null;
        }

        if (!string.IsNullOrWhiteSpace(replaceHoldId) && replaceHoldId != holdId)
        {
            var previous = await db.InventoryHolds.FirstOrDefaultAsync(h =>
                h.Id == replaceHoldId && h.PropertyId == propertyId && h.Status == InventoryHold.Active);
            if (previous != null)
                previous.Status = InventoryHold.Released;
        }

        // Flush the released hold so the availability query sees the new inventory count.
        await db.SaveChangesAsync();
        var available = await availability.CheckCategoryAvailabilityAsync(categoryId, propertyId, checkIn, checkOut);
        if (!available.IsAvailable)
        {
            await transaction.RollbackAsync();
            return null;
        }

        var now = DateTime.UtcNow;
        var hold = new InventoryHold
        {
            Id = holdId,
            PropertyId = propertyId,
            RoomCategoryId = categoryId,
            CheckInDate = checkIn.Date,
            CheckOutDate = checkOut.Date,
            QuotedTotal = quotedTotal,
            QuoteSnapshotJson = quoteSnapshotJson ?? string.Empty,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(10)
        };
        db.InventoryHolds.Add(hold);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return hold;
    }

    public Task<int> ExpireDueAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        return db.InventoryHolds
            .Where(h => h.Status == InventoryHold.Active && h.ExpiresAtUtc <= now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(h => h.Status, InventoryHold.Expired), cancellationToken);
    }
}
