using System.Security.Claims;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public class HotelRoleAccessTests
{
    private static ClaimsPrincipal User(params string[] roles) => new(new ClaimsIdentity(
        roles.Select(r => new Claim(ClaimTypes.Role, r)), "test"));

    [Theory]
    [InlineData("Owner", "Admin")]
    [InlineData("ClientAdmin", "Admin")]
    [InlineData("TenantAdmin", "Admin")]
    [InlineData("PropertyManager", "Manager")]
    [InlineData("Finance", "Accounts")]
    [InlineData("Accounts", "Finance")]
    public async Task HierarchyAlignsExistingChecksWithoutPlatformAccess(string role, string effectiveRole)
    {
        var original = User(role);
        var transform = new HotelRoleClaimsTransformation();
        var effective = await transform.TransformAsync(original);
        Assert.True(effective.IsInRole(effectiveRole));
        Assert.False(effective.IsInRole("SharannOSSuperAdmin"));
        Assert.False(original.IsInRole(effectiveRole));
        Assert.Equal(effective.Claims.Count(), (await transform.TransformAsync(effective)).Claims.Count());
    }

    [Theory]
    [InlineData("Spa", "Spa", "Finance")]
    [InlineData("Laundry", "Laundry", "Housekeeping")]
    [InlineData("Transport", "Transport", "Valet")]
    [InlineData("Valet", "Valet", "Transport")]
    [InlineData("Maintenance", "Engineering", "Finance")]
    [InlineData("Housekeeping", "Housekeeping", "Engineering")]
    [InlineData("FrontDesk", "FrontDesk", "Finance")]
    [InlineData("KitchenChef", "Kitchen", "Accounts")]
    public async Task StaffCannotGainManagementOrReadOtherDepartments(string role, string own, string other)
    {
        var user = await new HotelRoleClaimsTransformation().TransformAsync(User(role));
        Assert.False(user.IsInRole("Admin"));
        Assert.False(user.IsInRole("Manager"));
        Assert.True(HotelRoleAccess.CanReadAttention(user, own, ""));
        Assert.False(HotelRoleAccess.CanReadAttention(user, other, ""));
        Assert.DoesNotContain(other.ToLowerInvariant(), HotelRoleAccess.NotificationDepartments(user));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Admin")]
    [InlineData("ClientAdmin")]
    [InlineData("TenantAdmin")]
    public async Task ManagementCanOpenLegacyHotelControllers(string role)
    {
        using var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var auth = services.GetRequiredService<IAuthorizationService>();
        var principal = await new HotelRoleClaimsTransformation().TransformAsync(User(role));
        foreach (var controller in new[] { typeof(SpaController), typeof(TransportController), typeof(RoomServiceController), typeof(FinanceController) })
        {
            var attributes = controller.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<IAuthorizeData>();
            var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
            Assert.True((await auth.AuthorizeAsync(principal, null, policy!)).Succeeded, controller.Name);
        }
    }

    [Theory]
    [InlineData("Spa", "/Spa")]
    [InlineData("Laundry", "/Laundry")]
    [InlineData("Transport", "/Transport/Index?tab=transport")]
    [InlineData("Valet", "/Transport/Index?tab=valet")]
    [InlineData("Finance", "/Finance")]
    public void DepartmentLoginGoesToWorkspace(string role, string url) =>
        Assert.Equal(url, AdminAuthController.GetRoleRedirectUrl(role));

    [Fact]
    public void OwnerTakesPrecedenceOverExistingAdminRole() =>
        Assert.Equal("Owner", AdminAuthController.GetPrimaryRole(new[] { "Admin", "Owner" }));

    [Fact]
    public void MobilityDepartmentsAreSeparated()
    {
        Assert.False(HotelRoleAccess.CanAccessMobility(User("Transport"), true));
        Assert.False(HotelRoleAccess.CanAccessMobility(User("Valet"), false));
        Assert.True(HotelRoleAccess.CanAccessMobility(User("Transport"), false));
        Assert.True(HotelRoleAccess.CanAccessMobility(User("Valet"), true));
    }

    [Theory]
    [InlineData("Spa", typeof(SpaController), true)]
    [InlineData("Laundry", typeof(LaundryController), true)]
    [InlineData("Spa", typeof(FinanceController), false)]
    [InlineData("Housekeeping", typeof(AdminAuthController), false)]
    [InlineData("Transport", typeof(SpaController), false)]
    public async Task DepartmentRolePoliciesEnforceExpectedBoundary(string role, Type controller, bool allowed)
    {
        using var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var principal = await new HotelRoleClaimsTransformation().TransformAsync(User(role));
        var attributes = controller == typeof(AdminAuthController)
            ? controller.GetMethod(nameof(AdminAuthController.RegisterUpdate))!.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<IAuthorizeData>()
            : controller.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<IAuthorizeData>();
        var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(), attributes);
        Assert.Equal(allowed, (await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, policy!)).Succeeded);
    }
}
