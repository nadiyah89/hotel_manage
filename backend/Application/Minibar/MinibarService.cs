using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Minibar;

/// <summary>
/// Authoritative application service for recording and posting minibar consumption to folios.
/// </summary>
public class MinibarService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    ILogger<MinibarService>? logger = null,
    PropertyConfigurationService? propertyConfig = null)
{
    public async Task<FolioPostingResult> RecordAndPostConsumptionAsync(
        int stayId,
        int roomId,
        string roomName,
        string itemName,
        int quantity,
        decimal unitPrice,
        decimal taxAmount,
        string actor = "Attendant",
        string? customIdempotencyKey = null,
        int? propertyId = null)
    {
        var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stayId);
        if (stay == null || (propertyId.HasValue && stay.PropertyId != propertyId.Value) ||
            stay.RoomId != roomId || await db.StayDepartures.AnyAsync(d => d.CheckInId == stayId))
            return new FolioPostingResult(false, "Select an active stay and room in this hotel.", null, null, 0);

        var settings = await (propertyConfig ?? new PropertyConfigurationService(db)).GetSettingsAsync(stay.PropertyId);
        if (!settings.EnableMinibar)
            return new FolioPostingResult(false, "Minibar charges are disabled for this hotel.", null, null, 0);

        var cleanItemName = itemName?.Trim() ?? string.Empty;
        if (cleanItemName.Length is < 2 or > 120 || quantity is < 1 or > 100 ||
            unitPrice is < 0 or > 100000 || taxAmount is < 0 or > 100000 ||
            decimal.Round(unitPrice, 2) != unitPrice || decimal.Round(taxAmount, 2) != taxAmount ||
            quantity * unitPrice + taxAmount > 500000)
            return new FolioPostingResult(false, "Enter a valid item, quantity, price, and tax amount.", null, null, 0);

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == roomId && r.PropertyId == stay.PropertyId);
        if (room == null)
            return new FolioPostingResult(false, "The stay room is unavailable in this hotel.", null, null, 0);

        var idempotencyKey = string.IsNullOrWhiteSpace(customIdempotencyKey)
            ? $"minibar-{Guid.NewGuid():N}"
            : customIdempotencyKey.Trim();
        if (idempotencyKey.Length > 100)
            return new FolioPostingResult(false, "The request key is invalid.", null, null, 0);

        var existing = await db.MinibarConsumptions.FirstOrDefaultAsync(c => c.CheckInId == stayId && c.IdempotencyKey == idempotencyKey);
        if (existing != null)
        {
            if (existing.ItemName != cleanItemName || existing.Quantity != quantity ||
                existing.UnitPrice != unitPrice || existing.TaxAmount != taxAmount)
                return new FolioPostingResult(false, "This request key was already used for a different charge.", null, null, 0);

            var retry = await folioPostingService.PostMinibarConsumptionToFolioAsync(existing.Id, actor, idempotencyKey);
            return retry with { AlreadyPosted = retry.Success };
        }

        if (await db.Folios.AnyAsync(f => f.CheckInId == stayId && f.Status != FolioStatus.Open))
            return new FolioPostingResult(false, "The stay folio is closed and cannot accept minibar charges.", null, null, 0);

        var totalAmount = (quantity * unitPrice) + taxAmount;
        await using var transaction = await db.Database.BeginTransactionAsync();

        var consumption = new MinibarConsumption
        {
            CheckInId = stayId,
            RoomId = roomId,
            RoomName = room.Name,
            ItemName = cleanItemName,
            Quantity = quantity,
            UnitPrice = unitPrice,
            TaxAmount = taxAmount,
            TotalAmount = totalAmount,
            RecordedBy = actor,
            PostedAt = DateTime.UtcNow,
            IdempotencyKey = idempotencyKey
        };

        db.MinibarConsumptions.Add(consumption);
        await db.SaveChangesAsync();

        var result = await folioPostingService.PostMinibarConsumptionToFolioAsync(
            consumption.Id,
            actor,
            idempotencyKey);

        if (!result.Success)
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            return result;
        }

        await transaction.CommitAsync();

        logger?.LogInformation("[SharannOS Minibar] Minibar item '{Item}' (Qty {Qty}) recorded for Room {Room} and charged to Folio {FolioId}.",
            cleanItemName, quantity, room.Name, result.FolioId);

        return result;
    }

    public async Task<List<MinibarConsumption>> GetConsumptionsForStayAsync(int stayId, int? propertyId = null)
    {
        return await db.MinibarConsumptions
            .Where(c => c.CheckInId == stayId && (!propertyId.HasValue || db.CheckIns.Any(s => s.Id == c.CheckInId && s.PropertyId == propertyId.Value)))
            .OrderByDescending(c => c.PostedAt)
            .ToListAsync();
    }
}
