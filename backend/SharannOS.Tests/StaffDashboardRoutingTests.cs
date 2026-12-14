using System.Reflection;
using System.Security.Claims;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

// MVC role policy/route metadata and pure navigation rules only; no host, database or controller services.
public sealed class StaffDashboardRoutingTests
{
    private static ClaimsPrincipal User(string role) => new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "offline-test"));

    [Theory]
    [InlineData("SharannOSSuperAdmin", "/SharannOSSuperAdmin")]
    [InlineData("OrganizationAdmin", "/ClientAdmin")]
    [InlineData("HotelManager", "/Dashboard")]
    [InlineData("FrontDesk", "/GuestBookings")]
    [InlineData("Accounts", "/Finance")]
    [InlineData("ClientAdmin", "/ClientAdmin")]
    [InlineData("TenantAdmin", "/ClientAdmin")]
    [InlineData("PropertyManager", "/Dashboard")]
    [InlineData("Finance", "/Finance")]
    public void LoginUsesExistingApprovedLanding(string role, string path) =>
        Assert.Equal(path, AdminAuthController.GetRoleRedirectUrl(role));

    [Theory]
    [InlineData("SharannOSSuperAdmin", typeof(SharannOSSuperAdminController), true)]
    [InlineData("OrganizationAdmin", typeof(SharannOSSuperAdminController), false)]
    [InlineData("HotelManager", typeof(SharannOSSuperAdminController), false)]
    [InlineData("FrontDesk", typeof(SharannOSSuperAdminController), false)]
    [InlineData("Accounts", typeof(SharannOSSuperAdminController), false)]
    [InlineData("OrganizationAdmin", typeof(ClientAdminController), true)]
    [InlineData("HotelManager", typeof(ClientAdminController), false)]
    [InlineData("OrganizationAdmin", typeof(DashboardController), true)]
    [InlineData("HotelManager", typeof(DashboardController), true)]
    [InlineData("FrontDesk", typeof(GuestBookingsController), true)]
    [InlineData("Accounts", typeof(GuestBookingsController), false)]
    [InlineData("Accounts", typeof(DashboardController), false)]
    [InlineData("Accounts", typeof(FinanceController), true)]
    [InlineData("OrganizationAdmin", typeof(FinanceController), true)]
    [InlineData("HotelManager", typeof(FinanceController), true)]
    [InlineData("SharannOSSuperAdmin", typeof(FinanceController), false)]
    [InlineData("SharannOSSuperAdmin", typeof(GuestBookingsController), false)]
    [InlineData("Customer", typeof(DashboardController), false)]
    [InlineData("Customer", typeof(ClientAdminController), false)]
    [InlineData("Customer", typeof(FinanceController), false)]
    public async Task PrimaryRoleControllerGatesMatchApprovedWorkspaces(string role, Type controller, bool allowed)
    {
        using var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var attributes = controller.GetCustomAttributes<AuthorizeAttribute>().Cast<IAuthorizeData>();
        var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
        // Raw primary roles must pass their explicit controller gates without relying on a synthetic alias.
        Assert.Equal(allowed, (await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(User(role), null, policy!)).Succeeded);
    }

    [Theory]
    [InlineData("OrganizationAdmin", "ClientAdmin")]
    [InlineData("OrganizationAdmin", "TenantAdmin")]
    [InlineData("HotelManager", "PropertyManager")]
    [InlineData("HotelManager", "Manager")]
    public void SidebarPrimaryRolesMatchLegacyNavigation(string primary, string legacy)
    {
        static bool[] Flags(StaffDashboardNavigation n) => [n.IsClientAdmin, n.IsAdmin, n.IsManager, n.CanManageProperty,
            n.CanUseOperations, n.CanUseDashboardQueue, n.CanAccessAutomation, n.CanAccessPurchases, n.CanAccessFinance];
        Assert.Equal(Flags(StaffDashboardNavigation.From(User(legacy))), Flags(StaffDashboardNavigation.From(User(primary))));
    }

    [Fact]
    public void SuperAdminAndCustomerDoNotAcquirePropertySidebarGroups()
    {
        var platform = StaffDashboardNavigation.From(User("SharannOSSuperAdmin"));
        Assert.True(platform.IsSuperAdmin);
        Assert.False(platform.IsAdmin);
        Assert.False(platform.IsManager);
        Assert.False(platform.CanUseOperations);
        Assert.False(platform.CanUsePropertyContext);
        Assert.False(platform.CanAccessFinance);
        Assert.False(platform.CanAccessAutomation);
        var customer = StaffDashboardNavigation.From(User("Customer"));
        Assert.False(customer.IsSuperAdmin);
        Assert.False(customer.CanUseOperations);
        Assert.False(customer.CanUsePropertyContext);
        Assert.False(customer.CanManageProperty);
    }

    [Fact]
    public void ExistingGenericStaffUserRetainsItsScopedHeaderButNoOperationalMenus()
    {
        var user = StaffDashboardNavigation.From(User("User"));
        Assert.True(user.CanUsePropertyContext);
        Assert.False(user.CanUseOperations);
        Assert.False(user.CanManageProperty);
    }

    [Fact]
    public void AccountsGetsFinanceAndPurchasesVisibilityWithoutPropertyAdministration()
    {
        var accounts = StaffDashboardNavigation.From(User("Accounts"));
        Assert.True(accounts.CanAccessFinance);
        Assert.True(accounts.CanAccessPurchases);
        Assert.True(accounts.CanUseOperations);
        Assert.False(accounts.CanManageProperty);
        Assert.False(accounts.CanAccessAutomation);
    }

    [Fact]
    public async Task PropertyDashboardRoutesPlatformOnlyUserBeforeBusinessServices()
    {
        var controller = new DashboardController(null!, null!, null!)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = User("SharannOSSuperAdmin") } } };
        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Index());
        Assert.Equal("SharannOSSuperAdmin", redirect.ControllerName);
        Assert.Equal("Index", redirect.ActionName);
    }
}
