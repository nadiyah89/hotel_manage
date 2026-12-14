using System.Security.Claims;
using Dotnetdashboard.Domain.Security;

namespace Dotnetdashboard.Application.Identity;

// Presentation/access-check compatibility only. Server-side scoped permission guards remain authoritative.
public sealed class StaffDashboardNavigation
{
    private readonly IReadOnlySet<string> roles;
    private StaffDashboardNavigation(IReadOnlySet<string> roles) => this.roles = roles;
    public static StaffDashboardNavigation From(ClaimsPrincipal user) => new(HotelRoles.ExpandAliases(
        user.Identity?.IsAuthenticated == true ? HotelRoles.All.Where(user.IsInRole) : []));
    public bool Has(string role) => roles.Contains(role);
    public bool IsSuperAdmin => Has(HotelRoles.SharannOSSuperAdmin);
    public bool IsClientAdmin => Has(HotelRoles.OrganizationAdmin) || Has(HotelRoles.ClientAdmin) || Has(HotelRoles.TenantAdmin);
    public bool IsAdmin => Has(HotelRoles.Admin) || Has(HotelRoles.Owner);
    public bool IsManager => Has(HotelRoles.HotelManager) || Has(HotelRoles.Manager) || Has(HotelRoles.PropertyManager) || IsClientAdmin;
    public bool IsAccounts => Has(HotelRoles.Accounts) || Has(HotelRoles.Finance);
    public bool CanManageProperty => IsAdmin || IsManager || IsClientAdmin;
    public bool CanUseOperations => roles.Any(r => r != HotelRoles.SharannOSSuperAdmin && r != HotelRoles.User);
    public bool CanUsePropertyContext => roles.Count > 0 && (!IsSuperAdmin || CanUseOperations);
    public bool CanUseDashboardQueue => CanManageProperty || Has(HotelRoles.FrontDesk) || Has(HotelRoles.Concierge);
    public bool CanAccessFinance => CanManageProperty || Has(HotelRoles.FrontDesk) || IsAccounts;
    public bool CanAccessAutomation => IsAdmin || IsManager;
    public bool CanAccessPurchases => CanManageProperty || IsAccounts;
}
