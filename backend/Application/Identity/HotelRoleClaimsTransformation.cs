using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Dotnetdashboard.Domain.Security;

namespace Dotnetdashboard.Application.Identity;

// Expand hotel roles consistently for MVC, Razor, policies and mobile bearer requests.
// This deliberately never grants platform or tenant administration to hotel staff.
public sealed class HotelRoleClaimsTransformation : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true) return Task.FromResult(principal);
        // Rebuild only our derived identities so an obsolete SuperAdmin -> Admin alias cannot survive re-transformation.
        // Explicit role claims in the original authenticated identity are never removed.
        var result = new ClaimsPrincipal(principal.Identities.Where(i => i.AuthenticationType != "HotelRoleHierarchy").Select(i => i.Clone()));
        var missing = HotelRoles.ExpandAliases(HotelRoles.All.Where(result.IsInRole))
            .Where(r => !result.IsInRole(r)).ToList();
        if (missing.Count == 0 && principal.Identities.All(i => i.AuthenticationType != "HotelRoleHierarchy")) return Task.FromResult(principal);
        if (missing.Count > 0)
            result.AddIdentity(new ClaimsIdentity(missing.Select(r => new Claim(ClaimTypes.Role, r)),
                "HotelRoleHierarchy", ClaimTypes.Name, ClaimTypes.Role));
        return Task.FromResult(result);
    }
}
