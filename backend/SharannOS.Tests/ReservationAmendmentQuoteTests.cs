using System.Text.Json;
using System.Net;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace SharannOS.Tests;

public class ReservationAmendmentQuoteTests
{
    private sealed class RefundHandler : HttpMessageHandler
    {
        public bool MismatchAmount { get; set; }
        public int Posts { get; private set; }
        public int Reads { get; private set; }
        private string refundId = string.Empty;
        private decimal amount;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                Posts++;
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                refundId = body.RootElement.GetProperty("refund_id").GetString()!;
                amount = body.RootElement.GetProperty("refund_amount").GetDecimal();
            }
            else Reads++;
            var parts = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var orderId = parts[Array.IndexOf(parts, "orders") + 1];
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    order_id = orderId, refund_id = refundId,
                    cf_refund_id = $"CF-{refundId}", cf_payment_id = "PAY-AMEND-REFUND",
                    refund_amount = MismatchAmount ? amount + 1m : amount,
                    refund_currency = "INR",
                    refund_status = request.Method == HttpMethod.Post ? "PENDING" : "SUCCESS",
                    refund_arn = request.Method == HttpMethod.Post ? null : "ARN-AMEND"
                }))
            };
        }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Connection,
        ReservationAmendmentQuoteService Service, GuestBooking Booking, InventoryHold Hold, RoomCategory Category)> SetupAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var tenant = new Tenant { TenantCode = "QUOTE", Name = "Quote Test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "QTE", Name = "Quote Hotel" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var category = new RoomCategory
        {
            PropertyId = property.Id, CategoryName = "Suite", ShortCode = "STE",
            BasePrice = 5000m, MaxAdults = 3, MaxChildren = 2, IsActive = true
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.AddRange(
            new Room { ID = 911, PropertyId = property.Id, RoomCategoryId = category.Id, Name = "911", Status = 1 },
            new Room { ID = 912, PropertyId = property.Id, RoomCategoryId = category.Id, Name = "912", Status = 1 });
        var arrival = DateTime.Today.AddDays(5);
        var booking = new GuestBooking
        {
            PropertyId = property.Id, RoomCategoryId = category.Id,
            RoomName = category.CategoryName, GuestName = "Prepaid Guest", MobileNo = "9000000099",
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1), Adults = 2,
            Status = BookingStatus.Confirmed, PaymentGuaranteeType = "CashfreePayNow",
            PaymentStatus = "Paid", SubTotal = 5100m, TaxAmount = 618m,
            EnhancementsTotal = 118m, GrandTotal = 5718m
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        var original = new BookingQuoteSnapshot
        {
            PropertyId = property.Id, RoomCategoryId = category.Id, CategoryName = category.CategoryName,
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1), Adults = 2, Children = 0,
            NightlyRoomTariff = 5000m, RoomSubTotal = 5000m, RoomTaxAmount = 600m,
            EnhancementsSubTotal = 100m, EnhancementsTaxAmount = 18m,
            SubTotal = 5100m, TaxAmount = 618m, GrandTotal = 5718m,
            CancellationTerms = "Accepted cancellation terms",
            Enhancements =
            [
                new BookingQuoteEnhancement
                {
                    Code = "BREAKFAST", PricingType = BookingEnhancementPricingType.PerNight,
                    UnitPrice = 100m, Quantity = 1, NightsCount = 1, GuestsCount = 2,
                    BasePrice = 100m, TaxRate = .18m, TaxAmount = 18m,
                    GrandTotal = 118m, IsGuaranteed = true
                },
                new BookingQuoteEnhancement
                {
                    Code = "REQUEST", PricingType = BookingEnhancementPricingType.PerNight,
                    UnitPrice = 50m, Quantity = 1, NightsCount = 1, GuestsCount = 2,
                    BasePrice = 50m, TaxRate = .18m, TaxAmount = 9m,
                    GrandTotal = 59m, IsGuaranteed = false
                }
            ]
        };
        var hold = new InventoryHold
        {
            PropertyId = property.Id, RoomCategoryId = category.Id, GuestBookingId = booking.Id,
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1), Status = InventoryHold.Consumed,
            QuotedTotal = original.GrandTotal, QuoteSnapshotJson = JsonSerializer.Serialize(original)
        };
        db.InventoryHolds.Add(hold);
        await db.SaveChangesAsync();
        return (db, connection, new ReservationAmendmentQuoteService(db,
            new RoomAvailabilityService(db), new TaxService()), booking, hold, category);
    }

    [Fact]
    public async Task Preview_RepricesSavedAddOnsAndLeavesPaidBookingUntouched()
    {
        var (db, connection, service, booking, hold, category) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var originalJson = hold.QuoteSnapshotJson;

        var (preview, error) = await service.PreviewAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1), category.Id, 2, 0);

        Assert.Null(error);
        Assert.NotNull(preview);
        Assert.Equal(11436m, preview.Proposed.GrandTotal);
        Assert.Equal(5718m, preview.Difference);
        Assert.Equal(200m, preview.Proposed.EnhancementsSubTotal);
        Assert.Equal(2, preview.Proposed.Enhancements.Count);
        Assert.Equal(booking.CheckInDate.AddDays(1), booking.CheckOutDate);
        Assert.Equal(5718m, booking.GrandTotal);
        Assert.Equal(originalJson, hold.QuoteSnapshotJson);
    }

    [Fact]
    public async Task Preview_DeniesForeignHotelAndSoldOutDates()
    {
        var (db, connection, service, booking, _, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var arrival = booking.CheckOutDate.AddDays(2);
        var foreign = await service.PreviewAsync(booking.PropertyId + 1, booking.Id,
            arrival, arrival.AddDays(1), category.Id, 2, 0);
        Assert.Null(foreign.Quote);
        Assert.Contains("not found", foreign.Error, StringComparison.OrdinalIgnoreCase);

        for (var i = 0; i < 2; i++)
            db.GuestBookings.Add(new GuestBooking
            {
                PropertyId = booking.PropertyId, RoomCategoryId = category.Id,
                GuestName = $"Other {i}", MobileNo = $"900000000{i}",
                CheckInDate = arrival, CheckOutDate = arrival.AddDays(1),
                Status = BookingStatus.Confirmed
            });
        await db.SaveChangesAsync();

        var soldOut = await service.PreviewAsync(booking.PropertyId, booking.Id,
            arrival, arrival.AddDays(1), category.Id, 2, 0);
        Assert.Null(soldOut.Quote);
        Assert.NotNull(soldOut.Error);
        Assert.Equal(booking.CheckInDate.AddDays(1), booking.CheckOutDate);
    }

    [Fact]
    public async Task Preview_ShowsPotentialRefundAndRejectsStaleAcceptedQuote()
    {
        var (db, connection, service, booking, hold, _) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var lessExpensive = new RoomCategory
        {
            PropertyId = booking.PropertyId, CategoryName = "Standard", ShortCode = "STD",
            BasePrice = 3000m, MaxAdults = 2, MaxChildren = 1, IsActive = true
        };
        db.RoomCategories.Add(lessExpensive);
        await db.SaveChangesAsync();
        db.Room.Add(new Room
        {
            ID = 913, PropertyId = booking.PropertyId, RoomCategoryId = lessExpensive.Id,
            Name = "913", Status = 1
        });
        await db.SaveChangesAsync();

        var (preview, error) = await service.PreviewAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, lessExpensive.Id, 2, 0);
        Assert.Null(error);
        Assert.NotNull(preview);
        Assert.Equal(3478m, preview.Proposed.GrandTotal);
        Assert.Equal(-2240m, preview.Difference);

        booking.GrandTotal = 1m;
        await db.SaveChangesAsync();
        var stale = await service.PreviewAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, lessExpensive.Id, 2, 0);
        Assert.Null(stale.Quote);
        Assert.Contains("Finance review", stale.Error, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(hold.QuoteSnapshotJson);
    }

    [Fact]
    public async Task FinanceRequest_IsIdempotentAndKeepsPaidReservationUntouched()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var service = MakeRequestService(db, quotes);
        await AddPaidCaptureAsync(db, booking, hold);

        var arrival = booking.CheckInDate;
        var departure = booking.CheckOutDate.AddDays(1);
        var first = await service.CreateAsync(booking.PropertyId, booking.Id, arrival,
            departure, category.Id, 2, 0, 11436m, "Manager A");
        var retry = await service.CreateAsync(booking.PropertyId, booking.Id, arrival,
            departure, category.Id, 2, 0, 11436m, "Manager A");

        Assert.Null(first.Error);
        Assert.Equal(first.Request?.Id, retry.Request?.Id);
        Assert.Single(await db.ReservationAmendmentRequests.ToListAsync());
        Assert.Equal(ReservationAmendmentRequest.PendingFinance, first.Request?.Status);
        Assert.Equal(booking.CheckInDate.AddDays(1), booking.CheckOutDate);
        Assert.Equal(5718m, booking.GrandTotal);
        Assert.Equal(hold.QuoteSnapshotJson, first.Request?.OriginalQuoteJson);
    }

    [Fact]
    public async Task FinanceRequest_RejectsWrongPropertyPriceAndUnverifiedPayment()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var service = MakeRequestService(db, quotes);
        var departure = booking.CheckOutDate.AddDays(1);

        Assert.NotNull((await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, departure, category.Id, 2, 0, 11436m, "Manager A")).Error);
        await AddPaidCaptureAsync(db, booking, hold);
        Assert.Contains("Choose a change", (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, category.Id, 2, 0,
            5718m, "Manager A")).Error!, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await service.CreateAsync(booking.PropertyId + 1, booking.Id,
            booking.CheckInDate, departure, category.Id, 2, 0, 11436m, "Manager A")).Error);
        Assert.Contains("price changed", (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, departure, category.Id, 2, 0, 1m, "Manager A")).Error!,
            StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.ReservationAmendmentRequests.ToListAsync());
    }

    [Fact]
    public async Task FinanceDecline_IsScopedAndAllowsFreshRequest()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var service = MakeRequestService(db, quotes);
        await AddPaidCaptureAsync(db, booking, hold);
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1),
            category.Id, 2, 0, 11436m, "Manager A")).Request!;

        Assert.NotNull(await service.DeclineAsync(request.Id, booking.PropertyId + 1,
            "Wrong hotel review", "Finance B"));
        Assert.NotNull(await service.DeclineAsync(request.Id, booking.PropertyId,
            "short", "Finance A"));
        Assert.Null(await service.DeclineAsync(request.Id, booking.PropertyId,
            "Guest does not accept the new rate", "Finance A"));
        Assert.NotNull(await service.DeclineAsync(request.Id, booking.PropertyId,
            "Repeated decline of same request", "Finance A"));
        var replacement = await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1),
            category.Id, 2, 0, 11436m, "Manager A");
        Assert.Null(replacement.Error);
        Assert.NotEqual(request.Id, replacement.Request?.Id);
        Assert.Equal(2, await db.ReservationAmendmentRequests.CountAsync());
    }

    [Fact]
    public async Task FinanceReview_FlagsChangedRatePaymentAndAvailability()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var service = MakeRequestService(db, quotes);
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1),
            category.Id, 2, 0, 11436m, "Manager A")).Request!;
        Assert.Null(await service.GetReviewWarningAsync(request));

        category.BasePrice = 6000m;
        await db.SaveChangesAsync();
        Assert.Contains("fresh quote", (await service.GetReviewWarningAsync(request))!,
            StringComparison.OrdinalIgnoreCase);
        category.BasePrice = 5000m;
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        capture.Status = ReservationPaymentCapture.NeedsReview;
        await db.SaveChangesAsync();
        Assert.Contains("payment", (await service.GetReviewWarningAsync(request))!,
            StringComparison.OrdinalIgnoreCase);
        capture.Status = ReservationPaymentCapture.Applied;
        db.GuestBookings.AddRange(
            new GuestBooking
            {
                PropertyId = booking.PropertyId, RoomCategoryId = category.Id,
                GuestName = "Other A", MobileNo = "9000000001",
                CheckInDate = booking.CheckOutDate,
                CheckOutDate = booking.CheckOutDate.AddDays(1),
                Status = BookingStatus.Confirmed
            },
            new GuestBooking
            {
                PropertyId = booking.PropertyId, RoomCategoryId = category.Id,
                GuestName = "Other B", MobileNo = "9000000002",
                CheckInDate = booking.CheckOutDate,
                CheckOutDate = booking.CheckOutDate.AddDays(1),
                Status = BookingStatus.Confirmed
            });
        await db.SaveChangesAsync();
        Assert.NotNull(await service.GetReviewWarningAsync(request));
        Assert.Equal(ReservationAmendmentRequest.PendingFinance, request.Status);
        Assert.Equal(5718m, booking.GrandTotal);
    }

    [Fact]
    public async Task FinanceAppliesUnchangedTotalOnlyAfterRevalidation()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var original = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!;
        original.Enhancements = [];
        original.EnhancementsSubTotal = 0;
        original.EnhancementsTaxAmount = 0;
        original.SubTotal = original.RoomSubTotal;
        original.TaxAmount = original.RoomTaxAmount;
        original.GrandTotal = original.SubTotal + original.TaxAmount;
        hold.QuoteSnapshotJson = JsonSerializer.Serialize(original);
        hold.QuotedTotal = original.GrandTotal;
        booking.SubTotal = original.SubTotal;
        booking.TaxAmount = original.TaxAmount;
        booking.EnhancementsTotal = 0;
        booking.GrandTotal = original.GrandTotal;
        booking.RoomId = 911;
        booking.AssignedRoomId = 911;
        booking.AssignedRoomName = "911";
        await db.SaveChangesAsync();
        await AddPaidCaptureAsync(db, booking, hold);
        var service = MakeRequestService(db, quotes);
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, category.Id, 1, 0,
            original.GrandTotal, "Manager A")).Request!;

        Assert.NotNull(await service.ApplyNoBalanceChangeAsync(request.Id,
            booking.PropertyId + 1, "Finance B"));
        Assert.Equal(2, booking.Adults);
        category.BasePrice = 6000m;
        await db.SaveChangesAsync();
        Assert.NotNull(await service.ApplyNoBalanceChangeAsync(request.Id,
            booking.PropertyId, "Finance A"));
        Assert.Equal(ReservationAmendmentRequest.PendingFinance, request.Status);
        category.BasePrice = 5000m;
        await db.SaveChangesAsync();

        Assert.Null(await service.ApplyNoBalanceChangeAsync(request.Id,
            booking.PropertyId, "Finance A"));
        Assert.Equal(ReservationAmendmentRequest.Applied, request.Status);
        Assert.Equal(1, booking.Adults);
        Assert.Null(booking.RoomId);
        Assert.Null(booking.AssignedRoomId);
        Assert.Equal(1, JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!.Adults);
        Assert.Equal(original.GrandTotal, booking.GrandTotal);
        Assert.Equal(original.GrandTotal, hold.QuotedTotal);
        Assert.Equal(InventoryHold.Consumed, hold.Status);
        Assert.NotNull(await service.ApplyNoBalanceChangeAsync(request.Id,
            booking.PropertyId, "Finance A"));
        Assert.Single(await db.HotelAuditLogs.Where(log =>
            log.Action == "AmendmentAppliedWithoutBalanceChange").ToListAsync());
    }

    [Fact]
    public async Task FinanceCannotApplyPriceDifferenceWithoutSettlement()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var service = MakeRequestService(db, quotes);
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1), category.Id,
            2, 0, 11436m, "Manager A")).Request!;

        Assert.Contains("price difference", (await service.ApplyNoBalanceChangeAsync(
            request.Id, booking.PropertyId, "Finance A"))!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ReservationAmendmentRequest.PendingFinance, request.Status);
        Assert.Equal(5718m, booking.GrandTotal);
        Assert.Equal(booking.CheckOutDate, hold.CheckOutDate);
    }

    [Fact]
    public async Task FinanceKeepsEqualPriceAddOnRequestForServiceReview()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var service = MakeRequestService(db, quotes);
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, category.Id,
            1, 0, 5718m, "Manager A")).Request!;

        Assert.Contains("add-ons", (await service.ApplyNoBalanceChangeAsync(
            request.Id, booking.PropertyId, "Finance A"))!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ReservationAmendmentRequest.PendingFinance, request.Status);
        Assert.Equal(2, booking.Adults);
        Assert.Equal(hold.QuoteSnapshotJson, request.OriginalQuoteJson);
    }

    [Fact]
    public async Task FinanceReview_UsesNetPaidAmountAfterPriorRefund()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        capture.Amount += 100m;
        var intent = await db.ReservationPaymentIntents.SingleAsync();
        intent.Amount += 100m;
        db.ReservationRefunds.Add(new ReservationRefund
        {
            CaptureId = capture.Id, PropertyId = booking.PropertyId,
            ProviderOrderId = intent.ProviderOrderId,
            ProviderRefundId = "RF-PRIOR-AMENDMENT", Amount = 100m,
            Currency = "INR", Status = ReservationRefund.Success
        });
        await db.SaveChangesAsync();
        var service = MakeRequestService(db, quotes);

        var result = await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate.AddDays(1),
            category.Id, 2, 0, 11436m, "Manager A");
        Assert.Null(result.Error);
        Assert.Null(await service.GetReviewWarningAsync(result.Request!));
        Assert.Equal(5718m, booking.GrandTotal);

        var refund = await db.ReservationRefunds.SingleAsync();
        refund.Status = ReservationRefund.Pending;
        await db.SaveChangesAsync();
        Assert.Contains("payment", (await service.GetReviewWarningAsync(result.Request!))!,
            StringComparison.OrdinalIgnoreCase);
        refund.Status = ReservationRefund.Success;
        refund.PropertyId = booking.PropertyId + 1;
        await db.SaveChangesAsync();
        Assert.Contains("payment", (await service.GetReviewWarningAsync(result.Request!))!,
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task FinanceRefund_AppliesOnlyAfterProviderSuccessAndAvailableInventory(
        bool sellOut, bool providerMismatch)
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        var original = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)!;
        original.Enhancements = [];
        original.EnhancementsSubTotal = 0;
        original.EnhancementsTaxAmount = 0;
        original.SubTotal = original.RoomSubTotal;
        original.TaxAmount = original.RoomTaxAmount;
        original.GrandTotal = 5600m;
        hold.QuotedTotal = 5600m;
        hold.QuoteSnapshotJson = JsonSerializer.Serialize(original);
        booking.SubTotal = 5000m;
        booking.TaxAmount = 600m;
        booking.EnhancementsTotal = 0;
        booking.GrandTotal = 5600m;
        var cheaper = new RoomCategory
        {
            PropertyId = booking.PropertyId, CategoryName = "Standard",
            ShortCode = "STD", BasePrice = 3000m,
            MaxAdults = 2, MaxChildren = 1, IsActive = true
        };
        db.RoomCategories.Add(cheaper);
        await db.SaveChangesAsync();
        db.Room.Add(new Room
        {
            ID = 913, PropertyId = booking.PropertyId,
            RoomCategoryId = cheaper.Id, Name = "913", Status = 1
        });
        await db.SaveChangesAsync();
        await AddPaidCaptureAsync(db, booking, hold);
        var capture = await db.ReservationPaymentCaptures.SingleAsync();
        capture.ProviderPaymentId = "PAY-AMEND-REFUND";
        var intent = await db.ReservationPaymentIntents.SingleAsync();
        intent.ProviderAccountId = "TEST-MERCHANT";
        await db.SaveChangesAsync();
        var handler = new RefundHandler { MismatchAmount = providerMismatch };
        var gateway = new CashfreePaymentService(new HttpClient(handler),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, RefundsEnabled = true,
                ClientId = "TEST-MERCHANT", ClientSecret = "test-secret"
            }));
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var service = new ReservationAmendmentRequestService(db, quotes, audit,
            new ReservationRefundService(db, gateway, audit), new RoomAvailabilityService(db));
        var request = (await service.CreateAsync(booking.PropertyId, booking.Id,
            booking.CheckInDate, booking.CheckOutDate, cheaper.Id, 2, 0,
            3360m, "Manager A")).Request!;

        Assert.NotNull((await service.StartRefundAsync(request.Id,
            booking.PropertyId + 1, "Finance B")).Error);
        Assert.Equal(0, handler.Posts);
        var started = await service.StartRefundAsync(request.Id, booking.PropertyId, "Finance A");
        if (providerMismatch)
        {
            Assert.NotNull(started.Error);
            Assert.Equal(ReservationAmendmentRequest.RefundReviewRequired, request.Status);
            Assert.Equal(ReservationRefund.ReviewRequired, started.Refund!.Status);
            Assert.Equal(5600m, booking.GrandTotal);
            Assert.Equal(1, handler.Posts);
            return;
        }
        Assert.Null(started.Error);
        Assert.Equal(ReservationRefund.Pending, started.Refund!.Status);
        Assert.Equal(ReservationAmendmentRequest.RefundPending, request.Status);
        Assert.Equal(5600m, booking.GrandTotal);
        Assert.Equal(category.Id, booking.RoomCategoryId);
        Assert.Equal(1, handler.Posts);
        Assert.NotNull((await service.StartRefundAsync(request.Id, booking.PropertyId, "Finance A")).Error);
        Assert.Contains("refund", (await new ReservationService(db).CancelAsync(
            booking.Id, "Guest cancelled", "Manager A"))!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Contains("settlement", (await new ReservationService(db).NoShowAsync(
            booking.Id, "Manager A"))!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);

        if (sellOut)
        {
            db.GuestBookings.Add(new GuestBooking
            {
                PropertyId = booking.PropertyId, RoomCategoryId = cheaper.Id,
                GuestName = "Other", MobileNo = "9000000001",
                CheckInDate = booking.CheckInDate, CheckOutDate = booking.CheckOutDate,
                Status = BookingStatus.Confirmed
            });
            await db.SaveChangesAsync();
        }
        var settled = await service.CheckRefundAsync(request.Id, booking.PropertyId);
        Assert.Equal(ReservationRefund.Success, settled.Refund!.Status);
        Assert.Equal(1, handler.Reads);
        if (sellOut)
        {
            Assert.NotNull(settled.Error);
            Assert.Equal(ReservationAmendmentRequest.RefundReviewRequired, request.Status);
            Assert.Equal(5600m, booking.GrandTotal);
            Assert.NotNull((await service.CreateAsync(booking.PropertyId, booking.Id,
                booking.CheckInDate, booking.CheckOutDate, cheaper.Id, 2, 0,
                3360m, "Manager A")).Error);
        }
        else
        {
            Assert.Null(settled.Error);
            Assert.Equal(ReservationAmendmentRequest.Applied, request.Status);
            Assert.Equal(3360m, booking.GrandTotal);
            Assert.Equal(cheaper.Id, booking.RoomCategoryId);
            Assert.Equal(3360m, hold.QuotedTotal);
            Assert.Equal(ReservationPaymentCapture.Applied, capture.Status);
            Assert.Equal(2240m, (await db.ReservationRefunds.SingleAsync()).Amount);
        }
        Assert.Equal(1, handler.Posts);
    }

    [Fact]
    public async Task FinanceRefund_RejectsDisabledGatewayBeforeCreatingRefund()
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var gateway = new CashfreePaymentService(new HttpClient(),
            Options.Create(new CashfreeOptions
            {
                Enabled = true, RefundsEnabled = false,
                ClientId = "TEST-MERCHANT", ClientSecret = "test-secret"
            }));
        var service = new ReservationAmendmentRequestService(db, quotes, audit,
            new ReservationRefundService(db, gateway, audit));

        Assert.NotNull((await service.StartRefundAsync("missing", booking.PropertyId,
            "Finance A")).Error);
        Assert.Empty(await db.ReservationRefunds.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminalReservation_SupersedesPendingFinanceRequest(bool noShow)
    {
        var (db, connection, quotes, booking, hold, category) = await SetupAsync();
        await using var disposeConnection = connection;
        await using var disposeDb = db;
        await AddPaidCaptureAsync(db, booking, hold);
        var request = (await MakeRequestService(db, quotes).CreateAsync(
            booking.PropertyId, booking.Id, booking.CheckInDate,
            booking.CheckOutDate.AddDays(1), category.Id, 2, 0,
            11436m, "Manager A")).Request!;

        var reservations = new ReservationService(db);
        if (noShow)
        {
            booking.CheckInDate = DateTime.Today;
            await db.SaveChangesAsync();
            Assert.Null(await reservations.NoShowAsync(booking.Id, "Night Auditor"));
        }
        else
            Assert.Null(await reservations.CancelAsync(booking.Id, "Guest cancelled", "Manager A"));

        Assert.Equal(ReservationAmendmentRequest.Superseded, request.Status);
        Assert.NotEmpty(request.ReviewNote);
        Assert.NotNull(request.ReviewedAtUtc);
        Assert.Equal(5718m, booking.GrandTotal);
    }

    private static ReservationAmendmentRequestService MakeRequestService(
        ApplicationDbContext db, ReservationAmendmentQuoteService quotes) =>
        new(db, quotes, new HotelAuditService(db,
            NullLogger<HotelAuditService>.Instance));

    private static async Task AddPaidCaptureAsync(
        ApplicationDbContext db, GuestBooking booking, InventoryHold hold)
    {
        var intent = new ReservationPaymentIntent
        {
            InventoryHoldId = hold.Id, PropertyId = booking.PropertyId,
            ProviderOrderId = $"TEST-{Guid.NewGuid():N}", ProviderAccountId = "TEST-MERCHANT",
            Amount = booking.GrandTotal, Currency = "INR", Status = ReservationPaymentIntent.Paid,
            GuestBookingId = booking.Id
        };
        db.ReservationPaymentIntents.Add(intent);
        db.ReservationPaymentCaptures.Add(new ReservationPaymentCapture
        {
            PaymentIntentId = intent.Id, GuestBookingId = booking.Id,
            ProviderPaymentId = $"PAY-{Guid.NewGuid():N}",
            Amount = booking.GrandTotal, Currency = "INR", Status = ReservationPaymentCapture.Applied
        });
        await db.SaveChangesAsync();
    }
}
