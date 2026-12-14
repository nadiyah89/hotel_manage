using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers.Api;

[ApiController]
[Route("api/v1/owner")]
[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
public class OwnerApiController(
    OwnerDashboardService ownerDashboardService,
    ITenantContext tenantContext) : PropertyApiControllerBase(tenantContext)
{
    /// <summary>
    /// Returns executive KPIs and financial summary for the authorized property.
    /// </summary>
    [HttpGet("dashboard")]
    [HotelScopedEndpoint(HotelPermissions.ReportsOwnerRead, HotelEndpointTarget.RequestedProperty, "propertyId")]
    public async Task<IActionResult> GetDashboard(
        [FromQuery] int? propertyId = null,
        [FromQuery] DateTime? businessDate = null,
        [FromQuery] string period = "today",
        CancellationToken cancellationToken = default)
    {
        var resolvedPropertyId = await ResolveAuthorizedPropertyIdAsync(propertyId, cancellationToken);
        if (!resolvedPropertyId.HasValue)
        {
            return Forbid();
        }

        var result = await ownerDashboardService.GetDashboardAsync(resolvedPropertyId.Value, businessDate, period);
        return Ok(result);
    }
}

