using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize]
public class PropertySwitcherController(ApplicationDbContext db, ITenantContext tenantContext) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Switch(int propertyId, string? returnUrl = null)
    {
        if (!await tenantContext.CanAccessPropertyAsync(propertyId))
        {
            return Forbid();
        }

        var property = await db.HotelProperties.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == propertyId && p.Status == Domain.Tenancy.TenantStatus.Active);
        if (property == null)
        {
            return NotFound();
        }

        await tenantContext.SelectPropertyAsync(propertyId);
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction("Index", "Dashboard");
    }
}
