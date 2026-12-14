using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SharannOS.Tests;

public class DevelopmentDemoFoundationTests
{
    [Theory]
    [InlineData("Development", true, true)]
    [InlineData("Production", true, false)]
    [InlineData("Staging", true, false)]
    [InlineData("Profile", true, false)]
    [InlineData("Release", true, false)]
    [InlineData("Development", false, false)]
    public void EnabledModeRequiresDevelopmentAndDebug(string environment, bool debug, bool allowed)
    {
        if (allowed) Assert.True(DevelopmentDemoHost.Validate(true, environment, debug));
        else Assert.Throws<InvalidOperationException>(() => DevelopmentDemoHost.Validate(true, environment, debug));
        Assert.False(DevelopmentDemoHost.Validate(false, environment, debug));
    }

    [Fact]
    public async Task DefaultAndFalseLeaveNormalStartupSelected_ExplicitModeHonorsCompiledBuild()
    {
        await using var app = CreateBuilder().Build();
        Assert.False(DevelopmentDemoHost.IsEnabled(new ConfigurationBuilder().Build(), app.Environment));
        IConfiguration Config(string value) => new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [DevelopmentDemoHost.EnabledKey] = value }).Build();
        Assert.False(DevelopmentDemoHost.IsEnabled(Config("false"), app.Environment));
        Assert.Throws<InvalidOperationException>(() => DevelopmentDemoHost.IsEnabled(Config("invalid"), app.Environment));
#if DEBUG && !PROFILE
        Assert.True(DevelopmentDemoHost.IsEnabled(Config("true"), app.Environment));
#else
        Assert.Throws<InvalidOperationException>(() => DevelopmentDemoHost.IsEnabled(Config("true"), app.Environment));
#endif
    }

    [Fact]
    public void PortsShareOneStateAndReturnScopedImmutableSnapshots()
    {
        var services = new ServiceCollection();
        DevelopmentDemoHost.AddServices(services);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        using var customerScope = provider.CreateScope();
        using var dashboardScope = provider.CreateScope();
        var writer = customerScope.ServiceProvider.GetRequiredService<IDemoWorkspaceWriter>();
        var customer = customerScope.ServiceProvider.GetRequiredService<IDemoBookingRepository>();
        var dashboard = dashboardScope.ServiceProvider.GetRequiredService<IDemoReservationRepository>();
        Assert.Same(customer, dashboard);
        var scope = new DemoScope(DemoId.New(), DemoId.New());
        var other = new DemoScope(DemoId.New(), DemoId.New());
        var guest = new DemoGuest(DemoId.New(), scope, "DEMO guest");
        var inventory = new DemoRoomInventory(DemoId.New(), scope, 1);
        writer.AddGuest(guest);
        writer.AddInventory(inventory);
        var draft = new DemoBookingDraft(DemoId.New(), scope, guest.Id, inventory.RoomCategoryId);
        writer.AddDraft(draft);
        Assert.Equal(draft, Assert.Single(dashboard.ListDrafts(scope)));
        Assert.Equal(draft, customer.FindDraft(scope, draft.Id));
        Assert.Contains("NOT A RESERVATION", draft.Label);
        Assert.Null(customer.FindDraft(other, draft.Id));
        Assert.Empty(dashboard.ListDrafts(other));
        Assert.Throws<InvalidOperationException>(() => writer.AddDraft(draft with { Id = DemoId.New(), Scope = other }));
        Assert.Throws<ArgumentException>(() => new DemoId("123"));
        Assert.Throws<ArgumentException>(() => writer.AddDraft(draft));
        using var restarted = services.BuildServiceProvider();
        Assert.Empty(restarted.GetRequiredService<IDemoReservationRepository>().ListDrafts(scope));
    }

    [Fact]
    public async Task IsolatedHostHasNoDatabasePaymentWorkersOrMvcAndHealthNeedsNoDatabase()
    {
        var builder = CreateBuilder();
        DevelopmentDemoHost.AddServices(builder.Services);
        Assert.DoesNotContain(builder.Services, x => x.ServiceType == typeof(ApplicationDbContext));
        Assert.DoesNotContain(builder.Services, x => x.ServiceType == typeof(UserManager<ApplicationUsers>));
        Assert.DoesNotContain(builder.Services, x => x.ServiceType == typeof(CashfreePaymentService));
        Assert.DoesNotContain(builder.Services, x => x.ServiceType == typeof(IHostedService) &&
            x.ImplementationType?.Namespace?.StartsWith("Dotnetdashboard") == true);
        await using var app = builder.Build();
        DevelopmentDemoHost.Configure(app);
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(x => x.Endpoints).OfType<RouteEndpoint>().ToArray();
        Assert.Contains(endpoints, e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>() != null);
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/health");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "{**path}");
        var health = Assert.Single(endpoints, x => x.RoutePattern.RawText == "/health");
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Response.Body = new MemoryStream();
        await health.RequestDelegate!(context);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("Not registered", body);
        Assert.Contains("DEVELOPMENT DEMO", body);
        var fallback = Assert.Single(endpoints, x => x.RoutePattern.RawText == "{**path}");
        context.Response.Body = new MemoryStream();
        await fallback.RequestDelegate!(context);
        Assert.Equal(503, context.Response.StatusCode);
    }

    private static WebApplicationBuilder CreateBuilder() => WebApplication.CreateSlimBuilder(
        new WebApplicationOptions { EnvironmentName = Environments.Development, ApplicationName = typeof(DevelopmentDemoHost).Assembly.GetName().Name });

    [Fact]
    public async Task LegacyMvcControllersOperateOnSharedDemoWorkspaceEndToEnd()
    {
        var istMidnightUtc = new DateTimeOffset(2026, 12, 12, 19, 0, 0, TimeSpan.Zero); // 00:30 IST next day (Dec 13)
        var clock = new FixedTimeProvider(istMidnightUtc);
        var demo = new DemoWorkspace(clock);
        var sessions = new DemoSessions(clock);
        var todayIst = demo.Today();
        Assert.Equal(new DateOnly(2026, 12, 13), todayIst);

        var stay = new DemoStayInput("DEMO-PROPERTY-1", "DEMO-CATEGORY-1", todayIst, todayIst.AddDays(1), 1, 1, 0, "Asha Demo", "9876543210", "asha@demo.local");
        var quote = demo.Quote("DEMO-CUST-1", stay);
        var key = Guid.NewGuid().ToString();
        var hold1 = demo.Hold("DEMO-CUST-1", quote.Id, key);
        var hold2 = demo.Hold("DEMO-CUST-1", quote.Id, key); // Hold recovery with same key
        Assert.Equal(hold1.Id, hold2.Id);
        var booking = demo.Submit("DEMO-CUST-1", hold1.Id, "Pay at Hotel");

        Microsoft.AspNetCore.Mvc.ControllerContext Ctx(string role)
        {
            var session = sessions.LoginStaff(sessions.StaffAccessCodes[role]);
            var http = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "DEMO-STAFF-" + role),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "Demo " + role),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role),
                    new System.Security.Claims.Claim(DemoSessions.SessionClaim, session.Token)
                ], IdentityConstants.ApplicationScheme))
            };
            http.Request.Method = HttpMethods.Get;
            return new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http };
        }
        static Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataDictionary Temp() =>
            new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(new DefaultHttpContext(),
                new TestTempDataProvider());

        var tenantContext = new DemoTenantContext();
        var guestBookings = new Dotnetdashboard.Controllers.GuestBookingsController(tenantContext: tenantContext, demo: demo)
        { ControllerContext = Ctx("FrontDesk"), TempData = Temp() };
        var listResult = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await guestBookings.Index(null, null, null, null, null, null));
        var rows = Assert.IsType<List<GuestBooking>>(listResult.Model);
        Assert.Single(rows);
        var numericBookingId = demo.NumericKey(booking.Id);
        var numericRoomId = demo.NumericKey("DEMO-ROOM-101");

        await guestBookings.AssignRoom(numericBookingId, numericRoomId);
        var roomService = new Dotnetdashboard.Controllers.RoomServiceController(tenantContext: tenantContext, demo: demo)
        { ControllerContext = Ctx("FrontDesk"), TempData = Temp() };
        await roomService.CheckIn(new CheckIn
        {
            RoomId = numericRoomId,
            CheckInDate = todayIst.ToDateTime(TimeOnly.MinValue),
            CheckOutDate = todayIst.AddDays(1).ToDateTime(TimeOnly.MinValue),
            Adults = 1,
            Children = 0,
            BoardPlan = "EP"
        }, numericBookingId);
        Assert.Equal("Checked in", demo.Owned("DEMO-CUST-1", booking.Id).Status);

        var dashboard = new Dotnetdashboard.Controllers.DashboardController(tenantContext: tenantContext, demo: demo) { ControllerContext = Ctx("HotelManager") };
        var dashView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await dashboard.Index());
        var cc = Assert.IsType<Dotnetdashboard.Application.Reporting.CommandCenterViewModel>(dashView.Model);
        Assert.Equal(1, cc.Telemetry.OccupiedRooms);

        var finance = new Dotnetdashboard.Controllers.FinanceController(tenantContext: tenantContext, demo: demo) { ControllerContext = Ctx("Accounts") };
        await finance.RecordPayment(new Dotnetdashboard.ViewModels.Finance.RecordPaymentRequest { FolioId = numericBookingId, Amount = 5000m, Method = "Cash", IdempotencyKey = Guid.NewGuid().ToString() });
        var invView = Assert.IsType<Microsoft.AspNetCore.Mvc.ViewResult>(await finance.PrintInvoice(numericBookingId));
        var inv = Assert.IsType<Dotnetdashboard.Application.Billing.InvoiceViewModel>(invView.Model);
        Assert.Equal(0m, inv.BalanceDue);

        await roomService.ExecuteCheckOut(numericBookingId);
        Assert.Equal("Checked out", demo.Owned("DEMO-CUST-1", booking.Id).Status);

        // Role isolation check: Accounts cannot pass ReservationsRead
        var authSource = new DemoHotelAuthorizationSource(sessions);
        var eval = new Dotnetdashboard.Application.Authorization.HotelPermissionEvaluator(authSource);
        Assert.False(await eval.HasAsync(Ctx("Accounts").HttpContext.User, Dotnetdashboard.Domain.Security.HotelPermissions.ReservationsRead, Dotnetdashboard.Application.Authorization.HotelAuthorizationScope.Property(1, 1)));
        Assert.True(await eval.HasAsync(Ctx("Accounts").HttpContext.User, Dotnetdashboard.Domain.Security.HotelPermissions.FinanceRead, Dotnetdashboard.Application.Authorization.HotelAuthorizationScope.Property(1, 1)));
        Assert.False(await eval.HasAsync(Ctx("FrontDesk").HttpContext.User, Dotnetdashboard.Domain.Security.HotelPermissions.PlatformManage, Dotnetdashboard.Application.Authorization.HotelAuthorizationScope.Platform()));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
