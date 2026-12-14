using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers.Api;

public abstract class PropertyApiControllerBase(ITenantContext tenantContext) : ControllerBase
{
    /// <summary>
    /// Resolves the authorized property ID for the current request, returning null when access is denied.
    /// </summary>
    protected async Task<int?> ResolveAuthorizedPropertyIdAsync(int? requestedPropertyId, CancellationToken cancellationToken = default)
    {
        var current = await tenantContext.GetCurrentAsync(cancellationToken);
        if (current.PropertyId <= 0 || current.TenantId <= 0) return null;
        if (!requestedPropertyId.HasValue || requestedPropertyId.Value == current.PropertyId)
        {
            return current.PropertyId;
        }

        return await tenantContext.CanAccessPropertyAsync(requestedPropertyId.Value, cancellationToken)
            ? requestedPropertyId.Value
            : null;
    }
}

