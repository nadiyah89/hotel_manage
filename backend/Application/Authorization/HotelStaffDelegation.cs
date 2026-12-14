using System.Security.Claims;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dotnetdashboard.Application.Authorization;

public static class HotelDelegationRules
{
    // Compare effective capabilities, not alias spelling or an invented numeric role rank.
    // Equal/incomparable privilege sets cannot administer one another.
    public static bool CanDelegate(HotelAuthorizationSnapshot actor, HotelAuthorizationScope scope,
        IEnumerable<string> existingRoles, IEnumerable<string> requestedRoles)
    {
        if (!HotelAuthorizationRules.Has(actor, HotelPermissions.StaffManage, scope)) return false;
        var actorRoles = actor.Grants.Where(g => HotelAuthorizationRules.Matches(g, scope))
            .SelectMany(g => g.Roles).ToArray();
        var target = existingRoles.Concat(requestedRoles).Distinct(StringComparer.Ordinal).ToArray();
        if (target.Any(r => !HotelRoles.All.Contains(r) || r == HotelRoles.SharannOSSuperAdmin)) return false;
        var actorPermissions = Permissions(actorRoles);
        return actorPermissions.IsProperSupersetOf(Permissions(target));
    }

    private static HashSet<string> Permissions(IEnumerable<string> roles) =>
        HotelPermissions.All.Where(p => HotelRolePermissions.Has(roles, p)).ToHashSet(StringComparer.Ordinal);
}

public interface IHotelStaffDelegation
{
    Task<bool> CanAsync(ClaimsPrincipal principal, HotelAuthorizationScope scope, string? targetId,
        IReadOnlyList<string> requestedRoles, string? accessRole, bool membershipOnly, bool selfProfileOnly, CancellationToken ct);
}

public sealed class LegacyHotelStaffDelegation(ApplicationDbContext db, UserManager<ApplicationUsers> users,
    IHotelAuthorizationSource source, IHotelPermissionEvaluator evaluator) : IHotelStaffDelegation
{
    public async Task<bool> CanAsync(ClaimsPrincipal principal, HotelAuthorizationScope scope, string? targetId,
        IReadOnlyList<string> requestedRoles, string? accessRole, bool membershipOnly, bool selfProfileOnly, CancellationToken ct)
    {
        if (!HotelAuthorizationRules.TryActor(principal, out var actorId)) return false;
        var actor = await source.ReadAsync(principal, ct);
        if (actor.ActorId != actorId) return false;
        var requested = requestedRoles.ToList();
        if (accessRole != null)
        {
            // Access labels also convey configuration/delegation scope; don't inspect Identity roles alone.
            if (accessRole == "ClientAdmin") requested.Add(HotelRoles.ClientAdmin);
            else if (accessRole == "PropertyManager") requested.Add(HotelRoles.PropertyManager);
            else if (accessRole != "Staff") return false;
        }
        IReadOnlyList<string> existing = Array.Empty<string>();
        if (targetId != null)
        {
            if (targetId == actorId)
                return selfProfileOnly && requestedRoles.Count == 0 && accessRole is null &&
                    HotelAuthorizationRules.Has(actor, HotelPermissions.StaffManage, scope);
            var user = await users.FindByIdAsync(targetId);
            if (user is null || user.TenantId != scope.OrganizationId) return false;
            existing = (await users.GetRolesAsync(user)).ToArray();
            var memberships = await db.UserPropertyAccesses.AsNoTracking()
                .Where(m => m.UserId == targetId)
                .Select(m => new { m.TenantId, m.PropertyId, m.AccessRole }).ToListAsync(ct);
            if (memberships.Count == 0 && scope.Kind != HotelScopeKind.Organization && !membershipOnly) return false;
            foreach (var membership in memberships)
            {
                if (membership.TenantId != scope.OrganizationId ||
                    !await db.HotelProperties.AsNoTracking().AnyAsync(p => p.Id == membership.PropertyId && p.TenantId == membership.TenantId, ct) ||
                    membership.AccessRole is not ("Staff" or "PropertyManager" or "ClientAdmin")) return false;
                if (membershipOnly && membership.PropertyId != scope.PropertyId) continue;
                if (!await evaluator.HasAsync(principal, HotelPermissions.StaffManage,
                        HotelAuthorizationScope.Property(membership.TenantId, membership.PropertyId), ct)) return false;
                if (membership.AccessRole == "ClientAdmin") requested.Add(HotelRoles.ClientAdmin);
                else if (membership.AccessRole == "PropertyManager") requested.Add(HotelRoles.PropertyManager);
                else if (membership.AccessRole != "Staff") return false;
            }
        }
        return HotelDelegationRules.CanDelegate(actor, scope, existing, requested);
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HotelStaffMutationAttribute(string? targetArgument = null, string? rolesArgument = null,
    string? accessArgument = null) : Attribute, IAsyncActionFilter, IOrderedFilter
{
    public int Order => -1900;
    public bool OrganizationScope { get; set; } = true;
    public string? DefaultRole { get; set; }
    public string? PropertyArgument { get; set; }
    public bool MembershipOnly { get; set; }
    public bool SelfProfileOnly { get; set; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var scope = await services.GetRequiredService<IHotelEndpointScopeResolver>().ResolveAsync(
            PropertyArgument != null ? HotelEndpointTarget.Property :
            OrganizationScope ? HotelEndpointTarget.CallerOrganization : HotelEndpointTarget.CurrentProperty,
            HotelScopedEndpointAttribute.BoundValue(context, PropertyArgument), context);
        var rolesValue = HotelScopedEndpointAttribute.BoundValue(context, rolesArgument);
        var roles = rolesValue switch
        {
            string role when !string.IsNullOrWhiteSpace(role) => new[] { role.Trim() },
            IEnumerable<string> values => values.Select(r => r?.Trim() ?? "").ToArray(),
            _ => Array.Empty<string>()
        };
        // Preserve the existing alternate roles[] form contract, applying exactly the same guard.
        if (rolesArgument == "roles" && roles.Length == 0 && context.HttpContext.Request.HasFormContentType)
        {
            var form = await context.HttpContext.Request.ReadFormAsync(context.HttpContext.RequestAborted);
            roles = form["roles"].Concat(form["roles[]"]).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!.Trim()).ToArray();
        }
        if (roles.Length == 0 && DefaultRole != null) roles = [DefaultRole];
        var targetId = HotelScopedEndpointAttribute.BoundValue(context, targetArgument) as string;
        if (scope is null || (targetArgument != null && string.IsNullOrWhiteSpace(targetId)) ||
            !await services.GetRequiredService<IHotelStaffDelegation>().CanAsync(context.HttpContext.User, scope,
                targetId, roles, HotelScopedEndpointAttribute.BoundValue(context, accessArgument) as string,
                MembershipOnly, SelfProfileOnly, context.HttpContext.RequestAborted))
        { context.Result = new ForbidResult(); return; }
        await next();
    }
}
