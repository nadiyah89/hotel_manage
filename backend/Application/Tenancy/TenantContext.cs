using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Dotnetdashboard.Application.Tenancy;

/// <summary>Compatibility contract backed by live, validated scope facts. No default tenant/property.</summary>
public class TenantContext(
    ApplicationDbContext db,
    IHttpContextAccessor httpContextAccessor,
    UserManager<ApplicationUsers> userManager,
    IHotelAuthorizationSource? authorizationSource = null) : ITenantContext
{
    private readonly IHotelAuthorizationSource source = authorizationSource ?? new LegacyHotelAuthorizationSource(db, userManager);

    private async Task<HotelAuthorizationSnapshot> ReadAsync(CancellationToken ct)
    {
        var principal = httpContextAccessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        if (!HotelAuthorizationRules.TryActor(principal, out var actor)) return HotelAuthorizationSnapshot.Denied;
        var snapshot = await source.ReadAsync(principal, ct);
        return snapshot.ActorId == actor ? snapshot : HotelAuthorizationSnapshot.Denied;
    }

    public async Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var context = HotelTenantScopeRules.Current(await ReadAsync(cancellationToken));
        if (context.PropertyId <= 0 || context.TenantId <= 0) throw new HotelScopeUnavailableException();
        return context;
    }

    public async Task<bool> CanAccessPropertyAsync(int propertyId, CancellationToken cancellationToken = default) =>
        HotelTenantScopeRules.CanProperty(await ReadAsync(cancellationToken), propertyId);

    public async Task<bool> CanAccessTenantAsync(int tenantId, CancellationToken cancellationToken = default) =>
        HotelTenantScopeRules.CanOrganization(await ReadAsync(cancellationToken), tenantId);

    public async Task SelectPropertyAsync(int propertyId, CancellationToken cancellationToken = default)
    {
        var snapshot = await ReadAsync(cancellationToken);
        if (!HotelTenantScopeRules.CanProperty(snapshot, propertyId))
            throw new UnauthorizedAccessException("Current user cannot access the requested property.");
        var user = await userManager.FindByIdAsync(snapshot.ActorId);
        if (user?.status != "1") throw new UnauthorizedAccessException("Active staff identity is required.");
        user.LastSelectedPropertyId = propertyId;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded) throw new InvalidOperationException("Property selection could not be saved.");
    }
}
