using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Security;

namespace Dotnetdashboard.Application.Authorization;

public static class HotelTenantScopeRules
{
    public static TenantPropertyContext Empty { get; } = new(0, 0, "", "", false, Array.Empty<int>());

    public static bool CanProperty(HotelAuthorizationSnapshot snapshot, int propertyId)
    {
        if (!snapshot.IsActive || !snapshot.IsConsistent || propertyId <= 0) return false;
        var property = snapshot.Properties.SingleOrDefault(p => p.Id == propertyId);
        if (property is null) return false;
        var target = HotelAuthorizationScope.Property(property.OrganizationId, property.Id);
        if (HotelAuthorizationRules.ResourceExists(snapshot, target))
            return snapshot.Grants.Any(g => HotelAuthorizationRules.Matches(g, target) &&
                (g.Roles.Any(HotelRoles.All.Contains) || g.Permissions?.Any(HotelPermissions.IsValid) == true));
        return HotelAuthorizationRules.Has(snapshot, HotelPermissions.PropertyConfigure, target);
    }

    public static bool CanOrganization(HotelAuthorizationSnapshot snapshot, int organizationId) =>
        snapshot.IsActive && snapshot.IsConsistent && organizationId > 0 &&
        (HotelAuthorizationRules.Has(snapshot, HotelPermissions.OrganizationManage, HotelAuthorizationScope.Organization(organizationId)) ||
         snapshot.Properties.Any(p => p.OrganizationId == organizationId && CanProperty(snapshot, p.Id)));

    public static TenantPropertyContext Current(HotelAuthorizationSnapshot snapshot)
    {
        if (!snapshot.IsActive || !snapshot.IsConsistent) return Empty;
        var allowed = snapshot.Properties.Where(p => CanProperty(snapshot, p.Id)).OrderBy(p => p.Id).ToArray();
        var selected = snapshot.SelectedPropertyId is int id
            ? allowed.SingleOrDefault(p => p.Id == id) : allowed.FirstOrDefault();
        if (selected is null) return Empty; // Never silently replace a stale/foreign explicit selection.
        var organization = snapshot.Organizations.Single(o => o.Id == selected.OrganizationId);
        return new(organization.Id, selected.Id, organization.Name, selected.Name,
            snapshot.Grants.Any(g => g.Scope.Kind == HotelScopeKind.Platform &&
                g.Roles.Contains(HotelRoles.SharannOSSuperAdmin, StringComparer.Ordinal)),
            allowed.Select(p => p.Id).ToArray());
    }
}

