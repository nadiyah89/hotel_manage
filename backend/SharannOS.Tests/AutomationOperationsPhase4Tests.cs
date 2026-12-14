using System.Text.Json;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class AutomationOperationsPhase4Tests
{
    private sealed class FakeTenantContext(int tenantId, int propertyId, IReadOnlyList<int>? permitted = null, bool platform = false) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", platform, permitted ?? new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || (permitted ?? new[] { propertyId }).Contains(targetPropertyId));

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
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

    private static AutomationController CreateController(ApplicationDbContext db, int propertyId = 1, IReadOnlyList<int>? permitted = null) =>
        new(db, null!, null!, null!, null!, null!, null!, NullLogger<AutomationController>.Instance, new FakeTenantContext(1, propertyId, permitted));

    [Fact]
    public void AutomationController_Access_IsRestrictedToManagersAndPlatformAdministrators()
    {
        var attr = typeof(AutomationController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false)
            .Cast<AuthorizeAttribute>()
            .Single();

        Assert.Contains("Admin", attr.Roles);
        Assert.Contains("Manager", attr.Roles);
        Assert.Contains("ClientAdmin", attr.Roles);
        Assert.Contains("SharannOSSuperAdmin", attr.Roles);
        Assert.DoesNotContain("FrontDesk", attr.Roles);
        Assert.DoesNotContain("Housekeeping", attr.Roles);
        Assert.DoesNotContain("Kitchen", attr.Roles);
        Assert.DoesNotContain("Finance", attr.Roles);
    }

    [Fact]
    public void OperationalAttention_Access_IncludesManagementAndDepartmentRoles()
    {
        var attr = typeof(OperationalAttentionController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false)
            .Cast<AuthorizeAttribute>()
            .Single();

        Assert.Contains("SharannOSSuperAdmin", attr.Roles);
        Assert.Contains("ClientAdmin", attr.Roles);
        Assert.Contains("Manager", attr.Roles);
        Assert.Contains("FrontDesk", attr.Roles);
        Assert.Contains("Housekeeping", attr.Roles);
        Assert.Contains("KitchenChef", attr.Roles);
        Assert.Contains("FnbService", attr.Roles);
        Assert.Contains("Accounts", attr.Roles);
    }

    [Fact]
    public void AutomationRules_View_ExposesRuleIdsForAuditableToggleControls()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 5 && !File.Exists(Path.Combine(root, "Dotnetdashboard.csproj")); i++)
        {
            root = Directory.GetParent(root)!.FullName;
        }
        var view = File.ReadAllText(Path.Combine(root, "Views", "Automation", "Rules.cshtml"));

        Assert.Contains("data-rule-id=\"@r.Id\"", view);
        Assert.Contains("data-rule-field=\"email\"", view);
        Assert.Contains("data-rule-field=\"whatsapp\"", view);
        Assert.Contains("data-rule-field=\"inapp\"", view);
        Assert.Contains("data-rule-field=\"active\"", view);
    }

    [Fact]
    public async Task ExecutionTimeline_IsPropertyScoped_AndRedactsSensitivePayload()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var ruleA = new AutomationRule
        {
            PropertyId = 1,
            Name = "Payment Receipt",
            EventType = AutomationEventTypes.PaymentReceived,
            TemplateKey = "PaymentReceipt",
            EmailEnabled = true,
            InAppEnabled = true
        };
        var evtA = new AutomationEvent
        {
            PropertyId = 1,
            EventType = AutomationEventTypes.PaymentReceived,
            EntityName = "StayPayment",
            EntityId = "500",
            PayloadJson = JsonSerializer.Serialize(new
            {
                GuestName = "Raja Man Singh",
                Email = "raja@example.com",
                AccessToken = "provider-secret-token",
                QrToken = "qr-secret"
            }),
            EmittedBy = "Cashier"
        };
        var evtB = new AutomationEvent
        {
            PropertyId = 2,
            EventType = AutomationEventTypes.PaymentReceived,
            EntityName = "StayPayment",
            EntityId = "900",
            PayloadJson = "{}"
        };
        db.AutomationRules.Add(ruleA);
        db.AutomationEvents.AddRange(evtA, evtB);
        await db.SaveChangesAsync();

        var executionA = new AutomationExecution
        {
            PropertyId = 1,
            EventId = evtA.Id,
            RuleId = ruleA.Id,
            IdempotencyKey = "payment:rule:500",
            Status = DeliveryStatus.Sent
        };
        var executionB = new AutomationExecution
        {
            PropertyId = 2,
            EventId = evtB.Id,
            RuleId = ruleA.Id,
            IdempotencyKey = "payment:rule:900",
            Status = DeliveryStatus.Sent
        };
        db.AutomationExecutions.AddRange(executionA, executionB);
        await db.SaveChangesAsync();

        var controller = CreateController(db, propertyId: 1, permitted: new[] { 1 });

        var ownResult = await controller.ExecutionTimeline(executionA.Id);
        Assert.IsType<ViewResult>(ownResult);
        var json = Assert.IsType<JsonResult>(await controller.ExecutionTimeline(executionA.Id, "json"));
        var serialized = JsonSerializer.Serialize(json.Value);
        Assert.Contains("PaymentReceived", serialized);
        Assert.Contains("Raja Man Singh", serialized);
        Assert.DoesNotContain("provider-secret-token", serialized);
        Assert.DoesNotContain("qr-secret", serialized);

        var foreignResult = await controller.ExecutionTimeline(executionB.Id);
        Assert.IsType<NotFoundResult>(foreignResult);
    }

    [Fact]
    public async Task MessageDetails_ShowsSafeDeliveryAttempts_AndDeniesForeignProperty()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var own = new CommunicationMessage
        {
            PropertyId = 1,
            Channel = AutomationChannels.Email,
            Recipient = "guest@example.com",
            RecipientName = "Guest",
            Subject = "Payment receipt",
            Body = "Body",
            Status = DeliveryStatus.Retrying,
            ProviderResponse = "SMTP temporary failure access_token=secret-token",
            RetryCount = 1
        };
        var foreign = new CommunicationMessage
        {
            PropertyId = 2,
            Channel = AutomationChannels.Email,
            Recipient = "foreign@example.com",
            RecipientName = "Foreign",
            Subject = "Secret",
            Body = "Body",
            Status = DeliveryStatus.Failed
        };
        db.CommunicationMessages.AddRange(own, foreign);
        await db.SaveChangesAsync();

        db.DeliveryAttempts.Add(new DeliveryAttempt
        {
            CommunicationMessageId = own.Id,
            Channel = own.Channel,
            AttemptNumber = 1,
            Status = DeliveryStatus.Failed,
            ErrorMessage = "SMTP network timeout",
            ProviderResponse = "provider secret=very-secret"
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db, propertyId: 1, permitted: new[] { 1 });

        var ownResult = await controller.MessageDetails(own.Id);
        Assert.IsType<ViewResult>(ownResult);
        var json = Assert.IsType<JsonResult>(await controller.MessageDetails(own.Id, "json"));
        var serialized = JsonSerializer.Serialize(json.Value);
        Assert.Contains("g****t@example.com", serialized);
        Assert.Contains("TransientProviderFailure", serialized);
        Assert.DoesNotContain("secret-token", serialized);
        Assert.DoesNotContain("very-secret", serialized);

        var foreignResult = await controller.MessageDetails(foreign.Id);
        Assert.IsType<NotFoundResult>(foreignResult);
    }
}
