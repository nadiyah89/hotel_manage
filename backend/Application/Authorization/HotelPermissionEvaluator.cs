using System.Security.Claims;
using Dotnetdashboard.Domain.Security;

namespace Dotnetdashboard.Application.Authorization;

public sealed class HotelPermissionEvaluator(IHotelAuthorizationSource source) : IHotelPermissionEvaluator
{
    public async Task<bool> HasAsync(ClaimsPrincipal principal, string permission, HotelAuthorizationScope scope,
        CancellationToken cancellationToken = default)
    {
        if (!HotelAuthorizationRules.TryActor(principal, out var actor) ||
            !HotelPermissions.IsValid(permission) || !scope.IsValid) return false;
        var snapshot = await source.ReadAsync(principal, cancellationToken);
        return snapshot.ActorId == actor && HotelAuthorizationRules.Has(snapshot, permission, scope);
    }
}

public static class HotelAuthorizationRules
{
    public static bool TryActor(ClaimsPrincipal principal, out string actor)
    {
        var ids = principal.Identities.Where(i => i.IsAuthenticated)
            .SelectMany(i => i.FindAll(ClaimTypes.NameIdentifier)).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray();
        actor = ids.Length == 1 ? ids[0] : "";
        return !string.IsNullOrWhiteSpace(actor);
    }

    public static bool Has(HotelAuthorizationSnapshot snapshot, string permission, HotelAuthorizationScope target)
    {
        if (!snapshot.IsActive || !snapshot.IsConsistent || !target.IsValid || !HotelPermissions.IsValid(permission)) return false;
        if (permission == HotelPermissions.PlatformManage && target.Kind != HotelScopeKind.Platform) return false;
        if (HotelPermissions.IsOrganizationPermission(permission) && target.Kind != HotelScopeKind.Organization) return false;
        if (HotelPermissions.AllowsOrganizationOrProperty(permission) && target.Kind == HotelScopeKind.Platform) return false;
        if (permission != HotelPermissions.PlatformManage && !HotelPermissions.IsOrganizationPermission(permission) &&
            !HotelPermissions.AllowsOrganizationOrProperty(permission) &&
            target.Kind != HotelScopeKind.Property) return false;

        var setup = HotelPermissions.AllowsSetup(permission);
        if (!ResourceExists(snapshot, target, setup)) return false;
        // Staff/room onboarding is configuration, including draft/setup properties. It never grants operations.
        var setupConfiguration = permission is HotelPermissions.StaffManage or HotelPermissions.RoomsRead or HotelPermissions.RoomsConfigure &&
            (snapshot.Organizations.Any(o => o.Id == target.OrganizationId && !o.IsActive) ||
             snapshot.Properties.Any(p => p.Id == target.PropertyId && !p.IsActive));
        return snapshot.Grants.Any(grant => Matches(grant, target) &&
            ((permission != HotelPermissions.PropertyConfigure && !setupConfiguration) || grant.CanConfigureProperty) &&
            ((!HotelPermissions.RequiresApprovedRole(permission) && grant.Permissions?.Contains(permission, StringComparer.Ordinal) == true) ||
             HotelRolePermissions.Has(grant.Roles, permission)));
    }

    public static bool ResourceExists(HotelAuthorizationSnapshot snapshot, HotelAuthorizationScope target, bool allowSetup = false)
    {
        if (!target.IsValid || !snapshot.IsActive || !snapshot.IsConsistent) return false;
        if (target.Kind == HotelScopeKind.Platform) return true;
        var organization = snapshot.Organizations.SingleOrDefault(o => o.Id == target.OrganizationId);
        if (organization is null || (!organization.IsActive && !(allowSetup && organization.IsSetup))) return false;
        if (target.Kind == HotelScopeKind.Organization) return true;
        var property = snapshot.Properties.SingleOrDefault(p => p.Id == target.PropertyId);
        return property is not null && property.OrganizationId == target.OrganizationId &&
            (property.IsActive || (allowSetup && property.IsSetup));
    }

    public static bool Matches(HotelScopedGrant grant, HotelAuthorizationScope target)
    {
        if (!grant.Scope.IsValid) return false;
        if (grant.Scope.Kind == HotelScopeKind.Platform)
            return grant.Roles.Contains(HotelRoles.SharannOSSuperAdmin, StringComparer.Ordinal);
        if (grant.Scope.OrganizationId != target.OrganizationId || target.Kind == HotelScopeKind.Platform) return false;
        return grant.Scope.Kind == HotelScopeKind.Organization ||
            (target.Kind == HotelScopeKind.Property && grant.Scope.PropertyId == target.PropertyId);
    }
}

