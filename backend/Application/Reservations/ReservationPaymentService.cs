using System.Data;
using System.Text.Json;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Dotnetdashboard.ViewModels.Booking;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reservations;

public sealed class ReservationPaymentService(
    ApplicationDbContext db,
    RoomAvailabilityService availability,
    CashfreePaymentService gateway)
{
    public bool IsAvailable => gateway.IsConfigured;
    public string CheckoutMode => gateway.CheckoutMode;

    public async Task<ReservationPaymentIntent?> CreateCheckoutAsync(
        CreateBookingSubmissionModel submission, string returnUrl, string notifyUrl)
    {
        if (!gateway.IsConfigured || string.IsNullOrWhiteSpace(returnUrl) ||
            string.IsNullOrWhiteSpace(notifyUrl))
            return null;

        var hold = await db.InventoryHolds.AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == submission.InventoryHoldId);
        if (hold == null || hold.Status != InventoryHold.Active ||
            hold.ExpiresAtUtc <= DateTime.UtcNow ||
            hold.PropertyId != submission.PropertyId ||
            hold.RoomCategoryId != submission.RoomCategoryId ||
            hold.CheckInDate != submission.CheckInDate.Date ||
            hold.CheckOutDate != submission.CheckOutDate.Date ||
            hold.QuotedTotal <= 0)
            return null;

        BookingQuoteSnapshot? quote;
        try { quote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson); }
        catch (JsonException) { return null; }
        if (quote == null || quote.PropertyId != hold.PropertyId ||
            quote.RoomCategoryId != hold.RoomCategoryId ||
            quote.CheckInDate != hold.CheckInDate || quote.CheckOutDate != hold.CheckOutDate ||
            quote.Adults != submission.Adults || quote.Children != submission.Children ||
            quote.Currency != "INR" || quote.GrandTotal != hold.QuotedTotal ||
            quote.GrandTotal != quote.SubTotal + quote.TaxAmount ||
            quote.SubTotal != quote.RoomSubTotal + quote.EnhancementsSubTotal ||
            quote.TaxAmount != quote.RoomTaxAmount + quote.EnhancementsTaxAmount ||
            quote.Enhancements == null ||
            quote.EnhancementsSubTotal != quote.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.BasePrice) ||
            quote.EnhancementsTaxAmount != quote.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.TaxAmount) ||
            string.IsNullOrWhiteSpace(quote.CancellationTerms))
            return null;

        var intent = await db.ReservationPaymentIntents
            .FirstOrDefaultAsync(i => i.InventoryHoldId == hold.Id);
        if (intent != null && (intent.Amount != hold.QuotedTotal ||
            intent.PropertyId != hold.PropertyId || intent.Currency != quote.Currency ||
            intent.SubmissionJson != JsonSerializer.Serialize(submission)))
            return null;

        if (intent == null)
        {
            intent = new ReservationPaymentIntent
            {
                InventoryHoldId = hold.Id,
                PropertyId = hold.PropertyId,
                ProviderAccountId = gateway.MerchantAccountId,
                Amount = hold.QuotedTotal,
                Currency = quote.Currency,
                SubmissionJson = JsonSerializer.Serialize(submission)
            };
            intent.ProviderOrderId = $"RES-{intent.Id}";
            db.ReservationPaymentIntents.Add(intent);
            await db.SaveChangesAsync();
        }

        if (intent.Status == ReservationPaymentIntent.Ready &&
            !string.IsNullOrWhiteSpace(intent.PaymentSessionId))
            return intent;
        if (intent.Status != ReservationPaymentIntent.Created)
            return null;

        var providerOrder = await gateway.CreateReservationOrderAsync(
            intent.ProviderOrderId, intent.Amount, submission.GuestName,
            submission.MobileNo, submission.Email, returnUrl, notifyUrl);
        if (providerOrder == null ||
            providerOrder.OrderId != intent.ProviderOrderId ||
            string.IsNullOrWhiteSpace(providerOrder.PaymentSessionId))
            return null;

        intent.PaymentSessionId = providerOrder.PaymentSessionId;
        intent.Status = ReservationPaymentIntent.Ready;
        await db.SaveChangesAsync();
        return intent;
    }

    public async Task<ReservationCaptureResult> ApplyCaptureAsync(
        string providerOrderId, string paymentReference, decimal amount, string currency,
        decimal? providerOrderAmount = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var intent = await db.ReservationPaymentIntents
            .FirstOrDefaultAsync(i => i.ProviderOrderId == providerOrderId);
        if (intent == null)
            return new ReservationCaptureResult(false, null, "Unknown reservation order.");

        var prior = await db.ReservationPaymentCaptures.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ProviderPaymentId == paymentReference);
        if (prior != null)
        {
            if (prior.PaymentIntentId != intent.Id)
                return new ReservationCaptureResult(false, null,
                    "Provider payment reference was already used for another reservation.");
            if (prior.Status == ReservationPaymentCapture.Refunded)
                return new ReservationCaptureResult(false, prior.GuestBookingId,
                    "Payment was already refunded.");
            if (prior.GuestBookingId.HasValue && await db.GuestBookings.AsNoTracking().AnyAsync(b =>
                    b.Id == prior.GuestBookingId.Value && b.Status == BookingStatus.Cancelled))
                return new ReservationCaptureResult(false, prior.GuestBookingId,
                    "Prepaid reservation was cancelled and needs refund review.");
            return new ReservationCaptureResult(prior.Status == ReservationPaymentCapture.Applied,
                prior.GuestBookingId, prior.ReviewReason);
        }

        var capture = new ReservationPaymentCapture
        {
            PaymentIntentId = intent.Id,
            ProviderPaymentId = paymentReference,
            Amount = amount,
            Currency = currency
        };
        db.ReservationPaymentCaptures.Add(capture);

        async Task<ReservationCaptureResult> NeedsReviewAsync(string reason)
        {
            capture.ReviewReason = reason;
            if (intent.Status != ReservationPaymentIntent.Paid)
                intent.Status = ReservationPaymentIntent.ReviewRequired;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new ReservationCaptureResult(false, null, reason);
        }

        if (string.IsNullOrWhiteSpace(paymentReference) ||
            intent.ProviderAccountId != gateway.MerchantAccountId ||
            amount != intent.Amount || currency != intent.Currency ||
            (providerOrderAmount.HasValue && providerOrderAmount != intent.Amount))
            return await NeedsReviewAsync("Captured payment does not match the merchant account, amount, or currency.");
        if (intent.Status == ReservationPaymentIntent.Paid)
            return await NeedsReviewAsync("Another capture was already applied to this reservation.");

        var hold = await db.InventoryHolds.FirstOrDefaultAsync(h => h.Id == intent.InventoryHoldId);
        CreateBookingSubmissionModel? submission;
        BookingQuoteSnapshot? quote;
        try
        {
            submission = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(intent.SubmissionJson);
            quote = hold == null ? null : JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson);
        }
        catch (JsonException)
        {
            return await NeedsReviewAsync("Saved reservation details could not be read.");
        }

        if (hold == null || submission == null || quote == null ||
            hold.Status == InventoryHold.Consumed || hold.Status == InventoryHold.Released ||
            hold.PropertyId != intent.PropertyId || hold.QuotedTotal != intent.Amount ||
            submission.InventoryHoldId != hold.Id || submission.PropertyId != hold.PropertyId ||
            submission.RoomCategoryId != hold.RoomCategoryId ||
            submission.CheckInDate.Date != hold.CheckInDate ||
            submission.CheckOutDate.Date != hold.CheckOutDate ||
            quote.PropertyId != hold.PropertyId || quote.RoomCategoryId != hold.RoomCategoryId ||
            quote.CheckInDate != hold.CheckInDate || quote.CheckOutDate != hold.CheckOutDate ||
            quote.Adults != submission.Adults || quote.Children != submission.Children ||
            quote.Currency != intent.Currency || quote.GrandTotal != intent.Amount ||
            quote.GrandTotal != quote.SubTotal + quote.TaxAmount ||
            quote.SubTotal != quote.RoomSubTotal + quote.EnhancementsSubTotal ||
            quote.TaxAmount != quote.RoomTaxAmount + quote.EnhancementsTaxAmount ||
            quote.Enhancements == null ||
            !MatchesCommittedEnhancements(quote, allowPreviouslyAcceptedRequests: true) ||
            string.IsNullOrWhiteSpace(quote.CancellationTerms))
            return await NeedsReviewAsync("Saved reservation or quote no longer matches the payment intent.");

        var property = await db.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p =>
            p.Id == hold.PropertyId && p.Status == Dotnetdashboard.Domain.Tenancy.TenantStatus.Active);
        var category = await db.RoomCategories.AsNoTracking().FirstOrDefaultAsync(c =>
            c.Id == hold.RoomCategoryId && c.PropertyId == hold.PropertyId && c.IsActive);
        if (property == null || category == null)
            return await NeedsReviewAsync("Property or room category is unavailable.");

        var availabilityResult = await availability.CheckCategoryAvailabilityAsync(
            hold.RoomCategoryId, hold.PropertyId, hold.CheckInDate, hold.CheckOutDate,
            excludeHoldId: hold.Status == InventoryHold.Active ? hold.Id : null);
        if (!availabilityResult.IsAvailable)
            return await NeedsReviewAsync("Payment arrived after the room was no longer available. Refund or manual resolution required.");

        var profile = await db.GuestProfiles.FirstOrDefaultAsync(g =>
            g.TenantId == property.TenantId && g.MobileNo == submission.MobileNo);
        if (profile == null)
        {
            profile = new GuestProfile
            {
                TenantId = property.TenantId,
                FullName = submission.GuestName,
                MobileNo = submission.MobileNo,
                Email = submission.Email,
                VipTier = GuestVipTier.Standard
            };
            db.GuestProfiles.Add(profile);
            await db.SaveChangesAsync();
        }

        var booking = new GuestBooking
        {
            PropertyId = hold.PropertyId,
            RoomCategoryId = hold.RoomCategoryId,
            RoomName = quote.CategoryName,
            GuestName = submission.GuestName,
            MobileNo = submission.MobileNo,
            Email = submission.Email,
            CheckInDate = hold.CheckInDate,
            CheckOutDate = hold.CheckOutDate,
            Adults = submission.Adults,
            Children = submission.Children,
            SpecialRequest = submission.SpecialRequest ?? string.Empty,
            Status = BookingStatus.Confirmed,
            Source = ReservationSource.DirectWeb,
            CreatedAt = DateTime.UtcNow,
            GuestProfileId = profile.Id,
            PaymentGuaranteeType = "CashfreePayNow",
            PaymentStatus = "Paid",
            ArrivalEstimatedTime = submission.ArrivalEstimatedTime,
            GuestPreferences = $"Bed: {submission.BedPreference ?? "Standard"} | Floor: {submission.FloorPreference ?? "Any"}",
            SubTotal = quote.SubTotal,
            TaxAmount = quote.TaxAmount,
            EnhancementsTotal = quote.EnhancementsSubTotal + quote.EnhancementsTaxAmount,
            GrandTotal = quote.GrandTotal
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        foreach (var line in quote.Enhancements)
            db.BookingEnhancementSnapshots.Add(line.ToBookingSnapshot(booking.Id));

        hold.Status = InventoryHold.Consumed;
        hold.GuestBookingId = booking.Id;
        intent.Status = ReservationPaymentIntent.Paid;
        intent.GuestBookingId = booking.Id;
        capture.Status = ReservationPaymentCapture.Applied;
        capture.GuestBookingId = booking.Id;
        capture.ReviewReason = string.Empty;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new ReservationCaptureResult(true, booking.Id, string.Empty);
    }

    private static bool MatchesCommittedEnhancements(BookingQuoteSnapshot quote, bool allowPreviouslyAcceptedRequests)
    {
        var confirmed = quote.Enhancements.Where(line => line.IsGuaranteed).ToList();
        if (quote.EnhancementsSubTotal == confirmed.Sum(line => line.BasePrice) &&
            quote.EnhancementsTaxAmount == confirmed.Sum(line => line.TaxAmount))
            return true;

        // A payment intent created before request-only pricing changed still represents an
        // amount the guest accepted. Its webhook must settle that exact persisted amount.
        return allowPreviouslyAcceptedRequests &&
            quote.EnhancementsSubTotal == quote.Enhancements.Sum(line => line.BasePrice) &&
            quote.EnhancementsTaxAmount == quote.Enhancements.Sum(line => line.TaxAmount);
    }
}

public sealed record ReservationCaptureResult(bool Applied, int? GuestBookingId, string Reason);
