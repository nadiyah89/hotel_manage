using System.Data;
using System.Text.Json;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.EntityFrameworkCore;
using Dotnetdashboard.Application.Availability;

namespace Dotnetdashboard.Application.Reservations;

public sealed class ReservationAmendmentRequestService(
    ApplicationDbContext db,
    ReservationAmendmentQuoteService quotes,
    HotelAuditService audit,
    ReservationRefundService? refunds = null,
    RoomAvailabilityService? availability = null,
    CashfreePaymentService? gateway = null)
{
    public bool RefundsAvailable => refunds?.IsAvailable == true;
    public bool TopUpsAvailable => gateway?.IsConfigured == true;

    internal static Task<bool> HasUnresolvedRefundAsync(
        ApplicationDbContext db, int propertyId, int bookingId) =>
        db.ReservationAmendmentRequests.AsNoTracking().AnyAsync(r =>
            r.PropertyId == propertyId && r.BookingId == bookingId &&
            (r.Status == ReservationAmendmentRequest.RefundPending ||
             r.Status == ReservationAmendmentRequest.RefundReviewRequired ||
             r.Status == ReservationAmendmentRequest.TopUpPending ||
             r.Status == ReservationAmendmentRequest.TopUpReviewRequired));
    public async Task<string?> GetReviewWarningAsync(ReservationAmendmentRequest request,
        bool duringSettlement = false)
    {
        if (request.Status != ReservationAmendmentRequest.PendingFinance && !duringSettlement)
            return "This request is no longer pending.";
        BookingQuoteSnapshot? proposed;
        try { proposed = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.ProposedQuoteJson); }
        catch (JsonException) { proposed = null; }
        if (proposed == null || proposed.PropertyId != request.PropertyId ||
            proposed.GrandTotal != request.ProposedTotal)
            return "The saved proposal needs manual review.";

        var original = await db.InventoryHolds.AsNoTracking()
            .Where(h => h.GuestBookingId == request.BookingId &&
                h.PropertyId == request.PropertyId && h.Status == InventoryHold.Consumed)
            .OrderByDescending(h => h.CreatedAtUtc)
            .Select(h => h.QuoteSnapshotJson).FirstOrDefaultAsync();
        if (original != request.OriginalQuoteJson)
            return "The accepted booking quote changed since this request was sent.";

        var capture = await db.ReservationPaymentCaptures.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.CaptureId &&
                c.GuestBookingId == request.BookingId);
        var intent = capture == null ? null : await db.ReservationPaymentIntents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == capture.PaymentIntentId &&
                i.PropertyId == request.PropertyId && i.GuestBookingId == request.BookingId);
        var netPaid = capture == null ? null : await ReservationRefundService.GetNetSettledAmountAsync(
            db, capture, request.PropertyId);
        if (capture == null || intent == null ||
            capture.Status != ReservationPaymentCapture.Applied ||
            netPaid != request.OriginalTotal || capture.Currency != "INR" ||
            intent.Status != ReservationPaymentIntent.Paid)
            return "The original payment needs Finance review before this change.";

        var (current, error) = await quotes.PreviewAsync(request.PropertyId, request.BookingId,
            proposed.CheckInDate, proposed.CheckOutDate, proposed.RoomCategoryId,
            proposed.Adults, proposed.Children);
        if (current == null)
            return error ?? "The proposal can no longer be quoted.";
        if (current.CurrentTotal != request.OriginalTotal ||
            JsonSerializer.Serialize(current.Proposed) != request.ProposedQuoteJson)
            return "The price or booking details changed. Calculate a fresh quote.";
        return null;
    }

    internal static async Task SupersedePendingAsync(
        ApplicationDbContext db, int propertyId, int bookingId, string reason, string actor)
    {
        var pending = await db.ReservationAmendmentRequests.Where(r =>
            r.PropertyId == propertyId && r.BookingId == bookingId &&
            r.Status == ReservationAmendmentRequest.PendingFinance).ToListAsync();
        foreach (var request in pending)
        {
            request.Status = ReservationAmendmentRequest.Superseded;
            request.ReviewNote = reason;
            request.ReviewedBy = actor;
            request.ReviewedAtUtc = DateTime.UtcNow;
        }
    }

    public async Task<(ReservationAmendmentRequest? Request, string? Error)> CreateAsync(
        int propertyId, int bookingId, DateTime checkIn, DateTime checkOut,
        int categoryId, int adults, int children, decimal expectedTotal, string actor)
    {
        if (string.IsNullOrWhiteSpace(actor)) return (null, "A staff account is required.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var (quote, error) = await quotes.PreviewAsync(propertyId, bookingId,
            checkIn, checkOut, categoryId, adults, children);
        if (quote == null) return (null, error);
        if (quote.Proposed.GrandTotal != expectedTotal)
            return (null, "The price changed. Calculate again before sending it to Finance.");
        var booking = await db.GuestBookings.AsNoTracking().FirstAsync(b =>
            b.Id == bookingId && b.PropertyId == propertyId);
        if (await HasUnresolvedRefundAsync(db, propertyId, bookingId))
            return (null, "Finance must finish the existing refund before another change can be requested.");
        if (booking.CheckInDate.Date == quote.Proposed.CheckInDate &&
            booking.CheckOutDate.Date == quote.Proposed.CheckOutDate &&
            booking.RoomCategoryId == categoryId && booking.Adults == adults &&
            booking.Children == children)
            return (null, "Choose a change before sending it to Finance.");

        var original = await db.InventoryHolds.AsNoTracking()
            .Where(h => h.GuestBookingId == bookingId && h.PropertyId == propertyId &&
                h.Status == InventoryHold.Consumed && h.QuoteSnapshotJson != "")
            .OrderByDescending(h => h.CreatedAtUtc)
            .Select(h => h.QuoteSnapshotJson).FirstOrDefaultAsync();
        var capture = await (from payment in db.ReservationPaymentCaptures.AsNoTracking()
                             join intent in db.ReservationPaymentIntents.AsNoTracking()
                                 on payment.PaymentIntentId equals intent.Id
                             where payment.GuestBookingId == bookingId &&
                                   payment.Status == ReservationPaymentCapture.Applied &&
                                   intent.GuestBookingId == bookingId && intent.PropertyId == propertyId &&
                                   intent.Status == ReservationPaymentIntent.Paid
                             select payment).FirstOrDefaultAsync();
        var netPaid = capture == null ? null : await ReservationRefundService.GetNetSettledAmountAsync(
            db, capture, propertyId);
        if (original == null || capture == null ||
            netPaid != quote.CurrentTotal || capture.Currency != "INR")
            return (null, "A verified prepaid capture and accepted quote are required.");

        var proposedJson = JsonSerializer.Serialize(quote.Proposed);
        var existing = await db.ReservationAmendmentRequests.FirstOrDefaultAsync(r =>
            r.PropertyId == propertyId && r.BookingId == bookingId &&
            r.Status == ReservationAmendmentRequest.PendingFinance);
        if (existing != null)
            return existing.OriginalQuoteJson == original && existing.ProposedQuoteJson == proposedJson &&
                   existing.CaptureId == capture.Id
                ? (existing, null)
                : (null, "This reservation already has an amendment awaiting Finance review.");

        var request = new ReservationAmendmentRequest
        {
            PropertyId = propertyId,
            BookingId = bookingId,
            CaptureId = capture.Id,
            OriginalQuoteJson = original,
            ProposedQuoteJson = proposedJson,
            OriginalTotal = quote.CurrentTotal,
            ProposedTotal = quote.Proposed.GrandTotal,
            RequestedBy = actor.Trim()
        };
        db.ReservationAmendmentRequests.Add(request);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await audit.LogAsync(nameof(ReservationAmendmentRequest), request.Id,
            "AmendmentFinanceReviewRequested", actor,
            new { propertyId, bookingId, request.CaptureId, request.OriginalTotal, request.ProposedTotal });
        return (request, null);
    }

    public async Task<string?> DeclineAsync(string requestId, int propertyId, string reason, string actor)
    {
        reason = reason?.Trim() ?? string.Empty;
        if (reason.Length is < 10 or > 200)
            return "Enter a review reason between 10 and 200 characters.";
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = await db.ReservationAmendmentRequests.FirstOrDefaultAsync(r =>
            r.Id == requestId && r.PropertyId == propertyId);
        if (request == null) return "Amendment request not found for this hotel.";
        if (request.Status != ReservationAmendmentRequest.PendingFinance)
            return "This request has already been reviewed.";
        request.Status = ReservationAmendmentRequest.Declined;
        request.ReviewNote = reason;
        request.ReviewedBy = actor;
        request.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await audit.LogAsync(nameof(ReservationAmendmentRequest), request.Id,
            "AmendmentFinanceReviewDeclined", actor,
            new { request.PropertyId, request.BookingId, Reason = reason });
        return null;
    }

    public async Task<string?> ApplyNoBalanceChangeAsync(string requestId, int propertyId, string actor)
    {
        if (string.IsNullOrWhiteSpace(actor)) return "A Finance staff account is required.";
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = await db.ReservationAmendmentRequests.FirstOrDefaultAsync(r =>
            r.Id == requestId && r.PropertyId == propertyId);
        if (request == null) return "Amendment request not found for this hotel.";
        if (request.Status != ReservationAmendmentRequest.PendingFinance)
            return "This request has already been reviewed.";
        if (request.ProposedTotal != request.OriginalTotal)
            return "Collect or refund the price difference before applying this change.";

        var warning = await GetReviewWarningAsync(request);
        if (warning != null) return warning;
        var proposed = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.ProposedQuoteJson)!;
        if (proposed.Enhancements == null || proposed.Enhancements.Count != 0 ||
            await db.BookingEnhancementSnapshots.AnyAsync(s => s.GuestBookingId == request.BookingId))
            return "Bookings with add-ons need Finance settlement review before amendment.";

        var booking = await db.GuestBookings.FirstAsync(b =>
            b.Id == request.BookingId && b.PropertyId == propertyId);
        var hold = await db.InventoryHolds.FirstAsync(h =>
            h.GuestBookingId == booking.Id && h.PropertyId == propertyId &&
            h.Status == InventoryHold.Consumed && h.QuoteSnapshotJson == request.OriginalQuoteJson);
        ApplySavedQuote(booking, hold, request, proposed);

        request.Status = ReservationAmendmentRequest.Applied;
        request.ReviewedBy = actor.Trim();
        request.ReviewedAtUtc = DateTime.UtcNow;
        request.ReviewNote = "Approved with no payment difference.";
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await audit.LogAsync(nameof(ReservationAmendmentRequest), request.Id,
            "AmendmentAppliedWithoutBalanceChange", actor,
            new { propertyId, request.BookingId, request.OriginalTotal, request.ProposedTotal });
        return null;
    }

    public async Task<(ReservationRefund? Refund, string? Error)> StartRefundAsync(
        string requestId, int propertyId, string actor)
    {
        if (refunds?.IsAvailable != true)
            return (null, "Cashfree refunds are not enabled for this hotel.");
        if (string.IsNullOrWhiteSpace(actor))
            return (null, "A Finance staff account is required.");

        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var request = await db.ReservationAmendmentRequests.FirstOrDefaultAsync(r =>
                r.Id == requestId && r.PropertyId == propertyId);
            if (request == null) return (null, "Amendment request not found for this hotel.");
            if (request.Status != ReservationAmendmentRequest.PendingFinance)
                return (null, "This request is already being settled or has been reviewed.");
            var amount = request.OriginalTotal - request.ProposedTotal;
            if (request.ProposedTotal <= 0 || amount <= 0 || decimal.Round(amount, 2) != amount)
                return (null, "This change does not have an eligible refund amount.");
            var warning = await GetReviewWarningAsync(request);
            if (warning != null) return (null, warning);

            BookingQuoteSnapshot? original;
            BookingQuoteSnapshot? proposed;
            try
            {
                original = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.OriginalQuoteJson);
                proposed = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.ProposedQuoteJson);
            }
            catch (JsonException)
            {
                return (null, "The saved quotes need Finance review.");
            }
            if (original?.Enhancements == null || proposed?.Enhancements == null ||
                original.Enhancements.Count != 0 || proposed.Enhancements.Count != 0 ||
                await db.BookingEnhancementSnapshots.AnyAsync(s => s.GuestBookingId == request.BookingId))
                return (null, "Bookings with add-ons need service handoff review before refunding.");

            var capture = await db.ReservationPaymentCaptures.AsNoTracking()
                .FirstAsync(c => c.Id == request.CaptureId && c.GuestBookingId == request.BookingId);
            var intent = await db.ReservationPaymentIntents.AsNoTracking()
                .FirstAsync(i => i.Id == capture.PaymentIntentId && i.PropertyId == propertyId);
            if (intent.ProviderAccountId != refunds.MerchantAccountId)
                return (null, "The payment belongs to another merchant account.");
            var priorRefunds = await db.ReservationRefunds.AsNoTracking()
                .Where(r => r.CaptureId == capture.Id).ToListAsync();
            if (priorRefunds.Any(r => r.Status != ReservationRefund.Success ||
                r.PropertyId != propertyId || r.Currency != capture.Currency) ||
                priorRefunds.Sum(r => r.Amount) + amount > capture.Amount)
                return (null, "The captured payment has another refund requiring Finance review.");
            if (priorRefunds.Any(r => r.Id == request.Id))
                return (null, "A refund already exists for this change.");

            var refund = new ReservationRefund
            {
                Id = request.Id,
                CaptureId = capture.Id,
                PropertyId = propertyId,
                ProviderOrderId = intent.ProviderOrderId,
                ProviderRefundId = $"RF{request.Id}",
                Amount = amount,
                Currency = capture.Currency,
                Reason = "Approved prepaid reservation change",
                RequestedBy = actor.Trim()
            };
            db.ReservationRefunds.Add(refund);
            request.Status = ReservationAmendmentRequest.RefundPending;
            request.ReviewedBy = actor.Trim();
            request.ReviewNote = "Refund submitted; the reservation is unchanged until Cashfree confirms it.";
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await audit.LogAsync(nameof(ReservationAmendmentRequest), requestId,
            "AmendmentRefundRequested", actor, new { propertyId });
        return await CheckRefundAsync(requestId, propertyId, applyBookingChange: true);
    }

    public async Task<(ReservationRefund? Refund, string? Error)> CheckRefundAsync(
        string requestId, int propertyId, bool applyBookingChange = false)
    {
        if (refunds == null) return (null, "Cashfree refunds are not enabled.");
        var request = await db.ReservationAmendmentRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == requestId && r.PropertyId == propertyId);
        if (request == null || request.Status is not
            (ReservationAmendmentRequest.RefundPending or ReservationAmendmentRequest.RefundReviewRequired))
            return (null, "No open amendment refund was found for this hotel.");
        var saved = await db.ReservationRefunds.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == request.Id && r.PropertyId == propertyId &&
                r.CaptureId == request.CaptureId);
        if (saved == null) return (null, "The refund record needs Finance review.");

        var result = saved.Status == ReservationRefund.Requested
            ? await refunds.SubmitAsync(saved.Id, propertyId)
            : await refunds.RefreshAsync(saved.Id, propertyId);
        if (result.Refund?.Status == ReservationRefund.Success && applyBookingChange)
            return (result.Refund, await ApplyRefundedChangeAsync(requestId, propertyId));
        if (result.Refund?.Status == ReservationRefund.ReviewRequired)
        {
            var tracked = await db.ReservationAmendmentRequests.FirstAsync(r => r.Id == requestId);
            tracked.Status = ReservationAmendmentRequest.RefundReviewRequired;
            tracked.ReviewNote = result.Refund.ReviewReason;
            await db.SaveChangesAsync();
        }
        return result;
    }

    private async Task<string?> ApplyRefundedChangeAsync(string requestId, int propertyId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var request = await db.ReservationAmendmentRequests.FirstAsync(r =>
            r.Id == requestId && r.PropertyId == propertyId);
        if (request.Status == ReservationAmendmentRequest.Applied) return null;
        if (request.Status is not
            (ReservationAmendmentRequest.RefundPending or ReservationAmendmentRequest.RefundReviewRequired))
            return "This amendment can no longer be applied.";
        var refund = await db.ReservationRefunds.AsNoTracking().FirstOrDefaultAsync(r =>
            r.Id == request.Id && r.PropertyId == propertyId &&
            r.CaptureId == request.CaptureId && r.Status == ReservationRefund.Success);
        var capture = await db.ReservationPaymentCaptures.FirstOrDefaultAsync(c =>
            c.Id == request.CaptureId && c.GuestBookingId == request.BookingId &&
            c.Status == ReservationPaymentCapture.Applied);
        var booking = await db.GuestBookings.FirstOrDefaultAsync(b =>
            b.Id == request.BookingId && b.PropertyId == propertyId);
        var hold = await db.InventoryHolds.FirstOrDefaultAsync(h =>
            h.GuestBookingId == request.BookingId && h.PropertyId == propertyId &&
            h.Status == InventoryHold.Consumed && h.QuoteSnapshotJson == request.OriginalQuoteJson);
        BookingQuoteSnapshot? original;
        BookingQuoteSnapshot? proposed;
        try
        {
            original = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.OriginalQuoteJson);
            proposed = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.ProposedQuoteJson);
        }
        catch (JsonException)
        {
            original = proposed = null;
        }

        string? error = null;
        if (refund == null || capture == null || booking == null || hold == null ||
            original?.Enhancements == null || proposed?.Enhancements == null ||
            original.Enhancements.Count != 0 || proposed.Enhancements.Count != 0 ||
            refund.Amount != request.OriginalTotal - request.ProposedTotal ||
            proposed.PropertyId != propertyId || proposed.GrandTotal != request.ProposedTotal ||
            original.PropertyId != propertyId || original.GrandTotal != request.OriginalTotal ||
            booking.Status != BookingStatus.Confirmed || booking.PaymentStatus != "Paid" ||
            booking.CheckInDate.Date != original.CheckInDate.Date ||
            booking.CheckOutDate.Date != original.CheckOutDate.Date ||
            booking.RoomCategoryId != original.RoomCategoryId ||
            booking.Adults != original.Adults || booking.Children != original.Children ||
            booking.GrandTotal != original.GrandTotal ||
            await db.Folios.AsNoTracking().AnyAsync(f => f.BookingId == request.BookingId))
            error = "The original reservation changed after refund. Finance must resolve it manually.";
        else if (await ReservationRefundService.GetNetSettledAmountAsync(db, capture, propertyId)
            != proposed.GrandTotal)
            error = "The net paid amount does not match the proposed booking.";
        else
        {
            var businessDate = await db.HotelBusinessDates.AsNoTracking()
                .Where(d => d.PropertyId == propertyId)
                .Select(d => (DateTime?)d.CurrentBusinessDate).FirstOrDefaultAsync() ?? DateTime.Today;
            var categoryActive = await db.RoomCategories.AsNoTracking().AnyAsync(c =>
                c.Id == proposed.RoomCategoryId && c.PropertyId == propertyId && c.IsActive);
            if (!categoryActive || proposed.CheckInDate.Date < businessDate.Date ||
                proposed.CheckOutDate.Date <= proposed.CheckInDate.Date)
                error = "The proposed dates or room category are no longer valid.";
            else
            {
                var available = await (availability ?? new RoomAvailabilityService(db))
                    .CheckCategoryAvailabilityAsync(proposed.RoomCategoryId, propertyId,
                        proposed.CheckInDate, proposed.CheckOutDate,
                        excludeBookingId: request.BookingId);
                if (!available.IsAvailable)
                    error = available.Reason ?? "The proposed room is no longer available.";
            }
        }

        if (error != null)
        {
            request.Status = ReservationAmendmentRequest.RefundReviewRequired;
            request.ReviewNote = error;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return error;
        }

        ApplySavedQuote(booking!, hold!, request, proposed!);
        capture!.ReviewReason = string.Empty;
        request.Status = ReservationAmendmentRequest.Applied;
        request.ReviewNote = "Cashfree refund verified and reservation updated.";
        request.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await audit.LogAsync(nameof(ReservationAmendmentRequest), request.Id,
            "AmendmentAppliedAfterRefund", request.ReviewedBy,
            new { propertyId, request.BookingId, refund!.Amount,
                refund.ProviderRefundId, request.ProposedTotal });
        return null;
    }

    private static void ApplySavedQuote(GuestBooking booking, InventoryHold hold,
        ReservationAmendmentRequest request, BookingQuoteSnapshot proposed)
    {
        booking.CheckInDate = proposed.CheckInDate.Date;
        booking.CheckOutDate = proposed.CheckOutDate.Date;
        booking.RoomCategoryId = proposed.RoomCategoryId;
        booking.RoomName = proposed.CategoryName;
        booking.Adults = proposed.Adults;
        booking.Children = proposed.Children;
        booking.RoomId = null;
        booking.AssignedRoomId = null;
        booking.AssignedRoomName = string.Empty;
        booking.SubTotal = proposed.SubTotal;
        booking.TaxAmount = proposed.TaxAmount;
        booking.EnhancementsTotal = 0;
        booking.GrandTotal = proposed.GrandTotal;
        hold.RoomCategoryId = proposed.RoomCategoryId;
        hold.CheckInDate = proposed.CheckInDate.Date;
        hold.CheckOutDate = proposed.CheckOutDate.Date;
        hold.QuotedTotal = proposed.GrandTotal;
        hold.QuoteSnapshotJson = request.ProposedQuoteJson;
    }
}
