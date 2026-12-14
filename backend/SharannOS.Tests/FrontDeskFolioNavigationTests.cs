using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.DevelopmentDemo;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public class FrontDeskFolioNavigationTests
{
    private sealed class TempProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
    [Fact]
    public async Task SelectedStayDrawerHasOnlyThatStayLedgerAndExistingFrontDeskActions()
    {
        var workspace = new DemoWorkspace();
        DemoBookingRecord Create(string property, string name, string room) {
            var s = new DemoStayInput("DEMO-PROPERTY-" + property, "DEMO-CATEGORY-" + property,
                workspace.Today(), workspace.Today().AddDays(1), 1, 1, 0, name, "9999999999");
            var b = workspace.StaffCreate(s.PropertyId, s, room, true);
            return workspace.StaffCheckIn(s.PropertyId, b.Id, room);
        }
        var selected = Create("1", "Selected fictional guest", "DEMO-ROOM-101");
        var another = Create("1", "Another fictional guest", "DEMO-ROOM-102");
        var otherProperty = Create("2", "Other property guest", "DEMO-ROOM-201");
        workspace.StaffOperation(selected.Stay.PropertyId, selected.Id, "payment", [], "pmt-selected-stay", 10000, "Selected demo cash");
        workspace.StaffOperation(another.Stay.PropertyId, another.Id, "payment", [], "pmt-another-stay", 20000, "Other demo cash");

        var sessions = new DemoSessions(TimeProvider.System);
        var session = sessions.LoginStaff(sessions.StaffAccessCodes["FrontDesk"]);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "DEMO-STAFF-FrontDesk"), new(ClaimTypes.Role, "FrontDesk"), new(DemoSessions.SessionClaim, session.Token)], "demo"));
        var services = new ServiceCollection();
        services.AddSingleton<IHotelAuthorizationSource>(new DemoHotelAuthorizationSource(sessions));
        services.AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>();
        using var provider = services.BuildServiceProvider();
        var c = new FinanceController(demo: workspace, tenantContext: new DemoTenantContext()) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = provider } }
        };
        c.TempData = new TempDataDictionary(c.HttpContext, new TempProvider());
        var result = Assert.IsType<PartialViewResult>(await c.FolioDrawerByStay(workspace.NumericKey(selected.Id)));
        Assert.Equal("_FolioDrawer", result.ViewName);
        var model = Assert.IsType<FolioDrawerViewModel>(result.Model);
        Assert.Equal(workspace.NumericKey(selected.Id), model.CheckInId);
        Assert.Contains(selected.Stay.GuestName, model.GuestName);
        Assert.Equal(5000m, model.GrandTotal); Assert.Equal(0m, model.TaxTotal);
        Assert.Equal(100m, model.TotalPaid); Assert.Equal(4900m, model.OutstandingBalance);
        Assert.Equal("Selected demo cash", Assert.Single(model.Payments).Reference);
        Assert.Single(model.Items); Assert.True(model.CanRecordPayment); Assert.False(model.CanVoidOrDiscount);
        Assert.True(c.ViewData["CanReprintInvoice"] is true); Assert.False(c.ViewData["CanIssueInvoice"] is true);
        var second = Assert.IsType<FolioDrawerViewModel>(Assert.IsType<PartialViewResult>(await c.FolioDrawerByStay(workspace.NumericKey(another.Id))).Model);
        Assert.Equal(200m, second.TotalPaid); Assert.DoesNotContain(selected.Stay.GuestName, second.GuestName);
        Assert.IsType<NotFoundObjectResult>(await c.FolioDrawerByStay(workspace.NumericKey(otherProperty.Id)));
        Assert.IsType<NotFoundObjectResult>(await c.FolioDrawerByStay(int.MaxValue));
        Assert.False(HotelRolePermissions.Has(["FrontDesk"], HotelPermissions.InvoiceIssue));
        Assert.True(HotelRolePermissions.Has(["Accounts"], HotelPermissions.FinanceRead));
        Assert.True(HotelRolePermissions.Has(["HotelManager"], HotelPermissions.FinanceRead));
    }
}
