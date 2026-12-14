using System.Security.Claims;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Authorization;

/// <summary>Adapter over existing stores, without schema changes. Executes only when requested.</summary>
public sealed class LegacyHotelAuthorizationSource(ApplicationDbContext db, UserManager<ApplicationUsers> users)
    : IHotelAuthorizationSource
{
    public async Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        if (!HotelAuthorizationRules.TryActor(principal, out var actor)) return HotelAuthorizationSnapshot.Denied;
        var user = await users.FindByIdAsync(actor);
        if (user is null || user.status != "1" || await users.IsLockedOutAsync(user)) return HotelAuthorizationSnapshot.Denied;
        var roles = (await users.GetRolesAsync(user)).Where(HotelRoles.All.Contains).ToArray();
        // Re-read supported Dining grants from Identity storage, never from caller/ticket claims.
        var storedClaims = (await users.GetClaimsAsync(user)).ToList();
        foreach (var role in roles)
        {
            var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleOrDefaultAsync(cancellationToken);
            if (roleId != null) storedClaims.AddRange(await db.RoleClaims.Where(c => c.RoleId == roleId && c.ClaimType == "Permission")
                .Select(c => new Claim(c.ClaimType!, c.ClaimValue!)).ToListAsync(cancellationToken));
        }
        var diningPermissions = storedClaims.Where(c => c.Type == "Permission" && c.Value.StartsWith("Dining.", StringComparison.Ordinal) && HotelPermissions.IsValid(c.Value))
            .Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray();
        if (roles.Length == 0) return HotelAuthorizationSnapshot.Denied;
        var platform = roles.Contains(HotelRoles.SharannOSSuperAdmin, StringComparer.Ordinal);
        var organizationAdmin = roles.Any(HotelRoles.IsOrganizationAdministrator);
        var memberships = await db.UserPropertyAccesses.AsNoTracking().Include(m => m.Tenant).Include(m => m.Property)
            .Where(m => m.UserId == actor && m.IsActive).ToListAsync(cancellationToken);
        if (!platform && (user.TenantId is not > 0 || memberships.Count == 0)) return HotelAuthorizationSnapshot.Denied;
        if (memberships.Any(m => m.Tenant is null || m.Property is null || m.Tenant.Id != m.TenantId ||
            m.Property.TenantId != m.TenantId || m.Property.Id != m.PropertyId ||
            (!platform && m.TenantId != user.TenantId) ||
            m.AccessRole is not (UserPropertyAccessRole.ClientAdmin or UserPropertyAccessRole.PropertyManager or UserPropertyAccessRole.Staff)))
            return HotelAuthorizationSnapshot.Denied;

        var properties = platform
            ? await db.HotelProperties.AsNoTracking().Include(p => p.Tenant).ToListAsync(cancellationToken)
            : organizationAdmin
                ? await db.HotelProperties.AsNoTracking().Include(p => p.Tenant)
                    .Where(p => p.TenantId == user.TenantId).ToListAsync(cancellationToken)
                : memberships.Select(m => m.Property!).ToList();
        if (properties.Any(p => p.Tenant is null || p.Tenant.Id != p.TenantId)) return HotelAuthorizationSnapshot.Denied;
        var organizations = properties.Select(p => p.Tenant!).DistinctBy(o => o.Id)
            .Select(o => new HotelOrganizationScope(o.Id, o.Status == TenantStatus.Active, IsSetup(o.Status), o.Name)).ToArray();
        var propertyScopes = properties.DistinctBy(p => p.Id)
            .Select(p => new HotelPropertyScope(p.TenantId, p.Id, p.Status == TenantStatus.Active, IsSetup(p.Status), p.Name)).ToArray();
        var grants = new List<HotelScopedGrant>();
        if (platform) grants.Add(new(HotelAuthorizationScope.Platform(), [HotelRoles.SharannOSSuperAdmin], diningPermissions));
        else
        {
            // Preserve the existing trusted global-role + membership model. Per-property role storage is future work.
            if (organizationAdmin && memberships.Any(m => m.TenantId == user.TenantId &&
                m.Tenant!.Status != TenantStatus.Suspended && m.Tenant.Status != TenantStatus.Inactive))
                grants.Add(new(HotelAuthorizationScope.Organization(user.TenantId!.Value),
                    roles.Where(HotelRoles.IsOrganizationAdministrator).ToArray(), diningPermissions));
            foreach (var membership in memberships)
                grants.Add(new(HotelAuthorizationScope.Property(membership.TenantId, membership.PropertyId),
                    roles.Where(r => !HotelRoles.IsOrganizationAdministrator(r)).ToArray(), diningPermissions,
                    CanConfigureProperty: membership.AccessRole is UserPropertyAccessRole.PropertyManager or UserPropertyAccessRole.ClientAdmin));
        }
        return new(actor, true, organizations, propertyScopes, grants, user.LastSelectedPropertyId);
    }

    private static bool IsSetup(string status) => status is TenantStatus.Draft or TenantStatus.SetupRequired;
}

