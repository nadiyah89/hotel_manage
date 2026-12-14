using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dotnetdashboard.Domain.Configuration;

namespace Dotnetdashboard.Application.Configuration;

public interface IPropertyServiceCatalogService
{
    Task<List<PropertyServiceCatalogItem>> GetCatalogForPropertyAsync(int propertyId);
    Task<List<PropertyServiceCatalogItem>> GetActiveGuestPortalServicesAsync(int propertyId, DateTime? currentTime = null);
    Task<PropertyServiceCatalogItem?> GetServiceByCodeAsync(int propertyId, string code);
    Task<PropertyServiceCatalogItem?> GetServiceByIdAsync(int propertyId, int itemId);
    Task<PropertyServiceCatalogItem?> ResolveServiceForCategoryAsync(int propertyId, string category);
    Task<(bool IsAllowed, string? Reason, PropertyServiceCatalogItem? Item)> CanGuestRequestServiceAsync(int propertyId, string categoryOrCode, DateTime? currentTime = null, bool requireGuestPortalVisibility = false);
    Task<(bool Success, string? Error, PropertyServiceCatalogItem? Item)> UpdateServiceAsync(int propertyId, PropertyServiceCatalogItem updateDto, string actor);
    Task<(bool Success, string? Error)> ToggleEnableAsync(int propertyId, int itemId, bool isEnabled, string actor);
    Task<bool> ResetToDefaultsAsync(int propertyId, string? code, string actor);
    Task<List<string>> GetReadinessWarningsAsync(int propertyId);
}
