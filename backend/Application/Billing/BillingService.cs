using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Billing;

/// <summary>
/// Authoritative billing service for SharannOS.
/// Manages payment recording, refund processing, and synchronizes with the persistent Folio ledger.
/// Fully backward-compatible with Phase 1 method signatures and tests.
/// </summary>
public class BillingService(
    ApplicationDbContext db,
    TaxService? taxService = null,
    HotelAuditService? auditService = null,
    INightAuditService? nightAuditService = null,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null)
{
    private readonly TaxService _taxService = taxService ?? new TaxService();

    /// <summary>
    /// Records a payment against a guest stay and active folio.
    /// Compatible with Phase 1 signature.
    /// </summary>
    public async Task<string?> RecordAsync(int stayId, decimal amount, string method, string? reference, string actor)
    {
        return await RecordPaymentAsync(stayId, amount, method, reference, actor, null);
    }

    /// <summary>
    /// Records a payment against a stay and folio with full idempotency support.
    /// </summary>
    public async Task<string?> RecordPaymentAsync(
        int stayId,
        decimal amount,
        string method,
        string? reference,
        string actor,
        string? idempotencyKey = null)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount || !PaymentMethod.IsValid(method))
            return "Enter a positive amount with up to two decimal places and a valid payment method.";

        if (method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(reference))
            return "Enter the transaction reference from the settled payment.";

        if ((reference?.Length ?? 0) > 150)
            return "The transaction reference is too long.";

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

        var stay = await db.CheckIns.FindAsync(stayId);
        if (stay == null)
            return "Stay not found.";

        // Idempotency: duplicate submission prevention
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await db.StayPayments.FirstOrDefaultAsync(p =>
                p.CheckInId == stayId && p.IdempotencyKey == idempotencyKey);

            if (existing != null)
            {
                await transaction.CommitAsync();
                return null; // Idempotent success (already recorded)
            }
        }
        else if (method != PaymentMethod.Cash && !string.IsNullOrWhiteSpace(reference))
        {
            // Duplicate reference check for non-cash payments on the same stay
            var cleanRef = reference.Trim();
            var existingByRef = await db.StayPayments.FirstOrDefaultAsync(p =>
                p.CheckInId == stayId && p.Method == method && p.Reference == cleanRef &&
                p.Status != PaymentStatus.Voided && p.Status != PaymentStatus.Refunded);

            if (existingByRef != null)
            {
                await transaction.CommitAsync();
                return null; // Idempotent success (duplicate payment callback)
            }
        }

        // Check against stay balance
        var payments = await db.StayPayments
            .Where(p => p.CheckInId == stayId && p.Status != PaymentStatus.Voided)
            .ToListAsync();

        var settledPaid = payments.Sum(p => p.Amount);

        // Find or create active persistent Folio
        var folio = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.CheckInId == stayId && f.Status == FolioStatus.Open);
        decimal effectiveTotal;

        if (folio != null && folio.Items.Count > 0)
        {
            effectiveTotal = folio.GrandTotal;
        }
        else
        {
            effectiveTotal = stay.TotalAmount;
        }

        var balance = effectiveTotal - stay.AdvancePaid - settledPaid;
        if (amount > balance && balance > 0)
            return "The amount exceeds the current balance. Refresh the folio.";

        if (balance <= 0 && settledPaid > 0)
            return "The amount exceeds the current balance. Refresh the folio.";

        DateTime settlementDate;
        if (nightAuditService != null)
        {
            var bd = await nightAuditService.GetCurrentBusinessDateAsync();
            settlementDate = bd.CurrentBusinessDate.Date.Add(DateTime.UtcNow.TimeOfDay);
        }
        else
        {
            settlementDate = DateTime.UtcNow;
        }

        var payment = new StayPayment
        {
            CheckInId = stayId,
            FolioId = folio?.Id,
            Amount = amount,
            Method = method,
            Reference = reference?.Trim() ?? "",
            Status = PaymentStatus.Settled,
            IdempotencyKey = idempotencyKey,
            RecordedBy = actor,
            CreatedAt = DateTime.UtcNow,
            SettledAt = settlementDate
        };

        db.StayPayments.Add(payment);

        if (folio != null)
        {
            folio.ConcurrencyToken = Guid.NewGuid().ToString("N");
        }

        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();

            // Check if concurrent insertion created the payment with matching idempotency key or reference
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var existing = await db.StayPayments.AsNoTracking().FirstOrDefaultAsync(p =>
                    p.CheckInId == stayId && p.IdempotencyKey == idempotencyKey);
                if (existing != null)
                    return null; // Idempotent success
            }

            if (method != PaymentMethod.Cash && !string.IsNullOrWhiteSpace(reference))
            {
                var cleanRef = reference.Trim();
                var existingByRef = await db.StayPayments.AsNoTracking().FirstOrDefaultAsync(p =>
                    p.CheckInId == stayId && p.Method == method && p.Reference == cleanRef &&
                    p.Status != PaymentStatus.Voided && p.Status != PaymentStatus.Refunded);
                if (existingByRef != null)
                    return null; // Idempotent success
            }

            throw;
        }

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(StayPayment),
                payment.Id.ToString(),
                HotelAuditActions.PaymentRecorded,
                actor,
                new { StayId = stayId, FolioId = folio?.Id, Amount = amount, Method = method, Reference = reference });
        }

        // Central Automation Engine event publishing (Isolated from payment transaction outcome)
        if (automationEngine != null)
        {
            try
            {
                await automationEngine.PublishAsync(
                    Dotnetdashboard.Domain.Automation.AutomationEventTypes.PaymentReceived,
                    nameof(StayPayment),
                    payment.Id.ToString(),
                    new
                    {
                        GuestName = stay.GuestName,
                        Email = stay.Email,
                        MobileNo = stay.MobileNo,
                        RoomNumber = stay.RoomId.ToString(),
                        PaymentAmount = $"₹{amount:N2}",
                        ReceiptNumber = $"RCP-{payment.Id:D6}",
                        PaymentMethod = method,
                        PaymentReference = reference ?? ""
                    },
                    stay.PropertyId,
                    actor);
            }
            catch
            {
                // Automation failures must not invalidate an authoritative payment.
            }
        }

        return null;
    }

    /// <summary>
    /// Issues a commercial refund or reversal against an existing settled payment.
    /// Preserves original record and appends an auditable refund entry.
    /// </summary>
    public async Task<string?> RefundPaymentAsync(int paymentId, decimal refundAmount, string reason, string actor)
    {
        if (refundAmount <= 0 || decimal.Round(refundAmount, 2) != refundAmount)
            return "Enter a valid positive refund amount.";

        if (string.IsNullOrWhiteSpace(reason))
            return "A reason is mandatory to issue a payment refund.";

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

        var originalPayment = await db.StayPayments.FindAsync(paymentId);
        if (originalPayment == null)
            return $"Payment #{paymentId} not found.";

        if (originalPayment.Status != PaymentStatus.Settled)
            return $"Cannot refund a payment with status '{originalPayment.Status}'.";

        if (refundAmount > originalPayment.Amount)
            return $"Refund amount ({refundAmount:F2}) cannot exceed original payment amount ({originalPayment.Amount:F2}).";

        // Create an auditable reversal / refund entry with negative amount
        var refundEntry = new StayPayment
        {
            CheckInId = originalPayment.CheckInId,
            FolioId = originalPayment.FolioId,
            Amount = -refundAmount,
            Method = originalPayment.Method,
            Reference = $"Refund for Payment #{paymentId}: {reason.Trim()}",
            Status = PaymentStatus.Refunded,
            Notes = reason.Trim(),
            RecordedBy = actor,
            CreatedAt = DateTime.UtcNow,
            SettledAt = DateTime.UtcNow
        };

        db.StayPayments.Add(refundEntry);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(StayPayment),
                refundEntry.Id.ToString(),
                HotelAuditActions.PaymentRefunded,
                actor,
                new { OriginalPaymentId = paymentId, RefundAmount = refundAmount, Reason = reason });
        }

        return null;
    }

    /// <summary>
    /// Departs a guest stay and closes the stay. Preserved for backward compatibility with Phase 1.
    /// </summary>
    public async Task<string?> DepartAsync(int stayId, string actor)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var stay = await db.CheckIns.FindAsync(stayId);
        if (stay == null || await db.StayDepartures.AnyAsync(d => d.CheckInId == stayId))
            return "Stay not found or already checked out.";

        var paid = await db.StayPayments.Where(p => p.CheckInId == stayId && p.Status != PaymentStatus.Voided).ToListAsync();
        if (stay.TotalAmount - stay.AdvancePaid - paid.Sum(p => p.Amount) > 0)
            return "Settle the outstanding stay balance before check-out.";

        if (await db.FoodOrders.AnyAsync(o => o.RoomId == stay.RoomId && o.CreatedAt >= stay.CheckInDate && o.PaymentStatus != "Paid" && o.Status != "Cancelled"))
            return "Settle this room's dining orders before check-out.";

        db.StayDepartures.Add(new StayDeparture { CheckInId = stayId, RecordedBy = actor });

        var room = await db.RoomOperations.FindAsync(stay.RoomId);
        if (room == null)
        {
            room = new RoomOperation { RoomId = stay.RoomId };
            db.RoomOperations.Add(room);
        }
        room.CleaningStatus = CleaningStatus.Dirty;
        room.UpdatedAt = DateTime.UtcNow;
        room.UpdatedBy = actor;

        // Close persistent folio if exists
        var folio = await db.Folios.FirstOrDefaultAsync(f => f.CheckInId == stayId && f.Status == FolioStatus.Open);
        if (folio != null)
        {
            folio.Status = FolioStatus.Closed;
            folio.ClosedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return null;
    }

    /// <summary>
    /// Authoritative folio calculator and reader.
    /// Reads from persistent Folio ledger if exists; backfills transparently for legacy stays.
    /// </summary>
    public async Task<FolioViewModel?> FolioAsync(int stayId)
    {
        var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stayId);
        if (stay == null) return null;

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == stay.RoomId);
        var departure = await db.StayDepartures.AsNoTracking().FirstOrDefaultAsync(d => d.CheckInId == stayId);
        var payments = await db.StayPayments.AsNoTracking().Where(p => p.CheckInId == stayId).ToListAsync();
        var foodOrders = await db.FoodOrders.AsNoTracking()
            .Where(o => o.RoomId == stay.RoomId && o.CreatedAt >= stay.CheckInDate && o.Status != "Cancelled")
            .ToListAsync();

        var nights = Math.Max(1, (stay.CheckOutDate.Date - stay.CheckInDate.Date).Days);
        var extraAdults = room != null ? Math.Max(0, stay.Adults - (room.Adult ?? 0)) : 0;
        var extraGuestCharge = (extraAdults > 0 && room != null && (room.ExtraAdult ?? 0) > 0) ? extraAdults * (decimal)(room.ExtraAdult ?? 0) * nights : 0m;
        var roomCharge = stay.TotalAmount > 0 ? stay.TotalAmount : ((room?.Price ?? 0) * nights);

        // Check if a persistent Folio with items exists
        var persistentFolio = await db.Folios
            .Include(f => f.Items)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.CheckInId == stayId);

        decimal foodTotal;
        decimal additionalCharges = 0m;

        if (persistentFolio != null && persistentFolio.Items.Count > 0)
        {
            // Read itemized charges from persistent ledger
            var roomItems = persistentFolio.Items.Where(i => !i.IsVoided && i.Type == FolioItemType.RoomCharge).ToList();
            var extraItems = persistentFolio.Items.Where(i => !i.IsVoided && i.Type == FolioItemType.ExtraGuest).ToList();
            var foodItems = persistentFolio.Items.Where(i => !i.IsVoided && (i.Type == FolioItemType.Food || i.Type == FolioItemType.RoomService)).ToList();
            var otherItems = persistentFolio.Items.Where(i => !i.IsVoided && i.Type != FolioItemType.RoomCharge && i.Type != FolioItemType.ExtraGuest && i.Type != FolioItemType.Food && i.Type != FolioItemType.RoomService && i.Type != FolioItemType.Tax).ToList();

            if (roomItems.Count > 0)
            {
                roomCharge = roomItems.Sum(i => i.Quantity * i.UnitPrice);
            }
            if (extraItems.Count > 0)
            {
                extraGuestCharge = extraItems.Sum(i => i.NetAmount);
            }

            // Food charges: combine ledger posted food items + any direct unposted room orders
            var ledgerFoodTotal = foodItems.Sum(i => i.NetAmount);
            var unpostedOrdersTotal = foodOrders
                .Where(o => !foodItems.Any(fi => fi.SourceType == "FoodOrder" && fi.SourceId == o.Id.ToString()))
                .Sum(o => o.TotalAmount);

            foodTotal = ledgerFoodTotal + unpostedOrdersTotal;
            additionalCharges = otherItems.Sum(i => i.NetAmount);
        }
        else
        {
            foodTotal = foodOrders.Sum(o => o.TotalAmount);
        }

        return new FolioViewModel
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName ?? "",
            MobileNo = stay.MobileNo ?? "",
            Email = stay.Email ?? "",
            RoomName = room?.Name ?? $"Room #{stay.RoomId}",
            ArrivalDate = stay.CheckInDate,
            DepartureDate = stay.CheckOutDate,
            IsCheckedOut = departure != null,
            CheckedOutAt = departure?.DepartedAt,
            RoomCharge = roomCharge,
            ExtraGuestCharges = extraGuestCharge,
            AdditionalCharges = additionalCharges,
            FoodCharges = foodTotal,
            TaxRate = 0,
            AdvancePaid = stay.AdvancePaid,
            Payments = payments,
            FoodOrders = foodOrders
        };
    }
}
