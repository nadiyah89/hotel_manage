using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Billing;

/// <summary>
/// Result of attempting to post an external departmental charge (e.g. F&B room service) to a guest folio.
/// </summary>
public sealed record FolioPostingResult(
    bool Success,
    string? ErrorMessage,
    int? FolioId,
    int? FolioItemId,
    decimal AmountCharged,
    bool AlreadyPosted = false);

/// <summary>
/// Authoritative application service connecting POS / F&B / Room Service to the persistent Folio ledger.
/// Enforces idempotent posting so repeated order submissions or retries never result in duplicate charges.
/// </summary>
public class FolioPostingService(
    ApplicationDbContext db,
    FolioLedgerService folioLedger,
    HotelAuditService auditService,
    ILogger<FolioPostingService> logger)
{
    /// <summary>
    /// Posts a room service food order directly to the active guest folio for the room.
    /// Idempotent: If the food order is already posted, returns the existing posting without re-charging.
    /// </summary>
    public async Task<FolioPostingResult> PostFoodOrderToFolioAsync(
        int foodOrderId,
        string actor,
        string? customIdempotencyKey = null,
        int? propertyId = null)
    {
        // 1. Validate Order
        var order = await db.FoodOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == foodOrderId);

        if (order == null)
            return new FolioPostingResult(false, $"Food order #{foodOrderId} not found.", null, null, 0);

        if (propertyId.HasValue && order.PropertyId != propertyId.Value)
            return new FolioPostingResult(false, $"Food order #{foodOrderId} not found.", null, null, 0);

        if (order.Status == "Cancelled")
            return new FolioPostingResult(false, $"Cannot post cancelled food order #{foodOrderId} to room folio.", null, null, 0);

        if (!order.RoomId.HasValue || order.RoomId.Value <= 0)
            return new FolioPostingResult(false, $"Food order #{foodOrderId} is not assigned to a room.", null, null, 0);

        var roomId = order.RoomId.Value;

        // 2. Validate Room & Active Stay
        var activeStay = await db.CheckIns
            .Where(s => s.RoomId == roomId &&
                        s.PropertyId == order.PropertyId &&
                        !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .OrderByDescending(s => s.CheckInDate)
            .FirstOrDefaultAsync();

        if (activeStay == null)
            return new FolioPostingResult(false, $"No active resident stay found for Room #{roomId}. Cannot charge to room.", null, null, 0);

        // 3. Find or create active Folio
        var folio = await folioLedger.GetOrCreateFolioForStayAsync(activeStay.Id, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio for Room #{roomId} is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        // 4. Idempotency Check: prevent duplicate charges for this specific food order
        var idempotencyKey = customIdempotencyKey ?? $"food-order-{foodOrderId}";
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "FoodOrder" && i.SourceId == foodOrderId.ToString())));

        if (existingPosting != null)
        {
            logger.LogInformation("[SharannOS Idempotency] Food order #{OrderId} already posted to Folio #{FolioId} (FolioItem #{ItemId}).",
                foodOrderId, folio.Id, existingPosting.Id);

            return new FolioPostingResult(
                Success: true,
                ErrorMessage: null,
                FolioId: folio.Id,
                FolioItemId: existingPosting.Id,
                AmountCharged: existingPosting.NetAmount,
                AlreadyPosted: true);
        }

        // 5. Post to Folio
        var description = $"Room Service - Order #{foodOrderId}" +
                          (order.Items.Count > 0 ? $" ({string.Join(", ", order.Items.Take(3).Select(i => $"{i.Quantity}x {i.ItemName}"))}{(order.Items.Count > 3 ? "..." : "")})" : "");

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.RoomService,
                description: description,
                quantity: 1,
                unitPrice: order.SubTotal,
                taxAmount: order.ServiceCharge, // service charge / tax included in order
                discountAmount: 0m,
                actor: actor,
                sourceType: "FoodOrder",
                sourceId: foodOrderId.ToString(),
                idempotencyKey: idempotencyKey);

            // 6. Update FoodOrder state to indicate billed to room folio
            order.PaymentMethod = "Room Folio";
            order.PaymentStatus = "BilledToRoom";
            order.PaymentReference = $"Folio #{folio.Id} Item #{folioItem.Id}";
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(FoodOrder),
                foodOrderId.ToString(),
                HotelAuditActions.FoodOrderChargedToRoom,
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount, RoomId = roomId });

            return new FolioPostingResult(
                Success: true,
                ErrorMessage: null,
                FolioId: folio.Id,
                FolioItemId: folioItem.Id,
                AmountCharged: folioItem.NetAmount,
                AlreadyPosted: false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Database unique constraint prevented duplicate charge for FoodOrder #{OrderId}.", foodOrderId);

            // Reload existing charge from DB
            var existingItem = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided &&
                (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "FoodOrder" && i.SourceId == foodOrderId.ToString())));

            if (existingItem != null)
            {
                return new FolioPostingResult(
                    Success: true,
                    ErrorMessage: null,
                    FolioId: folio.Id,
                    FolioItemId: existingItem.Id,
                    AmountCharged: existingItem.NetAmount,
                    AlreadyPosted: true);
            }

            throw;
        }
    }

    /// <summary>
    /// Posts an operational Laundry order to the stay's active folio idempotently.
    /// </summary>
    public async Task<FolioPostingResult> PostLaundryOrderToFolioAsync(
        int laundryOrderId,
        string actor,
        string? customIdempotencyKey = null)
    {
        var order = await db.LaundryOrders.FindAsync(laundryOrderId);
        if (order == null)
            return new FolioPostingResult(false, $"Laundry order #{laundryOrderId} not found.", null, null, 0);

        if (!order.CheckInId.HasValue || order.CheckInId.Value <= 0)
            return new FolioPostingResult(false, $"Laundry order #{laundryOrderId} has no linked stay.", null, null, 0);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(order.CheckInId.Value, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        var idempotencyKey = customIdempotencyKey ?? $"laundry-order-{laundryOrderId}";
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "LaundryOrder" && i.SourceId == laundryOrderId.ToString())));

        if (existingPosting != null)
        {
            return new FolioPostingResult(true, null, folio.Id, existingPosting.Id, existingPosting.NetAmount, true);
        }

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.Laundry,
                description: $"Laundry Service ({order.ServiceType}) - {order.ItemCount} item(s)",
                quantity: order.ItemCount,
                unitPrice: order.ItemCount > 0 ? Math.Round(order.Amount / order.ItemCount, 2) : order.Amount,
                taxAmount: order.TaxAmount,
                discountAmount: 0m,
                actor: actor,
                sourceType: "LaundryOrder",
                sourceId: laundryOrderId.ToString(),
                idempotencyKey: idempotencyKey);

            order.IsBilledToFolio = true;
            order.FolioItemId = folioItem.Id;
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(LaundryOrder),
                laundryOrderId.ToString(),
                "ChargedToFolio",
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });

            return new FolioPostingResult(true, null, folio.Id, folioItem.Id, folioItem.NetAmount, false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Duplicate laundry charge prevented for Order #{OrderId}.", laundryOrderId);
            var existing = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "LaundryOrder" && i.SourceId == laundryOrderId.ToString())));

            if (existing != null)
                return new FolioPostingResult(true, null, folio.Id, existing.Id, existing.NetAmount, true);
            throw;
        }
    }

    /// <summary>
    /// Posts a Minibar consumption charge to the stay's active folio idempotently.
    /// </summary>
    public async Task<FolioPostingResult> PostMinibarConsumptionToFolioAsync(
        int minibarConsumptionId,
        string actor,
        string? customIdempotencyKey = null)
    {
        var consumption = await db.MinibarConsumptions.FindAsync(minibarConsumptionId);
        if (consumption == null)
            return new FolioPostingResult(false, $"Minibar consumption #{minibarConsumptionId} not found.", null, null, 0);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(consumption.CheckInId, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        var idempotencyKey = customIdempotencyKey ?? (!string.IsNullOrWhiteSpace(consumption.IdempotencyKey) ? consumption.IdempotencyKey : $"minibar-{minibarConsumptionId}");
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "Minibar" && i.SourceId == minibarConsumptionId.ToString())));

        if (existingPosting != null)
        {
            return new FolioPostingResult(true, null, folio.Id, existingPosting.Id, existingPosting.NetAmount, true);
        }

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.MiniBar,
                description: $"Minibar: {consumption.Quantity}x {consumption.ItemName}",
                quantity: consumption.Quantity,
                unitPrice: consumption.UnitPrice,
                taxAmount: consumption.TaxAmount,
                discountAmount: 0m,
                actor: actor,
                sourceType: "Minibar",
                sourceId: minibarConsumptionId.ToString(),
                idempotencyKey: idempotencyKey);

            consumption.FolioItemId = folioItem.Id;
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(MinibarConsumption),
                minibarConsumptionId.ToString(),
                "ChargedToFolio",
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });

            return new FolioPostingResult(true, null, folio.Id, folioItem.Id, folioItem.NetAmount, false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Duplicate minibar charge prevented for Consumption #{Id}.", minibarConsumptionId);
            var existing = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "Minibar" && i.SourceId == minibarConsumptionId.ToString())));

            if (existing != null)
                return new FolioPostingResult(true, null, folio.Id, existing.Id, existing.NetAmount, true);
            throw;
        }
    }

    public async Task<FolioPostingResult> PostSpaBookingToFolioAsync(int spaBookingId, string actor = "Staff", string? customIdempotencyKey = null, int? propertyId = null)
    {
        var booking = await db.SpaBookings.FirstOrDefaultAsync(b =>
            b.Id == spaBookingId &&
            (!propertyId.HasValue || b.PropertyId == propertyId.Value));
        if (booking == null)
            return new FolioPostingResult(false, $"Spa booking #{spaBookingId} not found.", null, null, 0);

        if (!booking.CheckInId.HasValue || booking.CheckInId.Value <= 0)
            return new FolioPostingResult(false, $"Spa booking #{spaBookingId} has no associated stay to bill.", null, null, 0);

        var stayAllowed = await db.CheckIns.AnyAsync(c => c.Id == booking.CheckInId.Value && c.PropertyId == booking.PropertyId);
        if (!stayAllowed)
            return new FolioPostingResult(false, $"Spa booking #{spaBookingId} has no active stay in this property.", null, null, 0);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(booking.CheckInId.Value, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        var idempotencyKey = customIdempotencyKey ?? (!string.IsNullOrWhiteSpace(booking.IdempotencyKey) ? booking.IdempotencyKey : $"spa-{spaBookingId}");
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "Spa" && i.SourceId == spaBookingId.ToString())));

        if (existingPosting != null)
        {
            booking.IsBilledToFolio = true;
            booking.FolioItemId = existingPosting.Id;
            await db.SaveChangesAsync();
            return new FolioPostingResult(true, null, folio.Id, existingPosting.Id, existingPosting.NetAmount, true);
        }

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.Spa,
                description: $"Spa: {booking.ServiceName} ({booking.TherapistName})",
                quantity: 1,
                unitPrice: booking.Price,
                taxAmount: booking.TaxAmount,
                discountAmount: 0m,
                actor: actor,
                sourceType: "Spa",
                sourceId: spaBookingId.ToString(),
                idempotencyKey: idempotencyKey);

            booking.IsBilledToFolio = true;
            booking.FolioItemId = folioItem.Id;
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(Dotnetdashboard.Domain.Wellness.SpaBooking),
                spaBookingId.ToString(),
                "ChargedToFolio",
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });

            return new FolioPostingResult(true, null, folio.Id, folioItem.Id, folioItem.NetAmount, false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Duplicate Spa charge prevented for Booking #{Id}.", spaBookingId);
            var existing = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "Spa" && i.SourceId == spaBookingId.ToString())));

            if (existing != null)
                return new FolioPostingResult(true, null, folio.Id, existing.Id, existing.NetAmount, true);
            throw;
        }
    }

    public async Task<FolioPostingResult> PostSalonBookingToFolioAsync(int salonBookingId, string actor = "Staff", string? customIdempotencyKey = null, int? propertyId = null)
    {
        var booking = await db.SalonBookings.FirstOrDefaultAsync(b =>
            b.Id == salonBookingId &&
            (!propertyId.HasValue || b.PropertyId == propertyId.Value));
        if (booking == null)
            return new FolioPostingResult(false, $"Salon booking #{salonBookingId} not found.", null, null, 0);

        if (!booking.CheckInId.HasValue || booking.CheckInId.Value <= 0)
            return new FolioPostingResult(false, $"Salon booking #{salonBookingId} has no associated stay to bill.", null, null, 0);

        var stayAllowed = await db.CheckIns.AnyAsync(c => c.Id == booking.CheckInId.Value && c.PropertyId == booking.PropertyId);
        if (!stayAllowed)
            return new FolioPostingResult(false, $"Salon booking #{salonBookingId} has no active stay in this property.", null, null, 0);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(booking.CheckInId.Value, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        var idempotencyKey = customIdempotencyKey ?? (!string.IsNullOrWhiteSpace(booking.IdempotencyKey) ? booking.IdempotencyKey : $"salon-{salonBookingId}");
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "Salon" && i.SourceId == salonBookingId.ToString())));

        if (existingPosting != null)
        {
            booking.IsBilledToFolio = true;
            booking.FolioItemId = existingPosting.Id;
            await db.SaveChangesAsync();
            return new FolioPostingResult(true, null, folio.Id, existingPosting.Id, existingPosting.NetAmount, true);
        }

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.Salon,
                description: $"Salon: {booking.ServiceName} ({booking.StylistName})",
                quantity: 1,
                unitPrice: booking.Price,
                taxAmount: booking.TaxAmount,
                discountAmount: 0m,
                actor: actor,
                sourceType: "Salon",
                sourceId: salonBookingId.ToString(),
                idempotencyKey: idempotencyKey);

            booking.IsBilledToFolio = true;
            booking.FolioItemId = folioItem.Id;
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(Dotnetdashboard.Domain.Wellness.SalonBooking),
                salonBookingId.ToString(),
                "ChargedToFolio",
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });

            return new FolioPostingResult(true, null, folio.Id, folioItem.Id, folioItem.NetAmount, false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Duplicate Salon charge prevented for Booking #{Id}.", salonBookingId);
            var existing = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "Salon" && i.SourceId == salonBookingId.ToString())));

            if (existing != null)
                return new FolioPostingResult(true, null, folio.Id, existing.Id, existing.NetAmount, true);
            throw;
        }
    }

    public async Task<FolioPostingResult> PostValetFeeToFolioAsync(int valetRecordId, string actor = "Staff", string? customIdempotencyKey = null)
    {
        var record = await db.ValetParkingRecords.FindAsync(valetRecordId);
        if (record == null)
            return new FolioPostingResult(false, $"Valet record #{valetRecordId} not found.", null, null, 0);

        if (!record.CheckInId.HasValue || record.CheckInId.Value <= 0)
            return new FolioPostingResult(false, $"Valet record #{valetRecordId} has no associated stay to bill.", null, null, 0);

        if (record.FeeAmount <= 0)
            return new FolioPostingResult(true, "Complimentary valet parking. No charge applied.", null, null, 0);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(record.CheckInId.Value, actor);
        if (folio.Status != FolioStatus.Open)
            return new FolioPostingResult(false, $"Guest folio is {folio.Status} and cannot accept new charges.", folio.Id, null, 0);

        if (folio.BookingId.HasValue)
        {
            var valetAddOnIds = await db.BookingEnhancementSnapshots.AsNoTracking()
                .Where(s => s.GuestBookingId == folio.BookingId.Value && s.Code == "VALET_PARKING" &&
                    s.IsGuaranteed && s.PropertyBookingEnhancementId.HasValue)
                .Select(s => s.PropertyBookingEnhancementId!.Value)
                .ToListAsync();
            var prepaidSources = valetAddOnIds
                .Select(id => $"{folio.BookingId.Value}:{id}")
                .ToList();
            var prepaidItem = await db.FolioItems.FirstOrDefaultAsync(i =>
                i.FolioId == folio.Id && !i.IsVoided && i.SourceType == "BookingEnhancement" &&
                prepaidSources.Contains(i.SourceId));
            if (prepaidItem != null)
            {
                record.FeeAmount = 0;
                record.IsBilledToFolio = true;
                record.FolioItemId = prepaidItem.Id;
                await db.SaveChangesAsync();
                return new FolioPostingResult(true, "Valet is included in the prepaid booking.",
                    folio.Id, prepaidItem.Id, 0, true);
            }
        }

        var idempotencyKey = customIdempotencyKey ?? (!string.IsNullOrWhiteSpace(record.IdempotencyKey) ? record.IdempotencyKey : $"valet-{valetRecordId}");
        var existingPosting = await db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided &&
            (i.IdempotencyKey == idempotencyKey ||
             (i.FolioId == folio.Id && i.SourceType == "Valet" && i.SourceId == valetRecordId.ToString())));

        if (existingPosting != null)
        {
            record.IsBilledToFolio = true;
            record.FolioItemId = existingPosting.Id;
            await db.SaveChangesAsync();
            return new FolioPostingResult(true, null, folio.Id, existingPosting.Id, existingPosting.NetAmount, true);
        }

        try
        {
            var folioItem = await folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.Valet,
                description: $"Valet Parking: {record.VehicleNumber} ({record.TicketNumber})",
                quantity: 1,
                unitPrice: record.FeeAmount,
                taxAmount: 0m,
                discountAmount: 0m,
                actor: actor,
                sourceType: "Valet",
                sourceId: valetRecordId.ToString(),
                idempotencyKey: idempotencyKey);

            record.IsBilledToFolio = true;
            record.FolioItemId = folioItem.Id;
            await db.SaveChangesAsync();

            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                valetRecordId.ToString(),
                "ChargedToFolio",
                actor,
                new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });

            return new FolioPostingResult(true, null, folio.Id, folioItem.Id, folioItem.NetAmount, false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "[SharannOS Idempotency] Duplicate Valet charge prevented for Record #{Id}.", valetRecordId);
            var existing = await db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                 (i.FolioId == folio.Id && i.SourceType == "Valet" && i.SourceId == valetRecordId.ToString())));

            if (existing != null)
                return new FolioPostingResult(true, null, folio.Id, existing.Id, existing.NetAmount, true);
            throw;
        }
    }
}
