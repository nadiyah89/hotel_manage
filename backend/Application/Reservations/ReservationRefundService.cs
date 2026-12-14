using System.Data;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reservations;

public sealed class ReservationRefundService(
    ApplicationDbContext db,
    CashfreePaymentService gateway,
    HotelAuditService audit)
{
    public bool IsAvailable => gateway.RefundsAvailable;
    public string MerchantAccountId => gateway.MerchantAccountId;

    internal static async Task<decimal?> GetNetSettledAmountAsync(
        ApplicationDbContext db, ReservationPaymentCapture capture, int propertyId)
    {
        if (capture.Status != ReservationPaymentCapture.Applied || !capture.GuestBookingId.HasValue)
            return null;
        var intent = await db.ReservationPaymentIntents.AsNoTracking().FirstOrDefaultAsync(i =>
            i.Id == capture.PaymentIntentId && i.PropertyId == propertyId &&
            i.GuestBookingId == capture.GuestBookingId);
        if (intent == null || intent.Status != ReservationPaymentIntent.Paid ||
            intent.Amount != capture.Amount || intent.Currency != capture.Currency)
            return null;
        var captures = await db.ReservationPaymentCaptures.AsNoTracking()
            .Where(c => c.GuestBookingId == capture.GuestBookingId &&
                c.Status == ReservationPaymentCapture.Applied).ToListAsync();
        var intents = await db.ReservationPaymentIntents.AsNoTracking()
            .Where(i => i.GuestBookingId == capture.GuestBookingId && i.PropertyId == propertyId)
            .ToListAsync();
        if (captures.Any(c => c.Currency != capture.Currency ||
            !intents.Any(i => i.Id == c.PaymentIntentId &&
                i.Status == ReservationPaymentIntent.Paid && i.Amount == c.Amount)))
            return null;
        var ids = captures.Select(c => c.Id).ToArray();
        var refunds = await db.ReservationRefunds.AsNoTracking()
            .Where(r => ids.Contains(r.CaptureId)).ToListAsync();
        if (refunds.Any(r => r.PropertyId != propertyId || r.Currency != capture.Currency ||
            r.Amount <= 0 || r.Status != ReservationRefund.Success))
            return null;
        var net = captures.Sum(c => c.Amount) - refunds.Sum(r => r.Amount);
        return net >= 0 ? net : null;
    }

    public async Task<(ReservationRefund? Refund, string? Error)> RequestAsync(
        int captureId, int propertyId, decimal amount, string reason, string actor)
    {
        if (!IsAvailable) return (null, "Cashfree refunds are not enabled.");
        reason = reason?.Trim() ?? string.Empty;
        if (reason.Length is < 10 or > 80)
            return (null, "Enter a refund reason between 10 and 80 characters.");
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
            return (null, "Enter a positive refund amount with at most two decimal places.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var capture = await db.ReservationPaymentCaptures
            .FirstOrDefaultAsync(c => c.Id == captureId);
        var intent = capture == null ? null : await db.ReservationPaymentIntents
            .FirstOrDefaultAsync(i => i.Id == capture.PaymentIntentId && i.PropertyId == propertyId);
        if (capture == null || intent == null || intent.ProviderAccountId != gateway.MerchantAccountId)
            return (null, "Payment capture was not found for this property and merchant account.");
        if (capture.Status != ReservationPaymentCapture.Applied &&
            capture.Status != ReservationPaymentCapture.NeedsReview)
            return (null, "This capture is not eligible for a refund.");
        if (capture.GuestBookingId.HasValue)
        {
            var booking = await db.GuestBookings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == capture.GuestBookingId && b.PropertyId == propertyId);
            if (booking == null || (booking.Status != BookingStatus.Cancelled &&
                booking.Status != BookingStatus.NoShow))
                return (null, "The reservation must be cancelled or marked No-Show before refunding.");
        }
        else if (capture.Status != ReservationPaymentCapture.NeedsReview)
            return (null, "Unlinked capture needs Finance review before refunding.");

        var previous = await db.ReservationRefunds
            .Where(r => r.CaptureId == captureId)
            .ToListAsync();
        if (previous.Any(r => r.Status != ReservationRefund.Success))
            return (null, "Resolve the existing refund request before starting another.");
        if (previous.Sum(r => r.Amount) + amount > capture.Amount)
            return (null, "Refunds cannot exceed the captured amount.");

        var refund = new ReservationRefund
        {
            CaptureId = capture.Id,
            PropertyId = propertyId,
            ProviderOrderId = intent.ProviderOrderId,
            ProviderRefundId = $"RF{Guid.NewGuid():N}",
            Amount = amount,
            Currency = capture.Currency,
            Reason = reason,
            RequestedBy = actor
        };
        db.ReservationRefunds.Add(refund);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await audit.LogAsync(nameof(ReservationRefund), refund.Id,
            "RefundRequested", actor,
            new { refund.PropertyId, refund.CaptureId, refund.Amount, refund.Currency, refund.Reason });
        return await SubmitAsync(refund.Id, propertyId);
    }

    public async Task<(ReservationRefund? Refund, string? Error)> SubmitAsync(
        string refundId, int propertyId)
    {
        var refund = await db.ReservationRefunds.FirstOrDefaultAsync(r =>
            r.Id == refundId && r.PropertyId == propertyId);
        if (refund == null) return (null, "Refund request was not found.");
        if (refund.Status != ReservationRefund.Requested)
            return (refund, "Only an unsubmitted refund can be retried.");
        if (!IsAvailable) return (refund, "Cashfree refunds are not enabled.");

        CashfreeRefundResult? result;
        try
        {
            result = await gateway.CreateRefundAsync(refund.ProviderOrderId,
                refund.ProviderRefundId, refund.Amount,
                $"Reservation: {refund.Reason}");
            result ??= await gateway.GetRefundAsync(refund.ProviderOrderId, refund.ProviderRefundId);
        }
        catch (HttpRequestException)
        {
            result = null;
        }
        if (result == null)
        {
            refund.ReviewReason = "Cashfree has not confirmed the refund request; check status before retrying.";
            await db.SaveChangesAsync();
            return (refund, "Cashfree has not confirmed this request. Check its status before retrying.");
        }
        return await ApplyProviderResultAsync(refund, result);
    }

    public async Task<(ReservationRefund? Refund, string? Error)> RefreshAsync(
        string refundId, int propertyId)
    {
        var refund = await db.ReservationRefunds.FirstOrDefaultAsync(r =>
            r.Id == refundId && r.PropertyId == propertyId);
        if (refund == null) return (null, "Refund request was not found.");
        if (refund.Status == ReservationRefund.Success) return (refund, null);
        if (!IsAvailable) return (refund, "Cashfree refunds are not enabled.");
        CashfreeRefundResult? result;
        try
        {
            result = await gateway.GetRefundAsync(refund.ProviderOrderId, refund.ProviderRefundId);
        }
        catch (HttpRequestException)
        {
            result = null;
        }
        if (result == null) return (refund, "Cashfree refund status could not be retrieved.");
        return await ApplyProviderResultAsync(refund, result);
    }

    private async Task<(ReservationRefund? Refund, string? Error)> ApplyProviderResultAsync(
        ReservationRefund refund, CashfreeRefundResult result)
    {
        if (await db.ReservationRefunds.AsNoTracking().AnyAsync(r =>
                r.Id == refund.Id && r.Status == ReservationRefund.Success))
        {
            await db.Entry(refund).ReloadAsync();
            return (refund, null);
        }
        var capture = await db.ReservationPaymentCaptures
            .FirstAsync(c => c.Id == refund.CaptureId);
        if (result.OrderId != refund.ProviderOrderId ||
            result.RefundId != refund.ProviderRefundId ||
            result.Amount != refund.Amount || result.Currency != refund.Currency ||
            result.PaymentReference.ToString() != capture.ProviderPaymentId)
        {
            refund.Status = ReservationRefund.ReviewRequired;
            refund.ReviewReason = "Provider order, refund ID, amount, currency, or payment reference did not match.";
            refund.LastCheckedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await audit.LogAsync(nameof(ReservationRefund), refund.Id,
                "RefundProviderMismatch", "Cashfree",
                new { refund.PropertyId, refund.CaptureId, refund.ReviewReason });
            return (refund, "Cashfree refund details did not match the captured payment.");
        }

        refund.ProviderRefundReference = result.ProviderRefundReference;
        refund.RefundArn = result.Arn ?? string.Empty;
        refund.LastCheckedAtUtc = DateTime.UtcNow;
        refund.ReviewReason = string.Empty;
        if (result.Status == "SUCCESS" && !string.IsNullOrWhiteSpace(result.ProviderRefundReference))
        {
            refund.Status = ReservationRefund.Success;
            refund.CompletedAtUtc ??= DateTime.UtcNow;
            var priorAmounts = await db.ReservationRefunds.AsNoTracking()
                .Where(r => r.CaptureId == capture.Id && r.Id != refund.Id &&
                    r.Status == ReservationRefund.Success)
                .Select(r => r.Amount)
                .ToListAsync();
            var successfulAmount = priorAmounts.Sum() + refund.Amount;
            if (successfulAmount >= capture.Amount)
            {
                capture.Status = ReservationPaymentCapture.Refunded;
                capture.ReviewReason = string.Empty;
                var unresolvedWebhooks = await db.PaymentWebhookInbox
                    .Where(item => item.OrderId == refund.ProviderOrderId &&
                        item.PaymentReference == capture.ProviderPaymentId &&
                        item.ProcessingStatus == "ReviewRequired")
                    .ToListAsync();
                foreach (var webhook in unresolvedWebhooks)
                {
                    webhook.ProcessingStatus = "Processed";
                    webhook.ProcessedAtUtc = DateTime.UtcNow;
                }
                if (capture.GuestBookingId.HasValue)
                {
                    var booking = await db.GuestBookings.FirstOrDefaultAsync(b =>
                        b.Id == capture.GuestBookingId.Value);
                    if (booking != null) booking.PaymentStatus = "Refunded";
                }
            }
            else
                capture.ReviewReason = $"Partial refund completed; ₹{capture.Amount - successfulAmount:N2} remains to assess.";
        }
        else if (result.Status is "PENDING" or "PENDING_APPROVAL" or "ONHOLD")
            refund.Status = ReservationRefund.Pending;
        else
        {
            refund.Status = ReservationRefund.ReviewRequired;
            refund.ReviewReason = $"Cashfree returned refund status '{result.Status}'.";
        }
        await db.SaveChangesAsync();
        await audit.LogAsync(nameof(ReservationRefund), refund.Id,
            "RefundStatusChecked", "Cashfree",
            new { refund.PropertyId, refund.CaptureId, refund.Amount, refund.Status,
                refund.ProviderRefundReference, refund.RefundArn, refund.ReviewReason });
        return (refund, refund.Status == ReservationRefund.ReviewRequired
            ? "Cashfree refund needs manual review." : null);
    }
}
