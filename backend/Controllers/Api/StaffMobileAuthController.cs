using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers.Api;

[ApiController]
[Route("api/v1/staff/auth")]
public sealed class StaffMobileAuthController(
    UserManager<ApplicationUsers> userManager,
    SignInManager<ApplicationUsers> signInManager,
    ApplicationDbContext db) : ControllerBase
{
    public sealed record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("staff-mobile-login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user == null || user.status != "1" || await userManager.GetTwoFactorEnabledAsync(user))
        {
            return Unauthorized(new { message = "Unable to sign in. Check your credentials or contact your administrator." });
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            return Unauthorized(new { message = "Unable to sign in. Check your credentials or contact your administrator." });
        }

        var roles = await userManager.GetRolesAsync(user);
        if (!roles.Any(StaffMobileAuthentication.IsSupportedRole))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "This account is not enabled for staff operations." });
        }

        var hasPropertyAccess = roles.Contains("SharannOSSuperAdmin")
            ? await db.HotelProperties.AnyAsync(p => p.Status == TenantStatus.Active && p.Tenant != null && p.Tenant.Status == TenantStatus.Active)
            : roles.Any(Dotnetdashboard.Domain.Security.HotelRoles.IsOrganizationAdministrator) && user.TenantId.HasValue
                ? await db.HotelProperties.AnyAsync(p => p.TenantId == user.TenantId.Value && p.Status == TenantStatus.Active && p.Tenant != null && p.Tenant.Status == TenantStatus.Active)
                : await db.UserPropertyAccesses.AnyAsync(m => m.UserId == user.Id && m.IsActive && m.Property != null && m.Tenant != null
                    && m.Property.TenantId == m.TenantId && m.Property.Status == TenantStatus.Active && m.Tenant.Status == TenantStatus.Active);
        if (!hasPropertyAccess)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "No active property is assigned to this account." });
        }

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        await HttpContext.SignInAsync(StaffMobileAuthentication.Scheme, principal);
        return new EmptyResult(); // The bearer handler writes the access-token response.
    }
}
