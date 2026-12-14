using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Laundry;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers.Api;

[ApiController]
[Route("api/v1/laundry")]
[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping,OrganizationAdmin,HotelManager")]
public class LaundryApiController(
    LaundryService laundryService,
    ITenantContext tenantContext) : PropertyApiControllerBase(tenantContext)
{
    /// <summary>
    /// Returns laundry service catalog items for the authorized property.
    /// </summary>
    [HttpGet("catalog")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> GetCatalog([FromQuery] int? propertyId = null, CancellationToken cancellationToken = default)
    {
        var resolvedPropertyId = await ResolveAuthorizedPropertyIdAsync(propertyId, cancellationToken);
        if (!resolvedPropertyId.HasValue)
        {
            return Forbid();
        }

        var items = await laundryService.GetCatalogItemsAsync(resolvedPropertyId.Value);
        return Ok(items);
    }

    /// <summary>
    /// Returns laundry orders for the authorized property.
    /// </summary>
    [HttpGet("orders")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> GetOrders([FromQuery] int? propertyId = null, CancellationToken cancellationToken = default)
    {
        var resolvedPropertyId = await ResolveAuthorizedPropertyIdAsync(propertyId, cancellationToken);
        if (!resolvedPropertyId.HasValue)
        {
            return Forbid();
        }

        var orders = await laundryService.GetAllOrdersForPropertyAsync(resolvedPropertyId.Value);
        return Ok(orders);
    }
}

