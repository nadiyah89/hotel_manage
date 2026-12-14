using System.Security.Claims;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Documents;
using Dotnetdashboard.Application.Automation.Email;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Automation.Outbox;
using Dotnetdashboard.Application.Automation.Templates;
using Dotnetdashboard.Application.Automation.WhatsApp;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Realtime;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Realtime;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class RealtimeOperationsTests
{
    private class FakeHubClients : IHubClients
    {
        public List<(string GroupName, string Method, object?[] Args)> Broadcasts { get; } = new();

        public IClientProxy All => new FakeClientProxy("All", Broadcasts);
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => new FakeClientProxy("AllExcept", Broadcasts);
        public IClientProxy Client(string connectionId) => new FakeClientProxy($"Client:{connectionId}", Broadcasts);
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => new FakeClientProxy("Clients", Broadcasts);
        public IClientProxy Group(string groupName) => new FakeClientProxy(groupName, Broadcasts);
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new FakeClientProxy(groupName, Broadcasts);
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => new FakeClientProxy(string.Join(",", groupNames), Broadcasts);
        public IClientProxy User(string userId) => new FakeClientProxy($"User:{userId}", Broadcasts);
        public IClientProxy Users(IReadOnlyList<string> userIds) => new FakeClientProxy("Users", Broadcasts);
    }

    private class FakeClientProxy(string target, List<(string, string, object?[])> log) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[]? args, CancellationToken cancellationToken = default)
        {
            log.Add((target, method, args ?? Array.Empty<object?>()));
            return Task.CompletedTask;
        }
    }

    private class FakeHubGroupManager : IGroupManager
    {
        public List<(string ConnectionId, string GroupName)> Joined { get; } = new();
        public List<(string ConnectionId, string GroupName)> Left { get; } = new();

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Joined.Add((connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Left.Add((connectionId, groupName));
            return Task.CompletedTask;
        }
    }

    private class TestHubContext : IHubContext<HotelOperationsHub>
    {
        public FakeHubClients FakeClients { get; } = new();
        public IHubClients Clients => FakeClients;
        public IGroupManager Groups { get; } = new FakeHubGroupManager();
    }

    private class StaticTenantContext(int propertyId, int tenantId) : ITenantContext
    {
        public int CurrentPropId { get; set; } = propertyId;

        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new TenantPropertyContext(
                tenantId,
                CurrentPropId,
                $"Tenant #{tenantId}",
                $"Property #{CurrentPropId}",
                false,
                new[] { CurrentPropId }));
        }

        public Task<bool> CanAccessPropertyAsync(int propId, CancellationToken cancellationToken = default)
            => Task.FromResult(propId == CurrentPropId);

        public Task<bool> CanAccessTenantAsync(int tId, CancellationToken cancellationToken = default)
            => Task.FromResult(tId == tenantId);

        public Task SelectPropertyAsync(int propId, CancellationToken cancellationToken = default)
        {
            CurrentPropId = propId;
            return Task.CompletedTask;
        }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=False;");
        await conn.OpenAsync();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = OFF;";
        await cmd.ExecuteNonQueryAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(conn)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (db, conn);
    }

    private static IServiceScopeFactory CreateScopeFactory(SqliteConnection conn)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opts => opts.UseSqlite(conn));
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static UserManager<ApplicationUsers> CreateUserManager(ApplicationDbContext db)
    {
        var userStore = new UserStore<ApplicationUsers>(db);
        var options = Options.Create(new IdentityOptions());
        var passwordHasher = new PasswordHasher<ApplicationUsers>();
        var userValidators = new List<IUserValidator<ApplicationUsers>> { new UserValidator<ApplicationUsers>() };
        var passwordValidators = new List<IPasswordValidator<ApplicationUsers>> { new PasswordValidator<ApplicationUsers>() };
        var keyNormalizer = new UpperInvariantLookupNormalizer();
        var errors = new IdentityErrorDescriber();

        return new UserManager<ApplicationUsers>(
            userStore,
            options,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            null!,
            NullLogger<UserManager<ApplicationUsers>>.Instance);
    }

    // ========================================================
    // 1. EVENT CONTRACT & PERSISTENCE TESTS
    // ========================================================

    [Fact]
    public async Task RealtimePublisher_PersistsNotification_WithCorrectFields()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var evt = new HotelRealtimeEvent
        {
            EventId = "EVT-TEST-001",
            TenantId = 2,
            PropertyId = 2,
            EventType = RealtimeEventTypes.RoomReady,
            Department = RealtimeDepartments.FrontDesk,
            Severity = RealtimeSeverities.Success,
            Title = "Room 101 Ready",
            Message = "Room 101 has been inspected and is ready.",
            EntityType = "Room",
            EntityId = "101",
            ActionUrl = "/Housekeeping",
            RequiresAttention = false
        };

        await publisher.PublishAsync(evt, persist: true);

        var persisted = await db.StaffNotifications.FirstOrDefaultAsync(n => n.EventId == "EVT-TEST-001");
        Assert.NotNull(persisted);
        Assert.Equal(2, persisted.PropertyId);
        Assert.Equal(2, persisted.TenantId);
        Assert.Equal("Room 101 Ready", persisted.Title);
        Assert.Equal(RealtimeDepartments.FrontDesk, persisted.Department);
        Assert.Equal(RealtimeSeverities.Success, persisted.Severity);

        // Verify SignalR broadcast
        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:frontdesk");
        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:manager");
    }

    [Fact]
    public async Task RealtimePublisher_EnforcesIdempotency_NoDuplicateRows()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var evt = new HotelRealtimeEvent
        {
            EventId = "EVT-IDEMPOTENT-001",
            TenantId = 2,
            PropertyId = 2,
            EventType = RealtimeEventTypes.TurnoverRequired,
            Title = "Room Turnover",
            Message = "Turnover required for Room 102."
        };

        // Publish twice with same EventId
        await publisher.PublishAsync(evt, persist: true);
        await publisher.PublishAsync(evt, persist: true);

        var count = await db.StaffNotifications.CountAsync(n => n.EventId == "EVT-IDEMPOTENT-001");
        Assert.Equal(1, count);
    }

    // ========================================================
    // 2. NOTIFICATION CENTER & RECEIPT TRACKING TESTS
    // ========================================================

    [Fact]
    public async Task NotificationsController_Recent_ScopedToCurrentProperty()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.StaffNotifications.AddRange(
            new StaffNotification { Id = 1, TenantId = 2, PropertyId = 2, EventId = "E1", Title = "A1 Alert" },
            new StaffNotification { Id = 2, TenantId = 2, PropertyId = 3, EventId = "E2", Title = "A2 Alert" },
            new StaffNotification { Id = 3, TenantId = 3, PropertyId = 4, EventId = "E3", Title = "B1 Alert" }
        );
        await db.SaveChangesAsync();

        var tenantContext = new StaticTenantContext(2, 2); // Property A1
        var userManager = CreateUserManager(db);

        var controller = new NotificationsController(db, tenantContext, userManager);
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "testuser"), new Claim(ClaimTypes.NameIdentifier, "user-01") }, "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        var result = await controller.Recent() as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("A1 Alert", json);
        Assert.DoesNotContain("A2 Alert", json);
        Assert.DoesNotContain("B1 Alert", json);
    }

    [Fact]
    public async Task NotificationsController_ForeignPropertyNotification_MarkReadDenied()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.StaffNotifications.Add(new StaffNotification { Id = 99, TenantId = 3, PropertyId = 4, EventId = "B1-EVT", Title = "B1 Notif" });
        await db.SaveChangesAsync();

        var tenantContext = new StaticTenantContext(2, 2); // Property A1 (different property)
        var userManager = CreateUserManager(db);

        var controller = new NotificationsController(db, tenantContext, userManager);
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "user-01") }, "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        var response = await controller.MarkRead(99);
        Assert.IsType<NotFoundResult>(response);
    }

    [Fact]
    public async Task NotificationsController_MarkRead_And_MarkAllRead_TracksReceipts()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.StaffNotifications.AddRange(
            new StaffNotification { Id = 10, TenantId = 2, PropertyId = 2, EventId = "N1", Title = "Notif 1" },
            new StaffNotification { Id = 11, TenantId = 2, PropertyId = 2, EventId = "N2", Title = "Notif 2" }
        );
        await db.SaveChangesAsync();

        var tenantContext = new StaticTenantContext(2, 2);
        var userManager = CreateUserManager(db);

        var controller = new NotificationsController(db, tenantContext, userManager);
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "user-01") }, "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        // Mark individual read
        await controller.MarkRead(10);
        var receipt = await db.StaffNotificationReceipts.FirstOrDefaultAsync(r => r.NotificationId == 10 && r.UserId == "user-01");
        Assert.NotNull(receipt);

        // Mark all read
        await controller.MarkAllRead();
        var allReceipts = await db.StaffNotificationReceipts.Where(r => r.UserId == "user-01").CountAsync();
        Assert.Equal(2, allReceipts);
    }

    // ========================================================
    // 3. SERVER-AUTHORITATIVE GROUP MEMBERSHIP TESTS
    // ========================================================

    [Fact]
    public async Task HotelOperationsHub_JoinsServerAuthoritativeGroups_ByRoleAndProperty()
    {
        var tenantContext = new StaticTenantContext(2, 2); // Property 2
        var hub = new HotelOperationsHub(tenantContext, NullLogger<HotelOperationsHub>.Instance);

        var groupManager = new FakeHubGroupManager();
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "frontdesk1"),
            new Claim(ClaimTypes.NameIdentifier, "fd-01"),
            new Claim(ClaimTypes.Role, "FrontDesk")
        }, "Test");

        typeof(Hub).GetProperty("Context")!.SetValue(hub, new TestHubCallerContext("conn-001", new ClaimsPrincipal(identity)));
        typeof(Hub).GetProperty("Groups")!.SetValue(hub, groupManager);

        await hub.OnConnectedAsync();

        // Must join property:2, property:2:frontdesk, user:fd-01
        Assert.Contains(groupManager.Joined, j => j.GroupName == "property:2");
        Assert.Contains(groupManager.Joined, j => j.GroupName == "property:2:frontdesk");
        Assert.Contains(groupManager.Joined, j => j.GroupName == "user:fd-01");

        // Must NOT join housekeeping or kitchen
        Assert.DoesNotContain(groupManager.Joined, j => j.GroupName == "property:2:housekeeping");
        Assert.DoesNotContain(groupManager.Joined, j => j.GroupName == "property:2:kitchen");
    }

    [Fact]
    public async Task HotelOperationsHub_PropertySwitch_RefreshesGroups()
    {
        var tenantContext = new StaticTenantContext(2, 2); // Initially Property 2
        var hub = new HotelOperationsHub(tenantContext, NullLogger<HotelOperationsHub>.Instance);

        var groupManager = new FakeHubGroupManager();
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "manager1"),
            new Claim(ClaimTypes.NameIdentifier, "mgr-01"),
            new Claim(ClaimTypes.Role, "Manager")
        }, "Test");

        typeof(Hub).GetProperty("Context")!.SetValue(hub, new TestHubCallerContext("conn-002", new ClaimsPrincipal(identity)));
        typeof(Hub).GetProperty("Groups")!.SetValue(hub, groupManager);

        // Initial connection on Property 2
        await hub.OnConnectedAsync();
        Assert.Contains(groupManager.Joined, j => j.GroupName == "property:2");

        // Switch property to Property 3
        await tenantContext.SelectPropertyAsync(3);
        await hub.RefreshGroups();

        // Must have left property:2 and joined property:3
        Assert.Contains(groupManager.Left, l => l.GroupName == "property:2");
        Assert.Contains(groupManager.Joined, j => j.GroupName == "property:3");
    }

    // ========================================================
    // 4. OPERATIONAL WORKFLOWS INTEGRATION TESTS
    // ========================================================

    [Fact]
    public async Task Housekeeping_RoomReady_PublishesRealtimeEvent_ToFrontDesk()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "T2", Name = "Tenant 2" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "A1 Hotel" });
        db.Room.Add(new Room { ID = 101, Name = "101", PropertyId = 2 });
        await db.SaveChangesAsync();

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var cleaningService = new RoomCleaningStatusService(db, null, NullLogger<RoomCleaningStatusService>.Instance, publisher);

        // Transition room to Clean
        var err = await cleaningService.TransitionStatusAsync(101, CleaningStatus.Clean, "Housekeeper1");
        Assert.Null(err);

        // Verify broadcast was sent to frontdesk and manager groups
        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:frontdesk");
        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:manager");

        var broadcast = hubContext.FakeClients.Broadcasts.First(b => b.GroupName == "property:2:frontdesk");
        var evt = broadcast.Args[0] as HotelRealtimeEvent;
        Assert.NotNull(evt);
        Assert.Equal(RealtimeEventTypes.RoomReady, evt.EventType);
        Assert.Equal("Room Readiness Updated", evt.Title);
    }

    [Fact]
    public async Task AutomationEngine_CheckOutCompleted_PublishesTurnoverRequired_ToHousekeeping()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "T2", Name = "Tenant 2" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "A1 Hotel" });
        await db.SaveChangesAsync();

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var config = new ConfigurationBuilder().Build();
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var waSender = new MetaWhatsAppSender(config, null!, NullLogger<MetaWhatsAppSender>.Instance);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, waSender, config, NullLogger<AutomationOutboxService>.Instance);

        var engine = new AutomationEngine(
            db,
            new TemplateEngine(),
            docService,
            outbox,
            NullLogger<AutomationEngine>.Instance,
            publisher);

        await engine.PublishAsync(
            AutomationEventTypes.CheckOutCompleted,
            "CheckIn",
            "42",
            new { RoomNumber = "105", GuestName = "Guest 1" },
            propertyId: 2,
            actor: "FrontDeskStaff");

        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:housekeeping");
        var broadcast = hubContext.FakeClients.Broadcasts.First(b => b.GroupName == "property:2:housekeeping");
        var evt = broadcast.Args[0] as HotelRealtimeEvent;
        Assert.NotNull(evt);
        Assert.Equal(AutomationEventTypes.CheckOutCompleted, evt.EventType);
        Assert.Contains("Room 105 requires housekeeping turnover", evt.Message);
    }

    [Fact]
    public async Task AutomationEngine_FoodOrderReady_PublishesToFnbAndManager()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "T2", Name = "Tenant 2" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "A1 Hotel" });
        await db.SaveChangesAsync();

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var config = new ConfigurationBuilder().Build();
        var emailSender = new SmtpHotelEmailSender(config, NullLogger<SmtpHotelEmailSender>.Instance);
        var waSender = new MetaWhatsAppSender(config, null!, NullLogger<MetaWhatsAppSender>.Instance);
        var docService = new DocumentService(db, NullLogger<DocumentService>.Instance);
        var outbox = new AutomationOutboxService(db, emailSender, waSender, config, NullLogger<AutomationOutboxService>.Instance);

        var engine = new AutomationEngine(
            db,
            new TemplateEngine(),
            docService,
            outbox,
            NullLogger<AutomationEngine>.Instance,
            publisher);

        await engine.PublishAsync(
            AutomationEventTypes.FoodOrderReady,
            "FoodOrder",
            "501",
            new { RoomName = "Room 201", OrderNumber = "ORD-0501" },
            propertyId: 2,
            actor: "KitchenChef");

        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:fnb");
        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:manager");

        var broadcast = hubContext.FakeClients.Broadcasts.First(b => b.GroupName == "property:2:fnb");
        var evt = broadcast.Args[0] as HotelRealtimeEvent;
        Assert.NotNull(evt);
        Assert.Equal("Dining Order Ready", evt.Title);
    }

    [Fact]
    public async Task WakeUpCall_RetryRequired_PublishesCriticalEvent_ToFrontDesk()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "T2", Name = "Tenant 2" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "A1 Hotel" });

        db.Room.Add(new Room { ID = 301, Name = "301", PropertyId = 2 });
        var call = new WakeUpCall
        {
            Id = 1,
            RoomId = 301,
            RoomName = "301",
            GuestName = "VIP Guest",
            ScheduledTime = DateTime.UtcNow.AddMinutes(5),
            Status = WakeUpCallStatus.Scheduled
        };
        db.WakeUpCalls.Add(call);
        await db.SaveChangesAsync();

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var wakeUpService = new WakeUpCallService(db, NullLogger<WakeUpCallService>.Instance, null, null, publisher);

        // Record a NoAnswer attempt
        await wakeUpService.RecordAttemptAsync(1, WakeUpCallOutcome.NoAnswer, "Staff", propertyId: 2);

        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:frontdesk");
        var broadcast = hubContext.FakeClients.Broadcasts.First(b => b.GroupName == "property:2:frontdesk");
        var evt = broadcast.Args[0] as HotelRealtimeEvent;
        Assert.NotNull(evt);
        Assert.Equal(RealtimeEventTypes.WakeUpRetryRequired, evt.EventType);
        Assert.Equal(RealtimeSeverities.Critical, evt.Severity);
    }

    [Fact]
    public async Task MaintenanceResolved_PublishesRealtimeEvent_ToFrontDeskAndHousekeeping()
    {
        var (db, conn) = await CreateDbAsync();
        using var _ = conn;

        db.Tenants.Add(new Tenant { Id = 2, TenantCode = "T2", Name = "Tenant 2" });
        db.HotelProperties.Add(new HotelProperty { Id = 2, TenantId = 2, PropertyCode = "A1", Name = "A1 Hotel" });
        db.Room.Add(new Room { ID = 205, Name = "205", PropertyId = 2 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 205, CleaningStatus = CleaningStatus.Maintenance });

        var task = new HousekeepingTask
        {
            Id = 77,
            RoomId = 205,
            RoomName = "205",
            TaskType = HousekeepingTaskType.Maintenance,
            Status = HousekeepingTaskStatus.InProgress
        };
        db.HousekeepingTasks.Add(task);
        await db.SaveChangesAsync();

        var scopeFactory = CreateScopeFactory(conn);
        var hubContext = new TestHubContext();
        var publisher = new HotelRealtimePublisher(hubContext, scopeFactory, NullLogger<HotelRealtimePublisher>.Instance);

        var cleaningService = new RoomCleaningStatusService(db, null, NullLogger<RoomCleaningStatusService>.Instance, publisher);
        var taskService = new HousekeepingTaskService(db, cleaningService, new HotelAuditService(db, NullLogger<HotelAuditService>.Instance), NullLogger<HousekeepingTaskService>.Instance, publisher);

        var err = await taskService.CompleteCleaningTaskAsync(77, "Engineer1", "AC repair completed");
        Assert.Null(err);

        Assert.Contains(hubContext.FakeClients.Broadcasts, b => b.GroupName == "property:2:frontdesk");
        var broadcast = hubContext.FakeClients.Broadcasts.First(b => b.GroupName == "property:2:frontdesk");
        var evt = broadcast.Args[0] as HotelRealtimeEvent;
        Assert.NotNull(evt);
        Assert.Equal(RealtimeEventTypes.MaintenanceResolved, evt.EventType);
        Assert.Contains("Maintenance task #77 for Room 205 resolved", evt.Message);
    }

    private class TestHubCallerContext(string connectionId, ClaimsPrincipal user) : HubCallerContext
    {
        private readonly IDictionary<object, object?> _items = new Dictionary<object, object?>();
        private readonly IFeatureCollection _features = new FeatureCollection();

        public override string ConnectionId => connectionId;
        public override string? UserIdentifier => user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        public override ClaimsPrincipal? User => user;
        public override IDictionary<object, object?> Items => _items;
        public override IFeatureCollection Features => _features;
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
}
