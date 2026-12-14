using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;

namespace SharannOS.Tests;

// Pure role/scope rules and claims transformation only. No Identity store, host or database is constructed.
public sealed class PrimaryStaffRoleTests
{
    private static ClaimsPrincipal Actor(params string[] roles) => new(new ClaimsIdentity(
        roles.Select(r => new Claim(ClaimTypes.Role, r)), "offline-test"));

    [Theory]
    [InlineData("OrganizationAdmin", "ClientAdmin", "TenantAdmin", "Admin")]
    [InlineData("HotelManager", "PropertyManager", "Manager", "Manager")]
    public async Task PrimaryRoleExpandsToLegacyChecksWithoutPlatformAuthority(string role, string first, string second, string third)
    {
        var original = Actor(role);
        var transform = new HotelRoleClaimsTransformation();
        var result = await transform.TransformAsync(original);
        Assert.True(result.IsInRole(role));
        foreach (var expected in new[] { first, second, third }) Assert.True(result.IsInRole(expected));
        Assert.False(result.IsInRole(HotelRoles.SharannOSSuperAdmin));
        Assert.False(original.IsInRole(first));
        Assert.Equal(result.Claims.Count(), (await transform.TransformAsync(result)).Claims.Count());
        Assert.True(HotelRoleAccess.CanManageHotel(original));
    }

    [Fact]
    public void PrimaryRolesMatchTheirLegacyPermissionSetsExactly()
    {
        foreach (var permission in HotelPermissions.All)
        {
            Assert.Equal(HotelRolePermissions.Has(["ClientAdmin", "TenantAdmin"], permission),
                HotelRolePermissions.Has(["OrganizationAdmin"], permission));
            Assert.Equal(HotelRolePermissions.Has(["PropertyManager", "Manager"], permission),
                HotelRolePermissions.Has(["HotelManager"], permission));
        }
        Assert.True(HotelRolePermissions.Has(["HotelManager"], HotelPermissions.LaundryCatalogManage));
    }

    [Fact]
    public async Task SuperAdminNeverGainsAdminThroughAliasAndObsoleteDerivedClaimsAreRemoved()
    {
        var principal = Actor("SharannOSSuperAdmin");
        principal.AddIdentity(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "HotelRoleHierarchy"));
        var transformed = await new HotelRoleClaimsTransformation().TransformAsync(principal);
        Assert.True(transformed.IsInRole("SharannOSSuperAdmin"));
        Assert.False(transformed.IsInRole("Admin"));
        Assert.True(principal.IsInRole("Admin")); // Input principal is not mutated.
        var explicitAdmin = await new HotelRoleClaimsTransformation().TransformAsync(Actor("SharannOSSuperAdmin", "Admin"));
        Assert.True(explicitAdmin.IsInRole("Admin")); // Actual assignments are not deleted.
        foreach (var code in new[] { HotelPermissions.StaffManage, HotelPermissions.RoomsConfigure,
            HotelPermissions.PaymentRecord, HotelPermissions.InvoiceIssue, HotelPermissions.AmendmentApply })
            Assert.False(HotelRolePermissions.Has(["SharannOSSuperAdmin"], code));
        Assert.True(HotelRolePermissions.Has(["SharannOSSuperAdmin"], HotelPermissions.PlatformManage));
        Assert.True(HotelRolePermissions.Has(["SharannOSSuperAdmin"], HotelPermissions.OrganizationManage));
        Assert.True(HotelRolePermissions.Has(["SharannOSSuperAdmin"], HotelPermissions.ReportsPortfolioExport));
    }

    [Theory]
    [InlineData("OrganizationAdmin", true)]
    [InlineData("HotelManager", false)]
    public void PrimaryRolesRequireExistingTrustedScope(string role, bool organizationWide)
    {
        Assert.Equal(organizationWide, HotelRoles.IsOrganizationAdministrator(role));
        var grant = organizationWide ? HotelAuthorizationScope.Organization(1) : HotelAuthorizationScope.Property(1, 11);
        var snapshot = new HotelAuthorizationSnapshot("staff", true, [new(1, true), new(2, true)],
            [new(1, 11, true), new(1, 12, true), new(2, 21, true)], [new(grant, [role])]);
        Assert.True(HotelAuthorizationRules.Has(snapshot, HotelPermissions.ReservationsManage, HotelAuthorizationScope.Property(1, 11)));
        Assert.Equal(organizationWide, HotelAuthorizationRules.Has(snapshot, HotelPermissions.ReservationsManage, HotelAuthorizationScope.Property(1, 12)));
        Assert.False(HotelAuthorizationRules.Has(snapshot, HotelPermissions.ReservationsManage, HotelAuthorizationScope.Property(2, 21)));
        Assert.False(HotelAuthorizationRules.Has(snapshot with { Grants = [] }, HotelPermissions.ReservationsManage, HotelAuthorizationScope.Property(1, 11)));
        Assert.False(HotelAuthorizationRules.Has(snapshot with { IsActive = false }, HotelPermissions.ReservationsManage, HotelAuthorizationScope.Property(1, 11)));
    }

    [Theory]
    [InlineData("OrganizationAdmin", "ClientAdmin", "/ClientAdmin")]
    [InlineData("HotelManager", "PropertyManager", "/Dashboard")]
    public void PrimaryNamesUseExistingLoginDestinations(string primary, string legacy, string route)
    {
        Assert.Equal(primary, AdminAuthController.GetPrimaryRole([legacy, primary]));
        Assert.Equal(route, AdminAuthController.GetRoleRedirectUrl(primary));
    }

    [Fact]
    public void CustomerIsNotAStaffRoleAndAccountsRefundDefaultsAreUnchanged()
    {
        Assert.Equal(22, HotelRoles.All.Count);
        Assert.DoesNotContain("Customer", HotelRoles.All);
        Assert.Empty(HotelRoles.ExpandAliases(["Customer"]));
        Assert.True(HotelRolePermissions.Has(["Accounts"], HotelPermissions.RefundReview));
        foreach (var permission in new[] { HotelPermissions.RefundRequest, HotelPermissions.AmendmentRefundStart,
            HotelPermissions.AmendmentApply, HotelPermissions.AmendmentDecline })
            Assert.False(HotelRolePermissions.Has(["Accounts"], permission));
    }

    [Fact]
    public void MobileLoginAddsOnlyTheTwoPrimaryRolesToItsExistingAllowlist()
    {
        foreach (var role in new[] { "SharannOSSuperAdmin", "ClientAdmin", "TenantAdmin", "PropertyManager", "Admin",
            "Manager", "FrontDesk", "Housekeeping", "OrganizationAdmin", "HotelManager" })
            Assert.True(StaffMobileAuthentication.IsSupportedRole(role));
        foreach (var role in new[] { "Customer", "Owner", "Accounts", "Finance", "User", "Unknown" })
            Assert.False(StaffMobileAuthentication.IsSupportedRole(role));
    }
}
