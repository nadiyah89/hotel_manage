using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers.Api;

[ApiController]
[Route("api/v1/manager")]
[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping,OrganizationAdmin,HotelManager")]
public class ManagerApiController(
    ManagerCommandCenterService managerCommandCenterService,
    ITenantContext tenantContext) : PropertyApiControllerBase(tenantContext)
{
    /// <summary>
    /// Returns real-time operational command center metrics for the authorized property.
    /// </summary>
    [HttpGet("command-center")]
    [HotelScopedEndpoint(HotelPermissions.PropertyRead, HotelEndpointTarget.RequestedProperty, "propertyId", AlternativePermission = HotelPermissions.HousekeepingWork)]
    public async Task<IActionResult> GetCommandCenter(
        [FromQuery] int? propertyId = null,
        [FromQuery] DateTime? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedPropertyId = await ResolveAuthorizedPropertyIdAsync(propertyId, cancellationToken);
        if (!resolvedPropertyId.HasValue)
        {
            return Forbid();
        }

        var result = await managerCommandCenterService.GetCommandCenterAsync(resolvedPropertyId.Value, asOf);
        return Ok(result);
    }
}

