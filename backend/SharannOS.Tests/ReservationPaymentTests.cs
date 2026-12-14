using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Net;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Dotnetdashboard.ViewModels.Booking;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class ReservationPaymentTests
{
    private sealed class RetryGatewayHandler : HttpMessageHandler
    {
        public List<string> Keys { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Keys.Add(request.Headers.GetValues("x-idempotency-key").Single());
            if (Keys.Count == 1)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var orderId = body.RootElement.GetProperty("order_id").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    order_id = orderId,
                    payment_session_id = "session-test",
                    order_status = "ACTIVE"
                }))
            };
        }
    }

    private sealed class RefundGatewayHandler : HttpMessageHandler
    {
        public string PaymentReference { get; set; } = "CF-PAY-REFUND";
        public bool MismatchAmount { get; set; }
        public int CreateCount { get; private set; }
        public int ReadCount { get; private set; }
        private string refundId = string.Empty;
        private decimal amount;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                CreateCount++;
                using var body = JsonDocument.Parse(
                    await request.Content!.ReadAsStringAsync(cancellationToken));
                refundId = body.RootElement.GetProperty("refund_id").GetString()!;
                amount = body.RootElement.GetProperty("refund_amount").GetDecimal();
            }
            else
                ReadCount++;
            var orderId = request.RequestUri!.Segments[^2].TrimEnd('/');
            if (request.Method == HttpMethod.Post)
                orderId = request.RequestUri.Segments[^2].TrimEnd('/');
            else
                orderId = request.RequestUri.Segments[^3].TrimEnd('/');
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    order_id = orderId,
                    refund_id = refundId,
                    cf_refund_id = $"CF-{refundId}",
                    cf_payment_id = PaymentReference,
                    refund_amount = MismatchAmount ? amount + 1m : amount,
                    refund_currency = "INR",
                    refund_status = request.Method == HttpMethod.Post ? "PENDING" : "SUCCESS",
                    refund_arn = request.Method == HttpMethod.Post ? null : "ARN-1"
                }))
            };
        }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Connection,
        ReservationPaymentService Service, ReservationPaymentIntent Intent, InventoryHold Hold)> SetupAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var tenant = new Tenant { TenantCode = "PAYMENT", Name = "Payment Test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "PAY", Name = "Payment Hotel" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var category = new RoomCategory
        {
            PropertyId = property.Id, CategoryName = "Suite", ShortCode = "STE", BasePrice = 5000m
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room
        {
            ID = 801, PropertyId = property.Id, RoomCategoryId = category.Id,
            Name = "801", Status = 1
        });
        var arrival = DateTime.Today.AddDays(10);
        var quote = new BookingQuoteSnapshot
        {
            PropertyId = property.Id, RoomCategoryId = category.Id,
            CategoryName = category.CategoryName, CheckInDate = arrival,
            CheckOutDate = arrival.AddDays(1), Adults = 2, Currency = "INR",
            RoomSubTotal = 5000m, SubTotal = 5000m, RoomTaxAmount = 600m,
            TaxAmount = 600m, GrandTotal = 5600m,
            CancellationTerms = "Free cancellation before arrival."
        };
        var hold = new InventoryHold
        {
            PropertyId = property.Id, RoomCategoryId = category.Id,
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1),
            QuotedTotal = quote.GrandTotal, QuoteSnapshotJson = JsonSerializer.Serialize(quote),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10)
        };
        db.InventoryHolds.Add(hold);
        var submission = new CreateBookingSubmissionModel
        {
            InventoryHoldId = hold.Id, PropertyId = property.Id,
            RoomCategoryId = category.Id, CheckInDate = arrival,
            CheckOutDate = arrival.AddDays(1), Adults = 2,
            GuestName = "Payment Guest", MobileNo = "9999999999",
            Email = "guest@example.com"
        };
        var intent = new ReservationPaymentIntent
        {
            InventoryHoldId = hold.Id, PropertyId = property.Id,
            ProviderOrderId = "RES-TEST-1", ProviderAccountId = "CF_TEST",
            Amount = 5600m, Currency = "INR",
            SubmissionJson = JsonSerializer.Serialize(submission),
            Status = ReservationPaymentIntent.Ready
        };
        db.ReservationPaymentIntents.Add(intent);
        await db.SaveChangesAsync();
        var gateway = new CashfreePaymentService(new HttpClient(), Options.Create(new CashfreeOptions
        {
            Enabled = true, ClientId = "CF_TEST", ClientSecret = "test-secret"
        }));
        return (db, connection, new ReservationPaymentService(db, new RoomAvailabilityService(db), gateway), intent, hold);
    }

    [Fact]
    public async Task VerifiedCapture_ConfirmsSnapshotBookingOnce()
    {
        var (db, connection, service, intent, hold) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;

        var first = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-1", 5600m, "INR");
        var retry = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-1", 5600m, "INR");

        Assert.True(first.Applied);
        Assert.Equal(first.GuestBookingId, retry.GuestBookingId);
        Assert.Single(await db.GuestBookings.ToListAsync());
        Assert.Single(await db.ReservationPaymentCaptures.ToListAsync());
        Assert.Equal(InventoryHold.Consumed, hold.Status);
        Assert.Equal("Paid", (await db.GuestBookings.SingleAsync()).PaymentStatus);
        Assert.Equal(ReservationSource.DirectWeb, (await db.GuestBookings.SingleAsync()).Source);
    }

    [Fact]
    public async Task CheckoutRetry_ReusesIntentAndProviderIdempotencyKey()
    {
        var (db, connection, _, intent, _) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;
        var submission = JsonSerializer.Deserialize<CreateBookingSubmissionModel>(intent.SubmissionJson)!;
        db.ReservationPaymentIntents.Remove(intent);
        await db.SaveChangesAsync();
        var handler = new RetryGatewayHandler();
        var gateway = new CashfreePaymentService(new HttpClient(handler), Options.Create(new CashfreeOptions
        {
            Enabled = true, ClientId = "CF_TEST", ClientSecret = "test-secret"
        }));
        var service = new ReservationPaymentService(db, new RoomAvailabilityService(db), gateway);

        Assert.Null(await service.CreateCheckoutAsync(submission,
            "https://hotel.test/Booking/PaymentReturn", "https://hotel.test/api/payments/cashfree-webhook"));
        var ready = await service.CreateCheckoutAsync(submission,
            "https://hotel.test/Booking/PaymentReturn", "https://hotel.test/api/payments/cashfree-webhook");

        Assert.NotNull(ready);
        Assert.Equal(ReservationPaymentIntent.Ready, ready.Status);
        Assert.Equal("session-test", ready.PaymentSessionId);
        Assert.Single(await db.ReservationPaymentIntents.ToListAsync());
        Assert.Equal(2, handler.Keys.Count);
        Assert.Equal(handler.Keys[0], handler.Keys[1]);
    }

    [Fact]
    public async Task ExistingSqliteDatabase_AddsReservationPaymentTables()
    {
        var (db, connection, _, intent, _) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;
        db.ReservationPaymentIntents.Remove(intent);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"ReservationPaymentCaptures\"");
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"ReservationPaymentIntents\"");
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"ReservationRefunds\"");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        db.ReservationPaymentIntents.Add(intent);
        await db.SaveChangesAsync();
        Assert.Single(await db.ReservationPaymentIntents.ToListAsync());
        db.ReservationPaymentCaptures.Add(new ReservationPaymentCapture
        {
            PaymentIntentId = intent.Id, ProviderPaymentId = "CF-MIGRATION-1", Amount = intent.Amount
        });
        await db.SaveChangesAsync();
        Assert.Single(await db.ReservationPaymentCaptures.ToListAsync());
        db.ReservationRefunds.Add(new ReservationRefund
        {
            CaptureId = (await db.ReservationPaymentCaptures.SingleAsync()).Id,
            PropertyId = intent.PropertyId, ProviderOrderId = intent.ProviderOrderId,
            ProviderRefundId = "RF-MIGRATION-1", Amount = 1m,
            Reason = "Schema rehearsal", RequestedBy = "Test"
        });
        await db.SaveChangesAsync();
        Assert.Single(await db.ReservationRefunds.ToListAsync());
    }

    [Fact]
    public async Task LateCapture_WhenLastSuiteSold_RequiresRefundReview()
    {
        var (db, connection, service, intent, hold) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        hold.Status = InventoryHold.Expired;
        db.GuestBookings.Add(new GuestBooking
        {
            PropertyId = hold.PropertyId, RoomCategoryId = hold.RoomCategoryId,
            RoomName = "Suite", GuestName = "Other Guest", MobileNo = "8888888888",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Status = BookingStatus.Confirmed
        });
        await db.SaveChangesAsync();

        var result = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-LATE", 5600m, "INR");

        Assert.False(result.Applied);
        Assert.Contains("Refund", result.Reason);
        Assert.Single(await db.GuestBookings.ToListAsync());
        Assert.Equal(ReservationPaymentCapture.NeedsReview,
            (await db.ReservationPaymentCaptures.SingleAsync()).Status);
    }

    [Fact]
    public async Task WrongAmountCapture_IsRecordedForFinanceReview()
    {
        var (db, connection, service, intent, _) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;

        var result = await service.ApplyCaptureAsync(intent.ProviderOrderId,
            "CF-PAY-WRONG", 5500m, "INR", 5600m);

        Assert.False(result.Applied);
        Assert.Empty(await db.GuestBookings.ToListAsync());
        Assert.Equal(ReservationPaymentCapture.NeedsReview,
            (await db.ReservationPaymentCaptures.SingleAsync()).Status);
    }

    [Fact]
    public async Task CancellingPrepaidBooking_FlagsCaptureForRefundReview()
    {
        var (db, connection, service, intent, _) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;
        var paid = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-CANCEL", 5600m, "INR");
        Assert.True(paid.Applied);

        var reservations = new ReservationService(db, new RoomAvailabilityService(db));
        Assert.Null(await reservations.CancelAsync(paid.GuestBookingId!.Value, "Guest requested cancellation"));

        Assert.Equal(BookingStatus.Cancelled, (await db.GuestBookings.SingleAsync()).Status);
        Assert.Contains("refund", (await db.ReservationPaymentCaptures.SingleAsync()).ReviewReason,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PrepaidNoShow_RequiresArrivalDateAndFlagsFinanceReview()
    {
        var (db, connection, service, intent, _) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;
        var paid = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-NOSHOW", 5600m, "INR");
        var reservations = new ReservationService(db, new RoomAvailabilityService(db),
            audit: new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        var early = await reservations.NoShowAsync(paid.GuestBookingId!.Value);
        Assert.Contains("future", early, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(BookingStatus.Confirmed, (await db.GuestBookings.SingleAsync()).Status);

        var booking = await db.GuestBookings.SingleAsync();
        booking.CheckInDate = DateTime.Today;
        await db.SaveChangesAsync();
        Assert.Null(await reservations.NoShowAsync(booking.Id, "NightAuditor"));
        Assert.Equal(BookingStatus.NoShow, booking.Status);
        Assert.Contains("refund", (await db.ReservationPaymentCaptures.SingleAsync()).ReviewReason,
            StringComparison.OrdinalIgnoreCase);
        var availability = await new RoomAvailabilityService(db).CheckCategoryAvailabilityAsync(
            booking.RoomCategoryId!.Value, booking.PropertyId,
            booking.CheckInDate, booking.CheckOutDate);
        Assert.True(availability.IsAvailable);
        Assert.Single(await db.HotelAuditLogs.Where(log =>
            log.EntityName == nameof(GuestBooking) &&
            log.EntityId == booking.Id.ToString() &&
            log.Action == "ReservationNoShow").ToListAsync());
        Assert.NotNull(await reservations.NoShowAsync(booking.Id, "NightAuditor"));
    }

    [Fact]
    public async Task Refund_IsPendingUntilProviderConfirmsAndCannotExceedCapture()
    {
        var (db, connection, payments, intent, _) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var paid = await payments.ApplyCaptureAsync(intent.ProviderOrderId,
            "CF-PAY-REFUND", 5600m, "INR");
        Assert.Null(await new ReservationService(db).CancelAsync(
            paid.GuestBookingId!.Value, "Guest cancelled"));
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        db.PaymentWebhookInbox.Add(new PaymentWebhookInbox
        {
            Id = "refund-review-event",
            OrderId = intent.ProviderOrderId,
            PaymentReference = capture.ProviderPaymentId,
            PaymentStatus = "SUCCESS",
            ProcessingStatus = "ReviewRequired"
        });
        await db.SaveChangesAsync();
        var handler = new RefundGatewayHandler();
        var gateway = new CashfreePaymentService(new HttpClient(handler),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, RefundsEnabled = true,
                ClientId = "CF_TEST", ClientSecret = "test-secret"
            }));
        var refunds = new ReservationRefundService(db, gateway,
            new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        Assert.NotNull((await refunds.RequestAsync(capture.Id, intent.PropertyId + 1,
            5600m, "Cross-property refund attempt", "Manager")).Error);
        Assert.Empty(await db.ReservationRefunds.ToListAsync());
        var requested = await refunds.RequestAsync(capture.Id, intent.PropertyId,
            5600m, "Approved guest cancellation", "Manager");
        Assert.Null(requested.Error);
        Assert.Equal(ReservationRefund.Pending, requested.Refund!.Status);
        Assert.Equal(ReservationPaymentCapture.Applied, capture.Status);
        Assert.Equal(1, handler.CreateCount);
        Assert.NotNull((await refunds.RequestAsync(capture.Id, intent.PropertyId,
            1m, "Duplicate refund request", "Manager")).Error);
        Assert.NotNull((await refunds.RefreshAsync(requested.Refund.Id, intent.PropertyId + 1)).Error);

        var settled = await refunds.RefreshAsync(requested.Refund.Id, intent.PropertyId);
        Assert.Null(settled.Error);
        Assert.Equal(ReservationRefund.Success, settled.Refund!.Status);
        Assert.Equal(ReservationPaymentCapture.Refunded, capture.Status);
        Assert.Equal(string.Empty, capture.ReviewReason);
        Assert.Equal("Refunded", (await db.GuestBookings.SingleAsync()).PaymentStatus);
        Assert.Equal("Processed", (await db.PaymentWebhookInbox.SingleAsync()).ProcessingStatus);
        Assert.NotNull((await refunds.RequestAsync(capture.Id, intent.PropertyId,
            1m, "Another refund request", "Manager")).Error);
        Assert.Equal(1, handler.ReadCount);
    }

    [Fact]
    public async Task Refund_MismatchedProviderResponseStaysInReview()
    {
        var (db, connection, payments, intent, _) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        await payments.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-REFUND", 5600m, "INR");
        var booking = await db.GuestBookings.SingleAsync();
        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        var handler = new RefundGatewayHandler { MismatchAmount = true };
        var gateway = new CashfreePaymentService(new HttpClient(handler),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, RefundsEnabled = true,
                ClientId = "CF_TEST", ClientSecret = "test-secret"
            }));
        var refunds = new ReservationRefundService(db, gateway,
            new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        var result = await refunds.RequestAsync(capture.Id, intent.PropertyId,
            5600m, "Approved guest cancellation", "Manager");

        Assert.NotNull(result.Error);
        Assert.Equal(ReservationRefund.ReviewRequired, result.Refund!.Status);
        Assert.Equal(ReservationPaymentCapture.Applied, capture.Status);
        Assert.Equal("Paid", booking.PaymentStatus);
    }

    [Fact]
    public async Task PartialRefund_LeavesBalanceForLaterDecision()
    {
        var (db, connection, payments, intent, _) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        await payments.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-REFUND", 5600m, "INR");
        var booking = await db.GuestBookings.SingleAsync();
        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        var handler = new RefundGatewayHandler();
        var gateway = new CashfreePaymentService(new HttpClient(handler),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, RefundsEnabled = true,
                ClientId = "CF_TEST", ClientSecret = "test-secret"
            }));
        var refunds = new ReservationRefundService(db, gateway,
            new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        var first = await refunds.RequestAsync(capture.Id, intent.PropertyId,
            3000m, "Partial refund under terms", "Manager");
        Assert.Null((await refunds.RefreshAsync(first.Refund!.Id, intent.PropertyId)).Error);
        Assert.Equal(ReservationPaymentCapture.Applied, capture.Status);
        Assert.Contains("2,600", capture.ReviewReason);
        Assert.NotNull((await refunds.RequestAsync(capture.Id, intent.PropertyId,
            2601m, "Exceeds remaining balance", "Manager")).Error);

        var second = await refunds.RequestAsync(capture.Id, intent.PropertyId,
            2600m, "Remaining refund approved", "Manager");
        Assert.Null(second.Error);
        Assert.Null((await refunds.RefreshAsync(second.Refund!.Id, intent.PropertyId)).Error);
        Assert.Equal(ReservationPaymentCapture.Refunded, capture.Status);
        Assert.Equal(2, await db.ReservationRefunds.CountAsync());
    }

    [Fact]
    public async Task Refunds_AreDisabledUntilSeparatelyConfigured()
    {
        var (db, connection, payments, intent, _) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        await payments.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-REFUND", 5600m, "INR");
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        var gateway = new CashfreePaymentService(new HttpClient(),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, ClientId = "CF_TEST", ClientSecret = "test-secret"
            }));
        var refunds = new ReservationRefundService(db, gateway,
            new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));

        Assert.NotNull((await refunds.RequestAsync(capture.Id, intent.PropertyId,
            5600m, "Approved guest cancellation", "Manager")).Error);
        Assert.Empty(await db.ReservationRefunds.ToListAsync());
    }

    [Fact]
    public async Task SignedWebhook_ConfirmsReservationAndIgnoresRepeatDelivery()
    {
        var (db, connection, service, intent, _) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var gateway = new CashfreePaymentService(new HttpClient(), Options.Create(new CashfreeOptions
        {
            Enabled = true, ClientId = "CF_TEST", ClientSecret = "test-secret"
        }));
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var controller = new PaymentWebhookController(
            db, new BillingService(db, new TaxService(), audit), gateway,
            audit, reservationPayments: service);
        var payload = JsonSerializer.Serialize(new
        {
            type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = intent.ProviderOrderId, order_amount = 5600m, order_currency = "INR" },
                payment = new { payment_status = "SUCCESS", payment_amount = 5600m, cf_payment_id = "CF-RES-PAY-1" }
            }
        });
        const string timestamp = "1726900000";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("test-secret"));
        var context = new DefaultHttpContext();
        context.Request.Headers["x-webhook-timestamp"] = timestamp;
        context.Request.Headers["x-webhook-signature"] = Convert.ToBase64String(
            hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + payload)));
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        Assert.IsType<OkObjectResult>(await controller.HandleCashfreeWebhook());
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        Assert.IsType<OkObjectResult>(await controller.HandleCashfreeWebhook());

        Assert.Single(await db.GuestBookings.ToListAsync());
        Assert.Single(await db.ReservationPaymentCaptures.ToListAsync());
        Assert.Equal("Processed", (await db.PaymentWebhookInbox.SingleAsync()).ProcessingStatus);
    }

    [Fact]
    public async Task PrepaidReservation_CheckInCreditsCapturedAmount()
    {
        var (db, connection, service, intent, hold) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var capture = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-CHECKIN", 5600m, "INR");
        Assert.True(capture.Applied);
        var pendingAmendment = new ReservationAmendmentRequest
        {
            PropertyId = hold.PropertyId, BookingId = capture.GuestBookingId!.Value,
            CaptureId = (await db.ReservationPaymentCaptures.SingleAsync()).Id,
            OriginalQuoteJson = hold.QuoteSnapshotJson,
            ProposedQuoteJson = hold.QuoteSnapshotJson,
            OriginalTotal = 5600m, ProposedTotal = 5600m,
            RequestedBy = "Manager"
        };
        db.ReservationAmendmentRequests.Add(pendingAmendment);
        db.RoomOperations.Add(new RoomOperation { RoomId = 801, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var stay = new CheckIn
        {
            PropertyId = hold.PropertyId, RoomId = 801,
            GuestName = "Payment Guest", MobileNo = "9999999999",
            Email = "guest@example.com", IdentityProof = "Passport",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = 2, BoardPlan = "CP"
        };
        var checkIn = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);
        var error = await checkIn.CheckInAsync(stay, "FrontDesk", capture.GuestBookingId);

        Assert.Null(error);
        Assert.Equal("EP", stay.BoardPlan);
        Assert.Equal(0, stay.IncludedAdultBreakfastCovers);
        Assert.Equal(5600m, stay.AdvancePaid);
        Assert.Equal(5600m, (await db.Folios.SingleAsync()).AdvancePaid);
        Assert.Equal(5600m, (await db.FolioItems.SingleAsync()).NetAmount);
        Assert.Equal(ReservationAmendmentRequest.Superseded, pendingAmendment.Status);
    }

    [Fact]
    public async Task PrepaidEnhancement_PostsQuotedAmountAtCheckIn()
    {
        var (db, connection, service, intent, hold) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var quote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!;
        quote.EnhancementsSubTotal = 400m;
        quote.EnhancementsTaxAmount = 72m;
        quote.SubTotal = 5400m;
        quote.TaxAmount = 672m;
        quote.GrandTotal = 6072m;
        quote.Enhancements.Add(new BookingQuoteEnhancement
        {
            PropertyBookingEnhancementId = 91,
            Code = "BREAKFAST_PKG", DisplayName = "Breakfast",
            Quantity = 1, BasePrice = 400m, TaxAmount = 72m,
            GrandTotal = 472m, IsGuaranteed = true,
            OperationalHandoffType = "None"
        });
        quote.Enhancements.Add(new BookingQuoteEnhancement
        {
            PropertyBookingEnhancementId = 92,
            Code = "SPA_EXPERIENCE", DisplayName = "Spa request",
            Quantity = 1, BasePrice = 1000m, TaxAmount = 180m,
            GrandTotal = 1180m, IsGuaranteed = false,
            OperationalHandoffType = "Spa"
        });
        hold.QuotedTotal = quote.GrandTotal;
        hold.QuoteSnapshotJson = JsonSerializer.Serialize(quote);
        intent.Amount = quote.GrandTotal;
        await db.SaveChangesAsync();

        var capture = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-ADDON", 6072m, "INR");
        Assert.True(capture.Applied);
        db.RoomOperations.Add(new RoomOperation { RoomId = 801, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();
        var stay = new CheckIn
        {
            PropertyId = hold.PropertyId, RoomId = 801,
            GuestName = "Payment Guest", MobileNo = "9999999999",
            Email = "guest@example.com", IdentityProof = "Passport",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = 2
        };
        var checkIn = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);

        Assert.Null(await checkIn.CheckInAsync(stay, "FrontDesk", capture.GuestBookingId));
        Assert.Equal(6072m, stay.AdvancePaid);
        Assert.Equal(2, stay.IncludedAdultBreakfastCovers);
        Assert.Equal(6072m, (await db.FolioItems.ToListAsync()).Sum(item => item.NetAmount));
        Assert.Equal(2, await db.FolioItems.CountAsync());
    }

    [Fact]
    public async Task PrepaidReservation_RejectsGuestCountChangedAtCheckIn()
    {
        var (db, connection, service, intent, hold) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var capture = await service.ApplyCaptureAsync(intent.ProviderOrderId, "CF-PAY-COUNT", 5600m, "INR");
        Assert.True(capture.Applied);
        db.RoomOperations.Add(new RoomOperation { RoomId = 801, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var stay = new CheckIn
        {
            PropertyId = hold.PropertyId, RoomId = 801,
            GuestName = "Payment Guest", MobileNo = "9999999999",
            Email = "guest@example.com", IdentityProof = "Passport",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = 1
        };
        var checkIn = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);

        Assert.Contains("guest count", await checkIn.CheckInAsync(stay, "FrontDesk", capture.GuestBookingId));
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [Fact]
    public async Task PrepaidCheckIn_UsesNetCaptureAfterVerifiedPartialRefund()
    {
        var (db, connection, payments, intent, hold) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var result = await payments.ApplyCaptureAsync(intent.ProviderOrderId,
            "CF-PAY-NET-REFUND", 5600m, "INR");
        var booking = await db.GuestBookings.SingleAsync();
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        var refund = new ReservationRefund
        {
            CaptureId = capture.Id, PropertyId = hold.PropertyId,
            ProviderOrderId = intent.ProviderOrderId,
            ProviderRefundId = "RF-NET-CHECKIN", Amount = 1000m,
            Currency = "INR", Status = ReservationRefund.Pending
        };
        db.ReservationRefunds.Add(refund);
        db.RoomOperations.Add(new RoomOperation
        {
            RoomId = 801, CleaningStatus = CleaningStatus.Clean
        });
        await db.SaveChangesAsync();
        var stay = new CheckIn
        {
            PropertyId = hold.PropertyId, RoomId = 801,
            GuestName = booking.GuestName, MobileNo = booking.MobileNo,
            Email = booking.Email, IdentityProof = "Passport",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = booking.Adults
        };
        var checkIn = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);
        Assert.Contains("Finance review", await checkIn.CheckInAsync(
            stay, "FrontDesk", result.GuestBookingId), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.CheckIns.ToListAsync());

        refund.Status = ReservationRefund.Success;
        var quote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!;
        quote.NightlyRoomTariff = 4000m;
        quote.RoomSubTotal = 4000m;
        quote.SubTotal = 4000m;
        quote.GrandTotal = 4600m;
        hold.QuotedTotal = 4600m;
        hold.QuoteSnapshotJson = JsonSerializer.Serialize(quote);
        booking.SubTotal = 4000m;
        booking.GrandTotal = 4600m;
        await db.SaveChangesAsync();

        Assert.Null(await checkIn.CheckInAsync(stay, "FrontDesk", result.GuestBookingId));
        Assert.Equal(4600m, stay.AdvancePaid);
        Assert.Equal(4600m, (await db.Folios.SingleAsync()).AdvancePaid);
    }

    [Fact]
    public async Task PayAtHotelBooking_PostsGuaranteedEnhancementButNotRequestedService()
    {
        var (db, connection, _, _, hold) = await SetupAsync();
        await using var __ = connection;
        await using var ___ = db;
        var quote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!;
        quote.EnhancementsSubTotal = 400m;
        quote.EnhancementsTaxAmount = 72m;
        quote.SubTotal = 5400m;
        quote.TaxAmount = 672m;
        quote.GrandTotal = 6072m;
        quote.Enhancements.Add(new BookingQuoteEnhancement
        {
            PropertyBookingEnhancementId = 91, Code = "BREAKFAST_PKG",
            DisplayName = "Breakfast", Quantity = 1, BasePrice = 400m,
            TaxAmount = 72m, GrandTotal = 472m, IsGuaranteed = true
        });
        quote.Enhancements.Add(new BookingQuoteEnhancement
        {
            PropertyBookingEnhancementId = 92, Code = "SPA_EXPERIENCE",
            DisplayName = "Spa request", Quantity = 1, BasePrice = 1000m,
            TaxAmount = 180m, GrandTotal = 1180m, IsGuaranteed = false
        });
        var booking = new GuestBooking
        {
            PropertyId = hold.PropertyId, RoomCategoryId = quote.RoomCategoryId,
            RoomName = quote.CategoryName, GuestName = "Pay at hotel Guest",
            MobileNo = "9999999999", Email = "guest@example.com",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = 2, Status = BookingStatus.Confirmed,
            Source = ReservationSource.DirectWeb,
            PaymentGuaranteeType = "PayAtHotel", PaymentStatus = "PendingGuarantee",
            SubTotal = quote.SubTotal, TaxAmount = quote.TaxAmount,
            EnhancementsTotal = 472m, GrandTotal = quote.GrandTotal
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        hold.Status = InventoryHold.Consumed;
        hold.GuestBookingId = booking.Id;
        hold.QuotedTotal = quote.GrandTotal;
        hold.QuoteSnapshotJson = JsonSerializer.Serialize(quote);
        foreach (var line in quote.Enhancements)
            db.BookingEnhancementSnapshots.Add(line.ToBookingSnapshot(booking.Id));
        db.RoomOperations.Add(new RoomOperation { RoomId = 801, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var stay = new CheckIn
        {
            PropertyId = hold.PropertyId, RoomId = 801,
            GuestName = booking.GuestName, MobileNo = booking.MobileNo,
            Email = booking.Email, IdentityProof = "Passport",
            CheckInDate = hold.CheckInDate, CheckOutDate = hold.CheckOutDate,
            Adults = 2, TotalAmount = 5000m
        };
        var checkIn = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);

        hold.QuotedTotal = 6000m;
        await db.SaveChangesAsync();
        Assert.Contains("quote needs review", await checkIn.CheckInAsync(stay, "FrontDesk", booking.Id));
        Assert.Empty(await db.CheckIns.ToListAsync());
        hold.QuotedTotal = quote.GrandTotal;
        await db.SaveChangesAsync();

        Assert.Null(await checkIn.CheckInAsync(stay, "FrontDesk", booking.Id));
        Assert.Equal(6072m, stay.TotalAmount);
        Assert.Equal(0m, stay.AdvancePaid);
        Assert.Equal(2, stay.IncludedAdultBreakfastCovers);
        var items = await db.FolioItems.ToListAsync();
        Assert.Equal(2, items.Count);
        Assert.Equal(6072m, items.Sum(item => item.NetAmount));
        Assert.DoesNotContain(items, item => item.Description == "Spa request");
    }
}
