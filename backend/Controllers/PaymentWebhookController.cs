using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [ApiController]
    [Route("api/payments")]
    public class PaymentWebhookController : ControllerBase
    {
        private readonly ApplicationDbContext _db;
        private readonly BillingService _billingService;
        private readonly CashfreePaymentService _cashfreeService;
        private readonly HotelAuditService? _auditService;
        private readonly ReservationPaymentService? _reservationPayments;
        private readonly BookingHandoffService? _bookingHandoffs;
        private readonly Dotnetdashboard.Application.Automation.Documents.IDocumentService? _documents;
        private readonly Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? _automation;

        public PaymentWebhookController(
            ApplicationDbContext db,
            BillingService billingService,
            CashfreePaymentService cashfreeService,
            HotelAuditService? auditService = null,
            ReservationPaymentService? reservationPayments = null,
            BookingHandoffService? bookingHandoffs = null,
            Dotnetdashboard.Application.Automation.Documents.IDocumentService? documents = null,
            Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automation = null)
        {
            _db = db;
            _billingService = billingService;
            _cashfreeService = cashfreeService;
            _auditService = auditService;
            _reservationPayments = reservationPayments;
            _bookingHandoffs = bookingHandoffs;
            _documents = documents;
            _automation = automation;
        }

        [HttpPost("cashfree-webhook")]
        public async Task<IActionResult> HandleCashfreeWebhook()
        {
            Request.Headers.TryGetValue("x-webhook-signature", out var signatureHeader);
            Request.Headers.TryGetValue("x-webhook-timestamp", out var timestampHeader);

            string rawBody;
            using (var reader = new StreamReader(Request.Body))
            {
                rawBody = await reader.ReadToEndAsync();
            }

            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return BadRequest(new { message = "Empty webhook payload." });
            }

            if (!_cashfreeService.IsConfigured)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Payment gateway webhook processing is not configured." });
            }

            var isValid = _cashfreeService.VerifyWebhookSignature(
                signatureHeader.ToString(),
                rawBody,
                timestampHeader.ToString());

            if (!isValid)
            {
                return Unauthorized(new { message = "Invalid or unverified webhook signature." });
            }

            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;

                string orderId = string.Empty;
                string paymentStatus = string.Empty;
                decimal paymentAmount = 0m;
                decimal orderAmount = 0m;
                string paymentRef = string.Empty;
                string currency = string.Empty;

                // Cashfree v2022+ structure: { type: "PAYMENT_SUCCESS_WEBHOOK", data: { order: { order_id: "..." }, payment: { payment_status: "SUCCESS", payment_amount: 100, cf_payment_id: "..." } } }
                if (root.TryGetProperty("data", out var dataElement))
                {
                    if (dataElement.TryGetProperty("order", out var orderEl))
                    {
                        if (orderEl.TryGetProperty("order_id", out var oid)) orderId = oid.GetString() ?? "";
                        if (orderEl.TryGetProperty("order_amount", out var oamt)) orderAmount = oamt.GetDecimal();
                        if (orderEl.TryGetProperty("order_currency", out var curr)) currency = curr.GetString() ?? "";
                    }

                    if (dataElement.TryGetProperty("payment", out var paymentEl))
                    {
                        if (paymentEl.TryGetProperty("payment_status", out var pstat)) paymentStatus = pstat.GetString() ?? "";
                        if (paymentEl.TryGetProperty("payment_amount", out var pamt) && pamt.GetDecimal() > 0) paymentAmount = pamt.GetDecimal();
                        if (paymentEl.TryGetProperty("cf_payment_id", out var cpid)) paymentRef = cpid.GetString() ?? "";
                    }
                }
                else
                {
                    // Fallback flat payload
                    if (root.TryGetProperty("orderId", out var oid)) orderId = oid.GetString() ?? "";
                    if (root.TryGetProperty("txStatus", out var stat)) paymentStatus = stat.GetString() ?? "";
                    if (root.TryGetProperty("orderAmount", out var oamt)) orderAmount = oamt.GetDecimal();
                    if (root.TryGetProperty("referenceId", out var rid)) paymentRef = rid.GetString() ?? "";
                    if (root.TryGetProperty("orderCurrency", out var curr)) currency = curr.GetString() ?? "";
                }

                var eventId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody)));
                var inbox = await _db.PaymentWebhookInbox.FirstOrDefaultAsync(item => item.Id == eventId);
                if (inbox?.ProcessingStatus == "Processed" || inbox?.ProcessingStatus == "Ignored")
                    return Ok(new { status = "already_processed", orderId });

                if (inbox == null)
                {
                    inbox = new PaymentWebhookInbox
                    {
                        Id = eventId,
                        OrderId = orderId,
                        PaymentReference = paymentRef,
                        PaymentStatus = paymentStatus,
                        RawBody = rawBody,
                        WebhookTimestamp = timestampHeader.ToString()
                    };
                    _db.PaymentWebhookInbox.Add(inbox);
                    await _db.SaveChangesAsync();
                }

                if (string.IsNullOrWhiteSpace(orderId))
                {
                    return BadRequest(new { message = "Order ID could not be resolved from payload." });
                }

                var isSuccess = paymentStatus.Equals("SUCCESS", StringComparison.OrdinalIgnoreCase) ||
                                paymentStatus.Equals("PAID", StringComparison.OrdinalIgnoreCase);

                var reservationIntent = await _db.ReservationPaymentIntents.AsNoTracking()
                    .FirstOrDefaultAsync(i => i.ProviderOrderId == orderId);
                if (reservationIntent != null)
                {
                    if (isSuccess)
                    {
                        if (_reservationPayments == null || string.IsNullOrWhiteSpace(paymentRef))
                        {
                            inbox.ProcessingStatus = "ReviewRequired";
                            await _db.SaveChangesAsync();
                            return BadRequest(new { message = "Reservation payment details require review." });
                        }

                        var result = await _reservationPayments.ApplyCaptureAsync(
                            orderId, paymentRef, paymentAmount, currency, orderAmount);
                        if (result.Applied && result.GuestBookingId.HasValue)
                        {
                            if (_bookingHandoffs != null)
                                await _bookingHandoffs.ProcessHandoffsForBookingAsync(result.GuestBookingId.Value);
                            if (_documents != null)
                                await _documents.GenerateBookingConfirmationAsync(
                                    result.GuestBookingId.Value, "PaymentGatewayWebhook", reservationIntent.PropertyId);
                            if (_automation != null && !await _db.AutomationEvents.AsNoTracking().AnyAsync(e =>
                                    e.EventType == AutomationEventTypes.ReservationConfirmed &&
                                    e.EntityName == nameof(GuestBooking) &&
                                    e.EntityId == result.GuestBookingId.Value.ToString()))
                            {
                                var booking = await _db.GuestBookings.AsNoTracking()
                                    .FirstAsync(b => b.Id == result.GuestBookingId.Value);
                                await _automation.PublishAsync(
                                    AutomationEventTypes.ReservationConfirmed,
                                    nameof(GuestBooking), booking.Id.ToString(),
                                    new
                                    {
                                        booking.GuestName, booking.Email, booking.MobileNo,
                                        BookingNumber = $"SH-BK-{booking.Id:D5}",
                                        RoomCategory = booking.RoomName,
                                        CheckInDate = booking.CheckInDate.ToString("dd MMM yyyy"),
                                        CheckOutDate = booking.CheckOutDate.ToString("dd MMM yyyy"),
                                        Adults = booking.Adults.ToString(),
                                        Children = booking.Children.ToString(),
                                        GrandTotal = booking.GrandTotal.ToString("F2")
                                    }, booking.PropertyId, "PaymentGatewayWebhook");
                            }
                        }
                        inbox.ProcessingStatus = result.Applied ||
                            result.Reason == "Payment was already refunded."
                            ? "Processed" : "ReviewRequired";
                        inbox.ProcessedAtUtc = DateTime.UtcNow;
                        await _db.SaveChangesAsync();
                        return Ok(new
                        {
                            status = result.Applied ? "processed" :
                                result.Reason == "Payment was already refunded." ? "already_refunded" : "requires_review",
                            orderId
                        });
                    }

                    inbox.ProcessingStatus = "Processed";
                    inbox.ProcessedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                    return Ok(new { status = "processed", orderId, paymentStatus });
                }

                // Find associated food order
                var foodOrder = await _db.FoodOrders.FirstOrDefaultAsync(o => o.CashfreeOrderId == orderId);
                if (foodOrder != null)
                {
                    var needsReview = false;
                    if (isSuccess)
                    {
                        if (paymentAmount <= 0 || paymentAmount != foodOrder.TotalAmount ||
                            orderAmount != foodOrder.TotalAmount ||
                            !string.Equals(currency, "INR", StringComparison.OrdinalIgnoreCase) ||
                            string.IsNullOrWhiteSpace(paymentRef))
                        {
                            inbox.ProcessingStatus = "ReviewRequired";
                            await _db.SaveChangesAsync();
                            return BadRequest(new { message = "Webhook payment amount, currency, or reference is invalid for this order." });
                        }

                        var reference = paymentRef;
                        if (foodOrder.PaymentStatus == "Paid" && foodOrder.PaymentReference != reference)
                        {
                            inbox.ProcessingStatus = "ReviewRequired";
                            await _db.SaveChangesAsync();
                            return Ok(new { status = "requires_review", orderId });
                        }
                        var idempotencyKey = $"webhook-food-order-{foodOrder.Id}-{reference}";

                        var recordedPayment = await _db.StayPayments.AsNoTracking()
                            .FirstOrDefaultAsync(p => p.IdempotencyKey == idempotencyKey || p.Reference == reference);
                        if (recordedPayment != null && recordedPayment.IdempotencyKey != idempotencyKey)
                        {
                            inbox.ProcessingStatus = "ReviewRequired";
                            await _db.SaveChangesAsync();
                            return Ok(new { status = "requires_review", orderId });
                        }
                        if (recordedPayment == null)
                        {
                            var activeStay = await _db.CheckIns
                                .FirstOrDefaultAsync(c => c.RoomId == foodOrder.RoomId
                                    && c.CheckInDate.Date <= DateTime.Today
                                    && c.CheckOutDate.Date >= DateTime.Today
                                    && !_db.StayDepartures.Any(d => d.CheckInId == c.Id));

                            if (activeStay != null)
                            {
                                var paymentError = await _billingService.RecordPaymentAsync(
                                    stayId: activeStay.Id,
                                    amount: foodOrder.TotalAmount,
                                    method: PaymentMethod.OnlineGateway,
                                    reference: reference,
                                    actor: "PaymentGatewayWebhook",
                                    idempotencyKey: idempotencyKey);
                                if (paymentError != null)
                                    throw new InvalidOperationException("Payment posting failed: " + paymentError);
                            }
                            else
                            {
                                needsReview = true;
                            }
                        }

                        foodOrder.PaymentStatus = "Paid";
                        foodOrder.PaymentReference = reference;
                        foodOrder.CashfreeOrderStatus = "PAID";
                        await _db.SaveChangesAsync();

                        if (_auditService != null)
                        {
                            await _auditService.LogAsync(
                                entityName: "FoodOrder",
                                entityId: foodOrder.Id.ToString(),
                                action: "PaymentWebhookSettled",
                                actor: "PaymentGateway",
                                details: new { foodOrder.Id, foodOrder.TotalAmount, Reference = reference });
                        }
                    }
                    else if (foodOrder.PaymentStatus != "Paid" &&
                             (paymentStatus.Equals("FAILED", StringComparison.OrdinalIgnoreCase) ||
                             paymentStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
                            )
                    {
                        foodOrder.PaymentStatus = paymentStatus;
                        foodOrder.CashfreeOrderStatus = paymentStatus;
                        await _db.SaveChangesAsync();
                    }

                    inbox.ProcessingStatus = isSuccess && needsReview ? "ReviewRequired" : "Processed";
                    inbox.ProcessedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                    return Ok(new { status = inbox.ProcessingStatus == "ReviewRequired" ? "requires_review" : "processed", orderId, paymentStatus });
                }

                inbox.ProcessingStatus = isSuccess ? "ReviewRequired" : "Ignored";
                inbox.ProcessedAtUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { status = isSuccess ? "requires_review" : "ignored_unrecognized_order", orderId });
            }
            catch (JsonException)
            {
                return BadRequest(new { message = "Invalid webhook payload." });
            }
            catch (Exception)
            {
                return StatusCode(500, new { message = "Webhook processing failed. Please retry delivery." });
            }
        }
    }
}
