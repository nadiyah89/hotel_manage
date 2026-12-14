using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Billing;

/// <summary>
/// Authoritative domain service for managing the persistent guest folio financial ledger.
/// Enforces ledger immutability: once posted, charges cannot be edited or deleted.
/// Corrections occur exclusively via auditable voids or offsetting adjustment entries.
/// </summary>
public class FolioLedgerService(
    ApplicationDbContext db,
    TaxService taxService,
    HotelAuditService auditService,
    ILogger<FolioLedgerService> logger,
    INightAuditService? nightAuditService = null)
{
    private async Task<DateTime> ResolvePostingDateAsync()
    {
        if (nightAuditService != null)
        {
            var bd = await nightAuditService.GetCurrentBusinessDateAsync();
            return bd.CurrentBusinessDate.Date.Add(DateTime.UtcNow.TimeOfDay);
        }
        return DateTime.UtcNow;
    }

    /// <summary>
    /// Retrieves or creates an active persistent folio for a given stay.
    /// If an active folio exists, returns it. If not, initializes a new folio from the stay record.
    /// </summary>
    public async Task<Folio> GetOrCreateFolioForStayAsync(int stayId, string actor)
    {
        var existingFolio = await db.Folios
            .Include(f => f.Items)
            .Include(f => f.Payments)
            .FirstOrDefaultAsync(f => f.CheckInId == stayId && f.Status == FolioStatus.Open);

        if (existingFolio != null)
            return existingFolio;

        var stay = await db.CheckIns.FindAsync(stayId);
        if (stay == null)
            throw new InvalidOperationException($"Stay with ID {stayId} was not found.");

        var room = await db.Room.FindAsync(stay.RoomId);

        var folio = new Folio
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName ?? "Guest",
            RoomName = room?.Name ?? $"Room #{stay.RoomId}",
            Status = FolioStatus.Open,
            OpenedAt = stay.CreatedAt > DateTime.MinValue ? stay.CreatedAt : DateTime.UtcNow,
            CreatedBy = string.IsNullOrWhiteSpace(actor) ? "System" : actor,
            Currency = "INR",
            ConcurrencyToken = Guid.NewGuid().ToString("N")
        };

        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(Folio),
            folio.Id.ToString(),
            HotelAuditActions.FolioCreated,
            actor,
            new { StayId = stay.Id, Guest = folio.GuestName, Room = folio.RoomName });

        return folio;
    }

    /// <summary>
    /// Posts initial room rate and extra adult charges for a stay using the agreed booking rate.
    /// Idempotent: will not post duplicate room charges if already posted for the stay.
    /// </summary>
    public async Task PostInitialRoomChargesAsync(
        int folioId,
        decimal agreedNightlyRate,
        int nights,
        int extraAdults,
        decimal extraAdultRatePerNight,
        string actor)
    {
        var folio = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.Id == folioId);
        if (folio == null)
            throw new InvalidOperationException($"Folio {folioId} not found.");

        if (folio.Status != FolioStatus.Open)
            throw new InvalidOperationException($"Cannot post charges to a {folio.Status} folio.");

        // Check idempotency: avoid duplicate initial room charges
        var alreadyPosted = folio.Items.Any(i => !i.IsVoided && i.Type == FolioItemType.RoomCharge && i.SourceType == "CheckIn");
        if (alreadyPosted)
        {
            logger.LogInformation("[SharannOS Folio] Room charges already posted for Folio {FolioId}. Skipping.", folioId);
            return;
        }

        var stayNights = Math.Max(1, nights);
        var baseRoomCharge = agreedNightlyRate * stayNights;

        // 1. Room Charge Line Item
        var roomTax = taxService.CalculateRoomTax(agreedNightlyRate, baseRoomCharge);
        var roomItem = new FolioItem
        {
            FolioId = folioId,
            Type = FolioItemType.RoomCharge,
            Description = $"Room Accommodation ({stayNights} night{(stayNights > 1 ? "s" : "")} @ {agreedNightlyRate:F2}/night)",
            Quantity = stayNights,
            UnitPrice = agreedNightlyRate,
            TaxAmount = roomTax.TotalTax,
            DiscountAmount = 0m,
            NetAmount = baseRoomCharge + roomTax.TotalTax,
            SourceType = "CheckIn",
            SourceId = folio.CheckInId.ToString(),
            IdempotencyKey = $"room-charge-{folio.CheckInId}",
            PostedAt = await ResolvePostingDateAsync(),
            PostedBy = actor
        };
        db.FolioItems.Add(roomItem);

        // 2. Extra Guest Line Item (if applicable)
        if (extraAdults > 0 && extraAdultRatePerNight > 0)
        {
            var extraGuestSubTotal = extraAdults * extraAdultRatePerNight * stayNights;
            var extraTax = taxService.CalculateRoomTax(agreedNightlyRate, extraGuestSubTotal);
            var extraItem = new FolioItem
            {
                FolioId = folioId,
                Type = FolioItemType.ExtraGuest,
                Description = $"Extra Guest Charges ({extraAdults} guest{(extraAdults > 1 ? "s" : "")} x {stayNights} night{(stayNights > 1 ? "s" : "")})",
                Quantity = extraAdults * stayNights,
                UnitPrice = extraAdultRatePerNight,
                TaxAmount = extraTax.TotalTax,
                DiscountAmount = 0m,
                NetAmount = extraGuestSubTotal + extraTax.TotalTax,
                SourceType = "CheckIn",
                SourceId = folio.CheckInId.ToString(),
                IdempotencyKey = $"extra-guest-{folio.CheckInId}",
                PostedAt = await ResolvePostingDateAsync(),
                PostedBy = actor
            };
            db.FolioItems.Add(extraItem);
        }

        folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(Folio),
            folioId.ToString(),
            HotelAuditActions.ChargePosted,
            actor,
            new { Type = FolioItemType.RoomCharge, BaseAmount = baseRoomCharge, Tax = roomTax.TotalTax });
    }

    /// <summary>
    /// Posts an arbitrary itemized charge to the folio with idempotency support.
    /// </summary>
    public async Task<FolioItem> PostChargeAsync(
        int folioId,
        string type,
        string description,
        int quantity,
        decimal unitPrice,
        decimal taxAmount,
        decimal discountAmount,
        string actor,
        string sourceType = "Manual",
        string sourceId = "",
        string? idempotencyKey = null)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity must be greater than zero.", nameof(quantity));
        if (unitPrice < 0)
            throw new ArgumentException("Unit price cannot be negative.", nameof(unitPrice));
        if (!FolioItemType.All.Contains(type, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Invalid charge type: '{type}'.", nameof(type));

        var folio = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.Id == folioId);
        if (folio == null)
            throw new InvalidOperationException($"Folio {folioId} not found.");
        if (folio.Status != FolioStatus.Open)
            throw new InvalidOperationException($"Cannot post charges to a {folio.Status} folio.");

        // Idempotency check: if already posted with this idempotency key, return existing item
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = folio.Items.FirstOrDefault(i => !i.IsVoided && i.IdempotencyKey == idempotencyKey);
            if (existing != null)
            {
                logger.LogInformation("[SharannOS Idempotency] Charge with IdempotencyKey '{Key}' already posted. Returning existing FolioItem {ItemId}.",
                    idempotencyKey, existing.Id);
                return existing;
            }
        }

        var subTotal = quantity * unitPrice;
        var netAmount = decimal.Round(subTotal + taxAmount - discountAmount, 2, MidpointRounding.AwayFromZero);

        var item = new FolioItem
        {
            FolioId = folioId,
            Type = type,
            Description = description,
            Quantity = quantity,
            UnitPrice = unitPrice,
            TaxAmount = taxAmount,
            DiscountAmount = discountAmount,
            NetAmount = netAmount,
            SourceType = sourceType,
            SourceId = sourceId,
            IdempotencyKey = idempotencyKey,
            PostedAt = await ResolvePostingDateAsync(),
            PostedBy = string.IsNullOrWhiteSpace(actor) ? "System" : actor
        };

        db.FolioItems.Add(item);
        folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(FolioItem),
            item.Id.ToString(),
            HotelAuditActions.ChargePosted,
            actor,
            new { FolioId = folioId, Type = type, Description = description, NetAmount = netAmount, IdempotencyKey = idempotencyKey });

        return item;
    }

    /// <summary>
    /// Voids an existing line item. Preserves historical audit record without destructive deletion.
    /// Requires an explicit non-empty reason.
    /// </summary>
    public async Task<string?> VoidChargeAsync(int folioItemId, string reason, string actor)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return "A non-empty reason is strictly required to void a posted charge.";

        var item = await db.FolioItems.Include(i => i.Folio).FirstOrDefaultAsync(i => i.Id == folioItemId);
        if (item == null)
            return $"Folio item {folioItemId} not found.";

        if (item.IsVoided)
            return "This charge has already been voided.";

        if (item.Folio != null && item.Folio.Status == FolioStatus.Closed)
            return "Cannot void charges on a closed folio.";

        item.IsVoided = true;
        item.VoidReason = reason.Trim();
        item.VoidedAt = DateTime.UtcNow;
        item.VoidedBy = string.IsNullOrWhiteSpace(actor) ? "Staff" : actor;

        if (item.Folio != null)
        {
            item.Folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        }

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(FolioItem),
            folioItemId.ToString(),
            HotelAuditActions.ChargeVoided,
            actor,
            new { FolioId = item.FolioId, OriginalType = item.Type, OriginalAmount = item.NetAmount, Reason = reason });

        return null; // Success
    }

    /// <summary>
    /// Posts a controlled folio adjustment or credit with mandatory reason.
    /// </summary>
    public async Task<FolioItem> PostAdjustmentAsync(int folioId, decimal amount, string reason, string actor)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is mandatory for any ledger adjustment.", nameof(reason));

        var folio = await db.Folios.FindAsync(folioId);
        if (folio == null)
            throw new InvalidOperationException($"Folio {folioId} not found.");
        if (folio.Status != FolioStatus.Open)
            throw new InvalidOperationException($"Cannot post adjustment to a {folio.Status} folio.");

        var item = new FolioItem
        {
            FolioId = folioId,
            Type = FolioItemType.Adjustment,
            Description = $"Adjustment: {reason.Trim()}",
            Quantity = 1,
            UnitPrice = amount,
            TaxAmount = 0m,
            DiscountAmount = 0m,
            NetAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero),
            SourceType = "Adjustment",
            SourceId = Guid.NewGuid().ToString("N")[..8],
            PostedAt = await ResolvePostingDateAsync(),
            PostedBy = actor
        };

        db.FolioItems.Add(item);
        folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(FolioItem),
            item.Id.ToString(),
            HotelAuditActions.AdjustmentPosted,
            actor,
            new { FolioId = folioId, Amount = amount, Reason = reason });

        return item;
    }

    /// <summary>
    /// Applies a commercial discount line item to the folio. Requires explicit reason.
    /// </summary>
    public async Task<FolioItem> ApplyDiscountAsync(int folioId, decimal discountAmount, string reason, string actor)
    {
        if (discountAmount <= 0)
            throw new ArgumentException("Discount amount must be positive.", nameof(discountAmount));
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is mandatory for discounts.", nameof(reason));

        var folio = await db.Folios.FindAsync(folioId);
        if (folio == null)
            throw new InvalidOperationException($"Folio {folioId} not found.");
        if (folio.Status != FolioStatus.Open)
            throw new InvalidOperationException($"Cannot apply discount to a {folio.Status} folio.");

        var item = new FolioItem
        {
            FolioId = folioId,
            Type = FolioItemType.Discount,
            Description = $"Discount: {reason.Trim()}",
            Quantity = 1,
            UnitPrice = -discountAmount, // negative reduction
            TaxAmount = 0m,
            DiscountAmount = discountAmount,
            NetAmount = -decimal.Round(discountAmount, 2, MidpointRounding.AwayFromZero),
            SourceType = "Discount",
            SourceId = Guid.NewGuid().ToString("N")[..8],
            PostedAt = await ResolvePostingDateAsync(),
            PostedBy = actor
        };

        db.FolioItems.Add(item);
        folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(FolioItem),
            item.Id.ToString(),
            HotelAuditActions.DiscountApplied,
            actor,
            new { FolioId = folioId, Amount = discountAmount, Reason = reason });

        return item;
    }

    /// <summary>
    /// Closes an open folio upon verified guest departure and full settlement.
    /// </summary>
    public async Task<string?> CloseFolioAsync(int folioId, string actor)
    {
        var folio = await db.Folios
            .Include(f => f.Items)
            .Include(f => f.Payments)
            .FirstOrDefaultAsync(f => f.Id == folioId);

        if (folio == null)
            return $"Folio {folioId} not found.";

        if (folio.Status == FolioStatus.Closed)
            return null; // Already closed (idempotent)

        if (!folio.IsSettled)
            return $"Cannot close folio {folioId} with an outstanding balance of {folio.OutstandingBalance:F2}.";

        folio.Status = FolioStatus.Closed;
        folio.ClosedAt = DateTime.UtcNow;
        folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(Folio),
            folioId.ToString(),
            HotelAuditActions.FolioClosed,
            actor,
            new { FinalBalance = folio.OutstandingBalance, TotalCharges = folio.GrandTotal, TotalPaid = folio.TotalPaid });

        return null; // Success
    }
}
