using System.Security.Claims;
using System.Text.Json;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace SharannOS.Tests;

// No server Start/Run, EF provider, database or external service in these tests.
public class DemoPackages345Tests
{
    private sealed class TempProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext c) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext c, IDictionary<string, object> data) { }
    }
    private static T Prepare<T>(T c, DemoWorkspace w, string role = "FrontDesk") where T : Controller
    {
        var sessions = new DemoSessions(TimeProvider.System);
        var session = sessions.LoginStaff(sessions.StaffAccessCodes[role]);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "DEMO-STAFF-" + role),
            new(ClaimTypes.Role, role), new(DemoSessions.SessionClaim, session.Token)], "demo"));
        var services = new ServiceCollection();
        services.AddSingleton<IHotelAuthorizationSource>(new DemoHotelAuthorizationSource(sessions));
        services.AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>();
        services.AddSingleton<IDemoBookingLifecycle>(w);
        var provider = services.BuildServiceProvider();
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = provider }, RouteData = new RouteData(), ActionDescriptor = new ControllerActionDescriptor() };
        c.Url = new Microsoft.AspNetCore.Mvc.Routing.UrlHelper(c.ControllerContext);
        c.TempData = new TempDataDictionary(c.HttpContext, new TempProvider()); return c;
    }
    private static RoomServiceController Rooms(DemoWorkspace w) => Prepare(new RoomServiceController(demo: w, tenantContext: new DemoTenantContext()), w);
    private static FinanceController Finance(DemoWorkspace w) => Prepare(new FinanceController(demo: w, tenantContext: new DemoTenantContext()), w, "Accounts");
    private static DemoStayInput Stay(DemoWorkspace w, string property = "1") => new("DEMO-PROPERTY-" + property, "DEMO-CATEGORY-" + property,
        w.Today(), w.Today().AddDays(2), 1, 1, 0, "Fictional guest", "9999999999");
    private static JsonElement Json(JsonResult r) => JsonSerializer.SerializeToElement(r.Value);

    [Fact]
    public async Task CheckInCheckoutAndFinanceShareStateWithoutDatabaseServices()
    {
        var w = new DemoWorkspace(); var stay = Stay(w); var b = w.StaffCreate(stay.PropertyId, stay, null, true);
        Assert.Equal(b.Id, w.ResolveBookingId(w.NumericKey(b.Id))); // No mapping side effect from a view is required.
        var controller = Rooms(w);
        var get = Assert.IsType<ViewResult>(await controller.CheckIn(w.NumericKey(b.Id)));
        var model = Assert.IsType<CheckIn>(get.Model); model.RoomId = w.NumericKey("DEMO-ROOM-101");
        model.AdvancePaid = 100;
        await controller.CheckIn(model, w.NumericKey(b.Id)); Assert.NotNull(controller.TempData["ErrorMessage"]);
        Assert.Equal("Confirmed", w.Reservations(stay.PropertyId).Single().Status);
        model.AdvancePaid = 0; controller = Rooms(w); await controller.CheckIn(model, w.NumericKey(b.Id));
        Assert.NotNull(controller.TempData["SuccessMessage"]); Assert.Equal("Checked in", w.Reservations(stay.PropertyId).Single().Status);
        Assert.Equal(w.NumericKey(b.Id), controller.TempData["CheckedInStayId"]);
        var departure = DemoMvcMapper.ToDeparture(w, w.Reservations(stay.PropertyId).Single());
        Assert.Equal(stay.Adults, departure.Adults);
        Assert.Equal(stay.Email, departure.Email);
        var ledger = DemoMvcMapper.ToFinanceWorkspace(w, Finance(w).User, "ledger", null).GuestLedger;
        Assert.Equal(10000m, Assert.Single(ledger).OutstandingBalance);
        Assert.IsType<ViewResult>(await controller.Departures());
        controller = Rooms(w); await controller.ExecuteCheckOut(w.NumericKey(b.Id)); Assert.NotNull(controller.TempData["ErrorMessage"]);

        var finance = Finance(w); var request = new RecordPaymentRequest { StayId = w.NumericKey(b.Id), Amount = 1000m, Method = "Cash", IdempotencyKey = "pmt-demo-request-0001" };
        var first = Json(Assert.IsType<JsonResult>(await finance.RecordPayment(request)));
        Assert.Equal(9000m, first.GetProperty("newBalance").GetDecimal());
        await finance.RecordPayment(request); Assert.Single(w.Reservations(stay.PropertyId).Single().Payments);
        request.Amount = 1001m; Assert.IsType<ConflictObjectResult>(await finance.RecordPayment(request));
        request.Amount = 9000m; request.IdempotencyKey = "pmt-demo-request-0002"; await finance.RecordPayment(request);
        var drawer = Assert.IsType<PartialViewResult>(await finance.FolioDrawerByStay(request.StayId));
        var folio = Assert.IsType<FolioDrawerViewModel>(drawer.Model);
        Assert.Equal(0m, folio.OutstandingBalance); Assert.Equal(2, folio.Payments.Count); Assert.All(folio.Payments, p => Assert.Equal("SIMULATED", p.Method));
        ledger = DemoMvcMapper.ToFinanceWorkspace(w, finance.User, "ledger", null).GuestLedger;
        Assert.Equal(0m, Assert.Single(ledger).OutstandingBalance);
        controller = Rooms(w); await controller.ExecuteCheckOut(request.StayId);
        Assert.Equal("Checked out", w.Reservations(stay.PropertyId).Single().Status);
        await finance.RecordPayment(request); Assert.Equal(2, w.Reservations(stay.PropertyId).Single().Payments.Length);
        finance.Request.Method = "GET";
        var invoice = Assert.IsType<ViewResult>(await finance.PrintInvoice(request.StayId));
        var data = Assert.IsType<InvoiceViewModel>(invoice.Model); Assert.Equal(0m, data.BalanceDue);
        Assert.Contains("DEMO", data.InvoiceNumber); Assert.Equal(data.SubTotal, data.Items.Sum(i => i.Quantity * i.UnitPrice));
        finance.Request.Method = "POST"; Assert.Equal(409, Assert.IsType<ObjectResult>(await finance.PrintInvoice(request.StayId)).StatusCode);
    }

    [Fact]
    public async Task RoomCandidatesAndCheckInRejectWrongDatesRoomsAndProperty()
    {
        var w = new DemoWorkspace(); var s = Stay(w); var c = Rooms(w);
        var a = Json(Assert.IsType<JsonResult>(await c.CandidateRooms(1, 0, s.CheckIn.ToDateTime(TimeOnly.MinValue), s.CheckOut.ToDateTime(TimeOnly.MinValue), 1)));
        Assert.Equal(2, a.GetProperty("candidates").GetArrayLength());
        var b = w.StaffCreate(s.PropertyId, s, "DEMO-ROOM-101", true);
        a = Json(Assert.IsType<JsonResult>(await c.CandidateRooms(1, 0, s.CheckIn.ToDateTime(TimeOnly.MinValue), s.CheckOut.ToDateTime(TimeOnly.MinValue), 1)));
        Assert.Single(a.GetProperty("candidates").EnumerateArray());
        Assert.IsType<BadRequestObjectResult>(await c.CandidateRooms(99, 0, s.CheckIn.ToDateTime(TimeOnly.MinValue), s.CheckOut.ToDateTime(TimeOnly.MinValue), 1));
        var model = DemoMvcMapper.ToCheckIn(w, b); model.RoomId = w.NumericKey("DEMO-ROOM-102");
        await c.CheckIn(model, w.NumericKey(b.Id)); Assert.NotNull(c.TempData["ErrorMessage"]); Assert.Equal("Confirmed", w.Reservations(s.PropertyId).Single().Status);
        var other = w.StaffCreate("DEMO-PROPERTY-2", Stay(w, "2"), null, true);
        Assert.IsType<NotFoundResult>(await c.CheckIn(w.NumericKey(other.Id)));
        var unassigned = w.StaffCreate(s.PropertyId, s with { CheckIn = s.CheckIn.AddDays(1), CheckOut = s.CheckOut.AddDays(1) }, null, true);
        Assert.Throws<DemoFault>(() => w.StaffCheckIn(s.PropertyId, unassigned.Id, "DEMO-ROOM-102"));
        Assert.Empty(w.Reservations(s.PropertyId).Single(x => x.Id == unassigned.Id).AssignedRooms); // rollback after future arrival rejection
    }

    [Fact]
    public async Task FinanceRejectsMismatchInvalidAmountsAndUnsupportedOperations()
    {
        var w = new DemoWorkspace(); var s = Stay(w); var b = w.StaffCreate(s.PropertyId, s, "DEMO-ROOM-101", true); var c = Finance(w);
        var key = w.NumericKey(b.Id);
        Assert.IsType<NotFoundObjectResult>(await c.FolioDrawer(key)); // no folio before check-in
        Assert.IsType<BadRequestObjectResult>(await c.RecordPayment(new() { StayId = key, FolioId = key + 1, Amount = 1 }));
        w.StaffCheckIn(s.PropertyId, b.Id, "DEMO-ROOM-101");
        foreach (var amount in new[] { -1m, 1.001m, 1000001m })
            Assert.IsType<BadRequestObjectResult>(await c.RecordPayment(new() { StayId = key, Amount = amount, IdempotencyKey = "pmt-demo-valid-key" }));
        Assert.IsType<BadRequestObjectResult>(await c.RecordPayment(new() { StayId = key, Amount = 1 }));
        foreach (var result in new IActionResult[] { await c.RequestReservationRefund(1, 1, "demo"), await c.RetryReservationRefund("demo"), await c.RefreshReservationRefund("demo"), await c.VoidCharge(new()), await c.ApplyDiscount(new()) })
            Assert.Equal(409, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Empty(w.Reservations(s.PropertyId).Single().Payments);
    }

    [Fact]
    public async Task DashboardSearchAndUnsupportedActionsAreSafe()
    {
        var w = new DemoWorkspace(); var s = Stay(w); w.StaffCreate(s.PropertyId, s, null, true);
        var c = Prepare(new DashboardController(demo: w, tenantContext: new DemoTenantContext()), w, "HotelManager");
        Assert.Single(Json(Assert.IsType<JsonResult>(await c.OmniSearch("Fictional"))).EnumerateArray());
        Assert.IsType<NotFoundResult>(await c.OmniSearch("Fictional", 2));
        foreach (var r in new IActionResult[] { await c.ExportOwnerPortfolio(), await c.ReviewPortfolioMaintenance(1, true), await c.ReviewPortfolioInspection(1, true, "demo"), await c.RoomInspection(1), await Rooms(w).LookupGuestProfile("9999999999"), await Rooms(w).QuoteUpgrade(1, 2), await Rooms(w).ExecuteUpgrade(1, 2, "demo", "demo", null, null) })
            Assert.Equal(409, Assert.IsType<ObjectResult>(r).StatusCode);
    }

    [Theory]
    [InlineData("AdminAuth", "Logout")]
    [InlineData("GuestServices", "Index")]
    [InlineData("PropertyContext", "Select")]
    [InlineData("Finance", "VoidCharge")]
    [InlineData("RoomService", "ExecuteUpgrade")]
    public async Task UnsupportedRoutesStopBeforeControllerActivation(string controller, string action)
    {
        var descriptor = new ControllerActionDescriptor { ControllerName = controller, ActionName = action };
        var context = new ResourceExecutingContext(new ActionContext(new DefaultHttpContext(), new RouteData(), descriptor), [], []);
        await new DemoMvcSafety().OnResourceExecutionAsync(context, () => throw new Exception("Controller must not be activated"));
        Assert.Equal(409, Assert.IsType<ObjectResult>(context.Result).StatusCode);
    }

    [Fact]
    public async Task RevokedSessionsAndPlatformRoleCannotResolvePropertyContext()
    {
        var sessions = new DemoSessions(TimeProvider.System); var staff = sessions.LoginStaff(sessions.StaffAccessCodes["FrontDesk"]);
        ClaimsPrincipal User(DemoSession session) => new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "DEMO-STAFF-" + session.Role), new(ClaimTypes.Role, session.Role), new(DemoSessions.SessionClaim, session.Token)], "demo"));
        var source = new DemoHotelAuthorizationSource(sessions); var user = User(staff);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };
        var tenant = new DemoTenantContext(accessor, sessions);
        Assert.Equal(1, (await tenant.GetCurrentAsync()).PropertyId); Assert.False(await tenant.CanAccessPropertyAsync(2));
        sessions.Revoke(staff.Token); Assert.False((await source.ReadAsync(user)).IsActive);
        await Assert.ThrowsAsync<HotelScopeUnavailableException>(() => tenant.GetCurrentAsync());
        accessor.HttpContext.User = User(sessions.LoginStaff(sessions.StaffAccessCodes["SharannOSSuperAdmin"]));
        Assert.False(await tenant.CanAccessPropertyAsync(1));
    }

    [Fact]
    public async Task PaymentActionFilterUsesApprovedRolesAndExactWorkspaceOwnership()
    {
        var w = new DemoWorkspace(); var s = Stay(w); var b = w.StaffCreate(s.PropertyId, s, null, true);
        var other = w.StaffCreate("DEMO-PROPERTY-2", Stay(w, "2"), null, true);
        foreach (var role in new[] { "FrontDesk", "Accounts", "HotelManager", "OrganizationAdmin", "SharannOSSuperAdmin" })
        {
            var c = Prepare(new FinanceController(demo: w, tenantContext: new DemoTenantContext()), w, role);
            var descriptor = new ControllerActionDescriptor { ControllerName = "Finance", ActionName = "RecordPayment" };
            async Task<(IActionResult? Result, bool Called)> Apply(int key)
            {
                var context = new ActionExecutingContext(new ActionContext(c.HttpContext, new RouteData(), descriptor), [],
                    new Dictionary<string, object?> { ["request"] = new RecordPaymentRequest { StayId = key } }, c);
                var called = false;
                await new DemoMvcOperationAuthorization().OnActionExecutionAsync(context, () => {
                    called = true; return Task.FromResult(new ActionExecutedContext(context, [], c)); });
                return (context.Result, called);
            }
            var allowed = await Apply(w.NumericKey(b.Id));
            if (role == "SharannOSSuperAdmin") { Assert.IsType<ForbidResult>(allowed.Result); Assert.False(allowed.Called); }
            else { Assert.True(allowed.Called); Assert.Null(allowed.Result); }
            var rejected = await Apply(w.NumericKey(other.Id)); Assert.False(rejected.Called);
        }
    }

    [Fact]
    public async Task DemoMvcRegistrationBuildsOnlyMemoryServicesAndPreservesAuthorizationFilters()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Dotnetdashboard.csproj"))) root = root.Parent;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = typeof(DevelopmentDemoHost).Assembly.GetName().Name, ContentRootPath = root!.FullName, EnvironmentName = "Development" });
        DevelopmentDemoHost.AddServices(builder.Services);
        Assert.DoesNotContain(builder.Services, s => s.ServiceType == typeof(Dotnetdashboard.Data.ApplicationDbContext));
        Assert.DoesNotContain(builder.Services, s => s.ServiceType == typeof(Dotnetdashboard.Application.Reservations.InventoryHoldService));
        Assert.DoesNotContain(builder.Services, s => s.ServiceType == typeof(Dotnetdashboard.Repository.Service.CashfreePaymentService));
        await using var app = builder.Build(); // Build only: never Start/Run/listen.
        var actions = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToArray();
        var payment = Assert.Single(actions, a => a.ControllerName == "Finance" && a.ActionName == "RecordPayment");
        Assert.Contains(payment.FilterDescriptors, f => f.Filter is DemoMvcOperationAuthorization);
        Assert.Contains(payment.FilterDescriptors, f => f.Filter is ValidateAntiForgeryTokenAttribute);
        Assert.Contains(payment.FilterDescriptors, f => f.Filter is DemoMvcSafety);
        Assert.DoesNotContain(payment.FilterDescriptors, f => f.Filter is HotelRemainingAuthorizationAttribute);
    }
}
