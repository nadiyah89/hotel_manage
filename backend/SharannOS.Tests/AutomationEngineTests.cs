using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Documents;
using Dotnetdashboard.Application.Automation.Email;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Automation.Outbox;
using Dotnetdashboard.Application.Automation.Templates;
using Dotnetdashboard.Application.Automation.WhatsApp;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class AutomationEngineTests
{
    private sealed class WaitingEmailSender : IHotelEmailSender
    {
        private readonly TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public bool IsConfigured => true;
        public string ProviderName => "Test";
        public Task Started => started.Task;
        public void Release() => release.TrySetResult(true);
        public async Task<EmailDeliveryResult> SendEmailAsync(EmailSendRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            started.TrySetResult(true);
            await release.Task.WaitAsync(cancellationToken);
            return EmailDeliveryResult.Succeeded("test-id");
        }
    }

    [Fact]
    public async Task Outbox_TwoWorkersClaimOneMessageOnlyOnce()
    {
        var dataSource = $"outbox-{Guid.NewGuid():N}";
        await using var firstConnection = new SqliteConnection($"DataSource={dataSource};Mode=Memory;Cache=Shared");
        await using var secondConnection = new SqliteConnection($"DataSource={dataSource};Mode=Memory;Cache=Shared");
        await firstConnection.OpenAsync();
        await secondConnection.OpenAsync();
        await using var firstDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(firstConnection).Options);
        await using var secondDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(secondConnection).Options);
        await firstDb.Database.EnsureCreatedAsync();
        var message = new CommunicationMessage
        {
            Channel = AutomationChannels.Email, Recipient = "guest@example.test",
            Subject = "Confirmation", Body = "Confirmed", Status = DeliveryStatus.Queued
        };
        firstDb.CommunicationMessages.Add(message);
        await firstDb.SaveChangesAsync();

        var sender = new WaitingEmailSender();
        var firstOutbox = new AutomationOutboxService(firstDb, sender, null!, null!,
            NullLogger<AutomationOutboxService>.Instance);
        var secondOutbox = new AutomationOutboxService(secondDb, sender, null!, null!,
            NullLogger<AutomationOutboxService>.Instance);
        var firstDelivery = firstOutbox.DeliverMessageAsync(message.Id);
        await sender.Started.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(await secondOutbox.DeliverMessageAsync(message.Id));
        sender.Release();
        Assert.True(await firstDelivery);
        Assert.Equal(1, sender.Calls);
        Assert.Equal(1, await firstDb.DeliveryAttempts.CountAsync(a => a.CommunicationMessageId == message.Id));
    }

    [Fact]
    public async Task Outbox_ClaimsQueuedMessageOnce_AndDoesNotReplaySentMessage()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        var message = new CommunicationMessage
        {
            PropertyId = 1, Channel = AutomationChannels.InApp, Recipient = "Staff",
            Subject = "Arrival", Body = "Room ready", Status = DeliveryStatus.Queued
        };
        db.CommunicationMessages.Add(message);
        await db.SaveChangesAsync();
        var outbox = new AutomationOutboxService(db, null!, null!, null!,
            NullLogger<AutomationOutboxService>.Instance);

        Assert.True(await outbox.DeliverMessageAsync(message.Id));
        Assert.True(await outbox.DeliverMessageAsync(message.Id));
        Assert.False(await outbox.ResendMessageAsync(message.Id, authorizedPropertyId: 1));
        Assert.Single(await db.DeliveryAttempts.Where(a => a.CommunicationMessageId == message.Id).ToListAsync());
        Assert.Equal(DeliveryStatus.Sent, (await db.CommunicationMessages.AsNoTracking()
            .SingleAsync(m => m.Id == message.Id)).Status);
    }

    [Fact]
    public async Task Outbox_InterruptedDeliveryRequiresManualReviewBeforeReplay()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        var message = new CommunicationMessage
        {
            PropertyId = 1, Channel = AutomationChannels.InApp, Recipient = "Staff",
            Subject = "Arrival", Body = "Room ready", Status = DeliveryStatus.Processing,
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            NextAttemptAt = DateTime.UtcNow.AddMinutes(-1)
        };
        db.CommunicationMessages.Add(message);
        await db.SaveChangesAsync();
        var outbox = new AutomationOutboxService(db, null!, null!, null!,
            NullLogger<AutomationOutboxService>.Instance);

        Assert.Equal(1, await outbox.RecoverStalledMessagesAsync());
        Assert.Equal(0, await outbox.RecoverStalledMessagesAsync());
        Assert.Equal(0, await outbox.ProcessPendingQueueAsync());
        var recovered = await db.CommunicationMessages.AsNoTracking().SingleAsync(m => m.Id == message.Id);
        Assert.Equal(DeliveryStatus.Failed, recovered.Status);
        Assert.Contains("outcome unknown", recovered.ProviderResponse);
        Assert.Equal(1, (await outbox.GetMetricsAsync(1)).FailedCount);
        Assert.Single(await db.DeliveryAttempts.Where(a => a.CommunicationMessageId == message.Id).ToListAsync());

        Assert.True(await outbox.ResendMessageAsync(message.Id, "Manager", authorizedPropertyId: 1));
        Assert.Equal(DeliveryStatus.Sent, (await db.CommunicationMessages.AsNoTracking()
            .SingleAsync(m => m.Id == message.Id)).Status);
        Assert.Equal(2, await db.DeliveryAttempts.CountAsync(a => a.CommunicationMessageId == message.Id));
    }

    [Fact]
    public async Task Outbox_DoesNotClaimProcessingOrFutureRetry()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        var processing = new CommunicationMessage
        {
            Channel = AutomationChannels.InApp, Recipient = "Staff", Status = DeliveryStatus.Processing,
            NextAttemptAt = DateTime.UtcNow.AddMinutes(20)
        };
        var retrying = new CommunicationMessage
        {
            Channel = AutomationChannels.InApp, Recipient = "Staff", Status = DeliveryStatus.Retrying,
            NextAttemptAt = DateTime.UtcNow.AddMinutes(5)
        };
        db.CommunicationMessages.AddRange(processing, retrying);
        await db.SaveChangesAsync();
        var outbox = new AutomationOutboxService(db, null!, null!, null!,
            NullLogger<AutomationOutboxService>.Instance);

        Assert.False(await outbox.DeliverMessageAsync(processing.Id));
        Assert.False(await outbox.DeliverMessageAsync(retrying.Id));
        Assert.Equal(0, await outbox.ProcessPendingQueueAsync());
        Assert.Empty(await db.DeliveryAttempts.ToListAsync());
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options);

        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static IConfiguration CreateConfiguration(bool emailEnabled = true, bool waEnabled = false)
    {
        var inMemory = new Dictionary<string, string?>
        {
            { "Automation:Email:Enabled", emailEnabled.ToString() },
            { "Automation:Email:Provider", "Sandbox" },
            { "Automation:WhatsApp:Enabled", waEnabled.ToString() },
            { "Automation:WhatsApp:Provider", "None" },
            { "Automation:WhatsApp:PhoneNumberId", "" },
            { "Automation:WhatsApp:AccessToken", "" },
            { "AppSetting:EmailSeeting:SmtpServer", "smtp.test.com" },
            { "AppSetting:EmailSeeting:From", "reservations@sharann.com" },
            { "AppSetting:EmailSeeting:Port", "587" },
            { "AppSetting:EmailSeeting:EnableSSL", "true" },
            { "AppSetting:SecretKey", "test-secret" }
        };

        return new ConfigurationBuilder().AddInMemoryCollection(inMemory).Build();
    }

    private sealed class MockHttpClientFactory : System.Net.Http.IHttpClientFactory
    {
        public System.Net.Http.HttpClient CreateClient(string name) => new();
    }

    private sealed class FailingEmailSender : IHotelEmailSender
    {
        public bool IsConfigured => true;
        public string ProviderName => "FailingMock";
        public Task<EmailDeliveryResult> SendEmailAsync(EmailSendRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(EmailDeliveryResult.Failed("Simulated SMTP network outage", isTransient: true));
    }

    private sealed class FailingWhatsAppSender : IWhatsAppSender
    {
        public bool IsConfigured => true;
        public string ProviderName => "FailingMock";
        public Task<WhatsAppDeliveryResult> SendMessageAsync(WhatsAppMessageRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(WhatsAppDeliveryResult.Failed("Simulated WhatsApp gateway timeout", isTransient: true));
    }

    [Fact]
    public async Task BookingConfirmationRule_DispatchesEmailAndInApp_WithAttachedDocument()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration();
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);
        var templates = new TemplateEngine();
        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, waSender, config, NullLogger<AutomationOutboxService>.Instance);
        var engine = new AutomationEngine(db, templates, docService, outbox, NullLogger<AutomationEngine>.Instance);

        var booking = new GuestBooking
        {
            GuestName = "Princess Gayatri Devi",
            MobileNo = "9876543210",
            Email = "gayatri@sharann.com",
            RoomName = "Royal Heritage Suite",
            CheckInDate = DateTime.Today.AddDays(3),
            CheckOutDate = DateTime.Today.AddDays(7),
            Adults = 2,
            Children = 0,
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        await engine.PublishAsync(
            AutomationEventTypes.ReservationConfirmed,
            nameof(GuestBooking),
            booking.Id.ToString(),
            new
            {
                GuestName = booking.GuestName,
                Email = booking.Email,
                MobileNo = booking.MobileNo,
                BookingNumber = $"SH-BK-{booking.Id:D5}",
                RoomCategory = booking.RoomName,
                CheckInDate = booking.CheckInDate.ToString("dd MMM yyyy"),
                CheckOutDate = booking.CheckOutDate.ToString("dd MMM yyyy"),
                Adults = "2",
                Children = "0"
            });

        var messages = await db.CommunicationMessages
            .Include(m => m.DocumentArtifact)
            .ToListAsync();

        Assert.NotEmpty(messages);
        var emailMsg = messages.FirstOrDefault(m => m.Channel == AutomationChannels.Email);
        Assert.NotNull(emailMsg);
        Assert.Equal("gayatri@sharann.com", emailMsg.Recipient);
        Assert.Equal(DeliveryStatus.Sent, emailMsg.Status);
        Assert.NotNull(emailMsg.DocumentArtifact);
        Assert.Equal(DocumentTypes.BookingConfirmation, emailMsg.DocumentArtifact.DocumentType);
        Assert.Contains("Sharann-Booking-", emailMsg.DocumentArtifact.FileName);
    }

    [Fact]
    public async Task PaymentReceiptAutomation_ConsumesAuthoritativePayment_GeneratesReceipt()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration();
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);
        var templates = new TemplateEngine();
        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, waSender, config, NullLogger<AutomationOutboxService>.Instance);
        var engine = new AutomationEngine(db, templates, docService, outbox, NullLogger<AutomationEngine>.Instance);

        var stay = new CheckIn
        {
            GuestName = "Raja Man Singh",
            Email = "mansingh@sharann.com",
            MobileNo = "9812345678",
            RoomId = 101,
            TotalAmount = 25000,
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2)
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var payment = new StayPayment
        {
            CheckInId = stay.Id,
            Amount = 15000,
            Method = "UPI",
            Reference = "UPI-REF-99210",
            Status = "Settled",
            RecordedBy = "FrontDesk"
        };
        db.StayPayments.Add(payment);
        await db.SaveChangesAsync();

        await engine.PublishAsync(
            AutomationEventTypes.PaymentReceived,
            nameof(StayPayment),
            payment.Id.ToString(),
            new
            {
                GuestName = stay.GuestName,
                Email = stay.Email,
                MobileNo = stay.MobileNo,
                PaymentAmount = $"₹{payment.Amount:N2}",
                ReceiptNumber = $"RCP-{payment.Id:D6}",
                PaymentMethod = payment.Method,
                RoomNumber = "101"
            });

        var emailMsg = await db.CommunicationMessages
            .Include(m => m.DocumentArtifact)
            .FirstOrDefaultAsync(m => m.Channel == AutomationChannels.Email);

        Assert.NotNull(emailMsg);
        Assert.Equal("mansingh@sharann.com", emailMsg.Recipient);
        Assert.NotNull(emailMsg.DocumentArtifact);
        Assert.Equal(DocumentTypes.PaymentReceipt, emailMsg.DocumentArtifact.DocumentType);
        Assert.Contains("RCP-", emailMsg.DocumentArtifact.DocumentNumber);
        Assert.Contains("₹15,000.00", emailMsg.DocumentArtifact.HtmlContent);
    }

    [Fact]
    public async Task EmailFailure_DoesNotFailCheckout()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration();
        var failingEmail = new FailingEmailSender();
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);
        var templates = new TemplateEngine();
        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, failingEmail, waSender, config, NullLogger<AutomationOutboxService>.Instance);
        var engine = new AutomationEngine(db, templates, docService, outbox, NullLogger<AutomationEngine>.Instance);

        var room = new Room { ID = 201, Name = "Deluxe 201", Price = 5000, Status = 1 };
        db.Room.Add(room);

        var stay = new CheckIn
        {
            Id = 1,
            RoomId = 201,
            GuestName = "Lord Mountbatten",
            Email = "mountbatten@sharann.com",
            MobileNo = "9112233445",
            TotalAmount = 5000,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today
        };
        db.CheckIns.Add(stay);

        var payment = new StayPayment
        {
            CheckInId = 1,
            Amount = 5000,
            Method = "Cash",
            Status = "Settled"
        };
        db.StayPayments.Add(payment);

        var folio = new Folio
        {
            CheckInId = 1,
            RoomName = "Deluxe 201",
            GuestName = "Lord Mountbatten",
            Status = FolioStatus.Open,
            Items = new List<FolioItem>
            {
                new()
                {
                    Type = FolioItemType.RoomCharge,
                    Description = "Room Accommodation",
                    Quantity = 1,
                    UnitPrice = 5000,
                    NetAmount = 5000
                }
            },
            Payments = new List<StayPayment> { payment }
        };
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var checkOutService = new CheckOutService(
            db,
            billing,
            NullLogger<CheckOutService>.Instance,
            automationEngine: engine);

        var error = await checkOutService.CheckOutAsync(stay.Id, "FrontDeskStaff");
        Assert.Null(error); // Checkout succeeded authoritatively!

        var departed = await db.StayDepartures.AnyAsync(d => d.CheckInId == stay.Id);
        Assert.True(departed);

        var closedFolio = await db.Folios.FindAsync(folio.Id);
        Assert.Equal(FolioStatus.Closed, closedFolio!.Status);
    }

    [Fact]
    public async Task WhatsAppFailure_DoesNotFailPayment()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration(emailEnabled: true, waEnabled: true);
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var failingWa = new FailingWhatsAppSender();
        var templates = new TemplateEngine();
        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, failingWa, config, NullLogger<AutomationOutboxService>.Instance);
        var engine = new AutomationEngine(db, templates, docService, outbox, NullLogger<AutomationEngine>.Instance);

        var stay = new CheckIn
        {
            Id = 5,
            GuestName = "Rani Padmini",
            MobileNo = "9988776655",
            TotalAmount = 10000,
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(1)
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var billingWithAutomation = new BillingService(
            db,
            automationEngine: engine);

        var error = await billingWithAutomation.RecordPaymentAsync(
            stay.Id,
            5000,
            PaymentMethod.Cash,
            reference: null,
            actor: "CashierStaff");

        Assert.Null(error); // Authoritative payment succeeded!

        var recorded = await db.StayPayments.FirstOrDefaultAsync(p => p.CheckInId == stay.Id);
        Assert.NotNull(recorded);
        Assert.Equal(5000, recorded.Amount);
    }

    [Fact]
    public async Task Idempotency_DuplicateEvent_DoesNotDuplicateMessage()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration();
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);
        var templates = new TemplateEngine();
        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, waSender, config, NullLogger<AutomationOutboxService>.Instance);
        var engine = new AutomationEngine(db, templates, docService, outbox, NullLogger<AutomationEngine>.Instance);

        var payload = new
        {
            GuestName = "Karan Singh",
            Email = "karan@sharann.com",
            MobileNo = "9876500000",
            RoomNumber = "402",
            CheckInDate = "25 Sep 2026",
            CheckOutDate = "28 Sep 2026"
        };

        // First publication
        await engine.PublishAsync(
            AutomationEventTypes.GuestCheckedIn,
            nameof(CheckIn),
            "88",
            payload);

        var initialCount = await db.CommunicationMessages.CountAsync();
        Assert.True(initialCount > 0);

        // Duplicate second publication for identical event & entity ID
        await engine.PublishAsync(
            AutomationEventTypes.GuestCheckedIn,
            nameof(CheckIn),
            "88",
            payload);

        var postSecondCount = await db.CommunicationMessages.CountAsync();
        Assert.Equal(initialCount, postSecondCount); // Idempotency preserved!
    }

    [Fact]
    public async Task RetryBehavior_TransientError_SchedulesBoundedRetry()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var config = CreateConfiguration();
        var failingEmail = new FailingEmailSender();
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);
        var outbox = new AutomationOutboxService(db, failingEmail, waSender, config, NullLogger<AutomationOutboxService>.Instance);

        var msg = new CommunicationMessage
        {
            Channel = AutomationChannels.Email,
            Recipient = "guest@test.com",
            Subject = "Test Subject",
            Body = "<p>Test</p>",
            Status = DeliveryStatus.Queued,
            MaxRetries = 3
        };
        db.CommunicationMessages.Add(msg);
        await db.SaveChangesAsync();

        var success = await outbox.DeliverMessageAsync(msg.Id);
        Assert.False(success);

        var reloaded = await db.CommunicationMessages.FindAsync(msg.Id);
        Assert.Equal(DeliveryStatus.Retrying, reloaded!.Status);
        Assert.Equal(1, reloaded.RetryCount);
        Assert.NotNull(reloaded.NextAttemptAt);
        Assert.True(reloaded.NextAttemptAt > DateTime.UtcNow.AddSeconds(30));

        var attempts = await db.DeliveryAttempts.Where(a => a.CommunicationMessageId == msg.Id).ToListAsync();
        Assert.Single(attempts);
        Assert.Equal(DeliveryStatus.Failed, attempts[0].Status);
    }

    [Fact]
    public async Task MissingProviderConfig_ReportsUnconfigured_DoesNotFakeDelivery()
    {
        var config = CreateConfiguration(emailEnabled: true, waEnabled: false);
        var waSender = new MetaWhatsAppSender(config, new MockHttpClientFactory(), NullLogger<MetaWhatsAppSender>.Instance);

        Assert.False(waSender.IsConfigured);

        var res = await waSender.SendMessageAsync(new WhatsAppMessageRequest
        {
            RecipientPhone = "9876543210",
            MessageText = "Test Message"
        });

        Assert.False(res.Success);
        Assert.Equal("WHATSAPP NOT CONFIGURED", res.ProviderResponse);
    }

    [Fact]
    public async Task DocumentAccess_RequiresValidSecureToken_PreventsGuessableIdLookup()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);

        var booking = new GuestBooking
        {
            GuestName = "Maharani Padmini",
            MobileNo = "9988776655",
            Email = "padmini@sharann.com",
            RoomName = "Terrace Suite",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var doc = await docService.GenerateBookingConfirmationAsync(booking.Id);
        Assert.NotNull(doc);
        Assert.Contains("@page { size: A4;", doc.HtmlContent);
        Assert.DoesNotContain("@page {{", doc.HtmlContent);
        Assert.Contains("<meta name=\"viewport\"", doc.HtmlContent);
        Assert.False(string.IsNullOrWhiteSpace(doc.SecureToken));
        Assert.True(doc.SecureToken.Length >= 32); // High-entropy unguessable token

        // Can retrieve by secure token
        var fetched = await docService.GetBySecureTokenAsync(doc.SecureToken);
        Assert.NotNull(fetched);
        Assert.Equal(doc.Id, fetched.Id);

        // Invalid token returns null
        var invalid = await docService.GetBySecureTokenAsync("fake-token-1234");
        Assert.Null(invalid);
    }

    [Fact]
    public async Task DocumentNaming_UsesSafeBasename_AvoidsGuestPIIInFilename()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var billing = new BillingService(db);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);

        var booking = new GuestBooking
        {
            GuestName = "Siddhartha Mukherjee",
            MobileNo = "9820012345",
            Email = "siddhartha.mukherjee@sensitive-domain.com",
            RoomName = "Presidential Suite",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var doc = await docService.GenerateBookingConfirmationAsync(booking.Id);
        Assert.DoesNotContain(booking.MobileNo, doc.FileName);
        Assert.DoesNotContain("siddhartha", doc.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Sharann-Booking-BK-", doc.FileName);
        Assert.EndsWith(".html", doc.FileName);
    }

    [Fact]
    public void TemplateEngine_ReplacesSafePlaceholders_Correctly()
    {
        var engine = new TemplateEngine();
        var variables = new Dictionary<string, string>
        {
            { "GuestName", "Lord Curzon" },
            { "BookingNumber", "SH-BK-00991" },
            { "HotelName", "Sharann Luxury Palace" },
            { "RoomCategory", "Presidential Palace Suite" },
            { "CheckInDate", "10 Oct 2026" },
            { "CheckOutDate", "15 Oct 2026" },
            { "Adults", "2" },
            { "Children", "0" },
            { "DocumentSecureUrl", "https://pms.sharann.com/doc/view?token=abc" }
        };

        var rendered = engine.Render("BookingConfirmed", variables);

        Assert.Contains("Lord Curzon", rendered.Subject);
        Assert.Contains("SH-BK-00991", rendered.Subject);
        Assert.Contains("Presidential Palace Suite", rendered.HtmlBody);
        Assert.DoesNotContain("{{GuestName}}", rendered.HtmlBody);
        Assert.DoesNotContain("{{BookingNumber}}", rendered.HtmlBody);
        Assert.Contains("Lord Curzon", rendered.WhatsAppText);
    }
}
