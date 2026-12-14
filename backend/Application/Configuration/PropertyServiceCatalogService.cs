using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Configuration;

/// <summary>
/// Authoritative service governing property-scoped service catalog and safe automation parameters.
/// Guarantees safe business parameter configuration without permitting arbitrary script execution,
/// arbitrary SQL, or financial code tampering.
/// </summary>
public class PropertyServiceCatalogService : IPropertyServiceCatalogService
{
    private readonly ApplicationDbContext _db;
    private readonly PropertyConfigurationService _propertyConfiguration;
    private readonly HotelAuditService? _auditService;
    private readonly ILogger<PropertyServiceCatalogService>? _logger;

    public static readonly HashSet<string> ValidCapabilities = new(StringComparer.OrdinalIgnoreCase)
    {
        "Housekeeping",
        "Laundry",
        "BellDesk",
        "Concierge",
        "Engineering",
        "InRoomDining",
        "FrontDesk",
        "Transport",
        "Valet"
    };

    public static readonly HashSet<string> ValidEscalationRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Manager",
        "FrontDeskSupervisor",
        "Admin",
        "HousekeepingSupervisor",
        "ExecutiveChef"
    };

    public PropertyServiceCatalogService(
        ApplicationDbContext db,
        PropertyConfigurationService propertyConfiguration,
        HotelAuditService? auditService = null,
        ILogger<PropertyServiceCatalogService>? logger = null)
    {
        _db = db;
        _propertyConfiguration = propertyConfiguration;
        _auditService = auditService;
        _logger = logger;
    }

    public async Task<List<PropertyServiceCatalogItem>> GetCatalogForPropertyAsync(int propertyId)
    {
        var items = await _db.PropertyServiceCatalogItems
            .Where(i => i.PropertyId == propertyId)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToListAsync();

        if (items.Count == 0)
        {
            items = await ProvisionStandardTemplatesAsync(propertyId);
        }

        return items;
    }

    public async Task<List<PropertyServiceCatalogItem>> GetActiveGuestPortalServicesAsync(int propertyId, DateTime? currentTime = null)
    {
        var catalog = await GetCatalogForPropertyAsync(propertyId);
        var settings = await _propertyConfiguration.GetSettingsAsync(propertyId);
        if (!settings.EnableGuestRequests)
            return new List<PropertyServiceCatalogItem>();
        var nowTime = (currentTime ?? DateTime.UtcNow).TimeOfDay;

        var activeServices = new List<PropertyServiceCatalogItem>();
        foreach (var item in catalog)
        {
            if (!item.IsEnabled || !item.GuestPortalVisible)
                continue;

            // Module dependency enforcement
            if (!IsModuleEnabledForItem(item, settings))
                continue;

            // Operating window check (emergency / maintenance is never blocked)
            if (item.AvailabilityMode.Equals("Scheduled", StringComparison.OrdinalIgnoreCase) &&
                !item.ServiceCategory.Equals(GuestRequestCategory.Maintenance, StringComparison.OrdinalIgnoreCase))
            {
                if (item.OperatingHoursStart.HasValue && item.OperatingHoursEnd.HasValue)
                {
                    var start = item.OperatingHoursStart.Value;
                    var end = item.OperatingHoursEnd.Value;
                    bool inWindow = start <= end
                        ? (nowTime >= start && nowTime <= end)
                        : (nowTime >= start || nowTime <= end); // Wraps midnight

                    if (!inWindow)
                        continue;
                }
            }

            activeServices.Add(item);
        }

        return activeServices;
    }

    public async Task<PropertyServiceCatalogItem?> GetServiceByCodeAsync(int propertyId, string code)
    {
        var catalog = await GetCatalogForPropertyAsync(propertyId);
        return catalog.FirstOrDefault(i => i.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<PropertyServiceCatalogItem?> GetServiceByIdAsync(int propertyId, int itemId)
    {
        var catalog = await GetCatalogForPropertyAsync(propertyId);
        return catalog.FirstOrDefault(i => i.Id == itemId);
    }

    public async Task<PropertyServiceCatalogItem?> ResolveServiceForCategoryAsync(int propertyId, string category)
    {
        var catalog = await GetCatalogForPropertyAsync(propertyId);
        // Match exact code first, then exact service category
        return catalog.FirstOrDefault(i => i.Code.Equals(category, StringComparison.OrdinalIgnoreCase))
            ?? catalog.FirstOrDefault(i => i.ServiceCategory.Equals(category, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<(bool IsAllowed, string? Reason, PropertyServiceCatalogItem? Item)> CanGuestRequestServiceAsync(
        int propertyId,
        string categoryOrCode,
        DateTime? currentTime = null,
        bool requireGuestPortalVisibility = false)
    {
        var item = await ResolveServiceForCategoryAsync(propertyId, categoryOrCode);
        if (item == null)
        {
            return (false, "Requested service is not configured for this hotel.", null);
        }

        var settings = await _propertyConfiguration.GetSettingsAsync(propertyId);
        if (requireGuestPortalVisibility && !settings.EnableGuestRequests)
        {
            return (false, "Guest requests are currently disabled for this property.", item);
        }
        if (!IsModuleEnabledForItem(item, settings))
        {
            return (false, $"The '{item.DisplayName}' service module is currently inactive for this property.", item);
        }

        if (!item.IsEnabled)
        {
            return (false, $"The '{item.DisplayName}' service is currently disabled by hotel management.", item);
        }

        if (requireGuestPortalVisibility && !item.GuestPortalVisible)
        {
            return (false, $"The '{item.DisplayName}' service is not available in the guest portal.", item);
        }

        // Operating hours check
        if (item.AvailabilityMode.Equals("Scheduled", StringComparison.OrdinalIgnoreCase) &&
            !item.ServiceCategory.Equals(GuestRequestCategory.Maintenance, StringComparison.OrdinalIgnoreCase))
        {
            if (item.OperatingHoursStart.HasValue && item.OperatingHoursEnd.HasValue)
            {
                var nowTime = (currentTime ?? DateTime.UtcNow).TimeOfDay;
                var start = item.OperatingHoursStart.Value;
                var end = item.OperatingHoursEnd.Value;
                bool inWindow = start <= end
                    ? (nowTime >= start && nowTime <= end)
                    : (nowTime >= start || nowTime <= end);

                if (!inWindow)
                {
                    return (false, $"'{item.DisplayName}' operates between {start:hh\\:mm} and {end:hh\\:mm}. Please request during service hours.", item);
                }
            }
        }

        return (true, null, item);
    }

    public async Task<(bool Success, string? Error, PropertyServiceCatalogItem? Item)> UpdateServiceAsync(
        int propertyId,
        PropertyServiceCatalogItem updateDto,
        string actor)
    {
        var item = await _db.PropertyServiceCatalogItems
            .FirstOrDefaultAsync(i => i.PropertyId == propertyId && i.Id == updateDto.Id);

        if (item == null)
        {
            return (false, "Service catalog item not found for this property.", null);
        }

        // Validate controlled allowlists
        if (!ValidCapabilities.Contains(updateDto.ResponsibleCapability))
        {
            return (false, $"Invalid responsible capability '{updateDto.ResponsibleCapability}'. Must be one of: {string.Join(", ", ValidCapabilities)}.", null);
        }

        if (!ValidEscalationRoles.Contains(updateDto.EscalationRole))
        {
            return (false, $"Invalid escalation role '{updateDto.EscalationRole}'. Must be one of: {string.Join(", ", ValidEscalationRoles)}.", null);
        }

        // Safe parameter bounds
        if (updateDto.SlaMinutes < 5 || updateDto.SlaMinutes > 1440)
        {
            return (false, "SLA minutes must be between 5 and 1440 minutes (24 hours).", null);
        }

        if (updateDto.EscalationMinutes < 5 || updateDto.EscalationMinutes > 1440)
        {
            return (false, "Escalation minutes must be between 5 and 1440 minutes (24 hours).", null);
        }

        if (string.Equals(updateDto.AvailabilityMode, "Scheduled", StringComparison.OrdinalIgnoreCase) &&
            (!updateDto.OperatingHoursStart.HasValue || !updateDto.OperatingHoursEnd.HasValue ||
             updateDto.OperatingHoursStart == updateDto.OperatingHoursEnd))
        {
            return (false, "Scheduled services need different start and end times.", null);
        }

        if ((updateDto.OperatingHoursStart.HasValue &&
             (updateDto.OperatingHoursStart.Value < TimeSpan.Zero || updateDto.OperatingHoursStart.Value >= TimeSpan.FromDays(1))) ||
            (updateDto.OperatingHoursEnd.HasValue &&
             (updateDto.OperatingHoursEnd.Value < TimeSpan.Zero || updateDto.OperatingHoursEnd.Value >= TimeSpan.FromDays(1))))
        {
            return (false, "Operating hours must be within a single 24-hour day.", null);
        }

        // Module dependency enforcement
        var settings = await _propertyConfiguration.GetSettingsAsync(propertyId);
        if (updateDto.IsEnabled && !IsModuleEnabledForItem(item, settings, updateDto.ResponsibleCapability))
        {
            return (false, $"Cannot enable service '{item.DisplayName}' because its required module or responsible team is disabled for this property in Feature Settings.", null);
        }

        var prevSnapshot = new
        {
            item.DisplayName,
            item.Description,
            item.ResponsibleCapability,
            item.SlaMinutes,
            item.EscalationMinutes,
            item.EscalationRole,
            item.IsEnabled,
            item.GuestPortalVisible
        };

        // Apply safe configurable parameters
        item.DisplayName = string.IsNullOrWhiteSpace(updateDto.DisplayName) ? item.DisplayName : updateDto.DisplayName.Trim();
        item.Description = updateDto.Description?.Trim() ?? string.Empty;
        item.ResponsibleCapability = updateDto.ResponsibleCapability;
        item.SlaMinutes = updateDto.SlaMinutes;
        item.EscalationMinutes = updateDto.EscalationMinutes;
        item.EscalationRole = updateDto.EscalationRole;
        item.IsEnabled = updateDto.IsEnabled;
        item.GuestPortalVisible = updateDto.GuestPortalVisible;
        item.AvailabilityMode = string.Equals(updateDto.AvailabilityMode, "Scheduled", StringComparison.OrdinalIgnoreCase) ? "Scheduled" : "Always";
        item.OperatingHoursStart = updateDto.OperatingHoursStart;
        item.OperatingHoursEnd = updateDto.OperatingHoursEnd;
        item.IsChargeable = updateDto.IsChargeable;
        item.BasePrice = updateDto.BasePrice;
        item.UpdatedAt = DateTime.UtcNow;
        item.LastModifiedBy = actor;

        await _db.SaveChangesAsync();

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(PropertyServiceCatalogItem),
                item.Id.ToString(),
                "ServiceCatalogItemUpdated",
                actor,
                new
                {
                    PropertyId = propertyId,
                    Code = item.Code,
                    Previous = prevSnapshot,
                    Updated = new
                    {
                        item.DisplayName,
                        item.Description,
                        item.ResponsibleCapability,
                        item.SlaMinutes,
                        item.EscalationMinutes,
                        item.EscalationRole,
                        item.IsEnabled,
                        item.GuestPortalVisible
                    }
                });
        }

        _logger?.LogInformation("[SharannOS Catalog] Property {PropId} service {Code} updated by {Actor}. SLA: {SLA}m.",
            propertyId, item.Code, actor, item.SlaMinutes);

        return (true, null, item);
    }

    public async Task<(bool Success, string? Error)> ToggleEnableAsync(int propertyId, int itemId, bool isEnabled, string actor)
    {
        var item = await _db.PropertyServiceCatalogItems
            .FirstOrDefaultAsync(i => i.PropertyId == propertyId && i.Id == itemId);

        if (item == null)
            return (false, "Service catalog item not found.");

        if (isEnabled)
        {
            var settings = await _propertyConfiguration.GetSettingsAsync(propertyId);
            if (!IsModuleEnabledForItem(item, settings))
            {
                return (false, $"Cannot enable service '{item.DisplayName}' because the required module feature '{item.DependentFeatureFlag}' is disabled for this hotel.");
            }
        }

        item.IsEnabled = isEnabled;
        item.UpdatedAt = DateTime.UtcNow;
        item.LastModifiedBy = actor;

        await _db.SaveChangesAsync();

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(PropertyServiceCatalogItem),
                item.Id.ToString(),
                isEnabled ? "ServiceCatalogItemEnabled" : "ServiceCatalogItemDisabled",
                actor,
                new { PropertyId = propertyId, Code = item.Code, IsEnabled = isEnabled });
        }

        return (true, null);
    }

    public async Task<bool> ResetToDefaultsAsync(int propertyId, string? code, string actor)
    {
        var templates = GetStandardTemplates(propertyId);

        if (!string.IsNullOrWhiteSpace(code))
        {
            var template = templates.FirstOrDefault(t => t.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (template == null) return false;

            var existing = await _db.PropertyServiceCatalogItems
                .FirstOrDefaultAsync(i => i.PropertyId == propertyId && i.Code == template.Code);

            if (existing != null)
            {
                ApplyTemplateToExisting(existing, template, actor);
            }
            else
            {
                _db.PropertyServiceCatalogItems.Add(template);
            }
        }
        else
        {
            var existingItems = await _db.PropertyServiceCatalogItems
                .Where(i => i.PropertyId == propertyId)
                .ToListAsync();

            foreach (var template in templates)
            {
                var existing = existingItems.FirstOrDefault(i => i.Code.Equals(template.Code, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    ApplyTemplateToExisting(existing, template, actor);
                }
                else
                {
                    _db.PropertyServiceCatalogItems.Add(template);
                }
            }
        }

        await _db.SaveChangesAsync();

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(PropertyServiceCatalogItem),
                propertyId.ToString(),
                "ServiceCatalogResetToDefaults",
                actor,
                new { PropertyId = propertyId, TargetCode = code ?? "ALL" });
        }

        return true;
    }

    public async Task<List<string>> GetReadinessWarningsAsync(int propertyId)
    {
        var warnings = new List<string>();
        var catalog = await GetCatalogForPropertyAsync(propertyId);
        var activeItems = catalog.Where(i => i.IsEnabled).ToList();
        var settings = await _propertyConfiguration.GetSettingsAsync(propertyId);
        var blockedCount = activeItems.Count(i => !IsModuleEnabledForItem(i, settings));
        if (blockedCount > 0)
        {
            warnings.Add($"{blockedCount} enabled service(s) cannot accept new requests because a required module or responsible team is off in Property Settings.");
        }
        if (!settings.EnableGuestRequests && activeItems.Any(i => i.GuestPortalVisible))
        {
            warnings.Add("Guest Requests is off in Property Settings, so guest portal service requests are hidden.");
        }

        var activeStaffCount = await _db.UserPropertyAccesses
            .CountAsync(a => a.PropertyId == propertyId && a.IsActive);

        if (activeStaffCount == 0 && activeItems.Count > 0)
        {
            warnings.Add("Guest service catalog items are enabled, but no active operational staff or managers are assigned to this hotel.");
        }

        return warnings;
    }

    private async Task<List<PropertyServiceCatalogItem>> ProvisionStandardTemplatesAsync(int propertyId)
    {
        var templates = GetStandardTemplates(propertyId);
        _db.PropertyServiceCatalogItems.AddRange(templates);
        try
        {
            await _db.SaveChangesAsync();
            return templates;
        }
        catch
        {
            // Concurrent initialization fallback
            return await _db.PropertyServiceCatalogItems
                .Where(i => i.PropertyId == propertyId)
                .OrderBy(i => i.SortOrder)
                .ToListAsync();
        }
    }

    private static void ApplyTemplateToExisting(PropertyServiceCatalogItem target, PropertyServiceCatalogItem template, string actor)
    {
        target.DisplayName = template.DisplayName;
        target.Description = template.Description;
        target.ResponsibleCapability = template.ResponsibleCapability;
        target.SlaMinutes = template.SlaMinutes;
        target.EscalationMinutes = template.EscalationMinutes;
        target.EscalationRole = template.EscalationRole;
        target.IsEnabled = template.IsEnabled;
        target.GuestPortalVisible = template.GuestPortalVisible;
        target.AvailabilityMode = template.AvailabilityMode;
        target.OperatingHoursStart = template.OperatingHoursStart;
        target.OperatingHoursEnd = template.OperatingHoursEnd;
        target.SortOrder = template.SortOrder;
        target.IsChargeable = template.IsChargeable;
        target.BasePrice = template.BasePrice;
        target.DependentFeatureFlag = template.DependentFeatureFlag;
        target.UpdatedAt = DateTime.UtcNow;
        target.LastModifiedBy = actor;
    }

    private static bool IsModuleEnabledForItem(PropertyServiceCatalogItem item, PropertyFeatureSettings settings, string? responsibleCapability = null)
    {
        var dependencyEnabled = item.DependentFeatureFlag switch
        {
            "EnableHousekeeping" => settings.EnableHousekeeping,
            "EnableLaundryService" => settings.EnableLaundryService,
            "EnableConcierge" => settings.EnableConcierge,
            "EnableTransportService" => settings.EnableTransportService,
            "EnableValetParking" => settings.EnableValetParking,
            "EnableWakeUpCalls" => settings.EnableWakeUpCalls,
            "EnableBellDesk" => settings.EnableBellDesk,
            "EnableRoomService" => settings.EnableRoomService,
            "EnableSpaModule" => settings.EnableSpaModule,
            _ => true
        };

        if (!dependencyEnabled)
            return false;

        return (responsibleCapability ?? item.ResponsibleCapability)?.ToLowerInvariant() switch
        {
            "housekeeping" => settings.EnableHousekeeping,
            "laundry" => settings.EnableLaundryService,
            "belldesk" => settings.EnableBellDesk,
            "concierge" => settings.EnableConcierge,
            "inroomdining" => settings.EnableRoomService || settings.EnableRestaurantPos,
            "transport" => settings.EnableTransportService,
            "valet" => settings.EnableValetParking,
            _ => true
        };
    }

    public static List<PropertyServiceCatalogItem> GetStandardTemplates(int propertyId) => new()
    {
        new()
        {
            PropertyId = propertyId,
            Code = "HOUSEKEEPING_TOWELS",
            DisplayName = "Extra Towels",
            Description = "Fresh plush bath and hand towels delivered to your room.",
            ServiceCategory = GuestRequestCategory.ExtraTowels,
            ResponsibleCapability = "Housekeeping",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 15,
            EscalationMinutes = 25,
            EscalationRole = "Manager",
            SortOrder = 1,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableHousekeeping"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "HOUSEKEEPING_CLEANING",
            DisplayName = "Room Cleaning",
            Description = "Comprehensive room tidy-up, vacuuming, and turndown service.",
            ServiceCategory = GuestRequestCategory.Housekeeping,
            ResponsibleCapability = "Housekeeping",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 30,
            EscalationMinutes = 45,
            EscalationRole = "Manager",
            SortOrder = 2,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableHousekeeping"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "HOUSEKEEPING_TOILETRIES",
            DisplayName = "Toiletries Request",
            Description = "Dental kits, shaving kits, soaps, shampoo, or personal care items.",
            ServiceCategory = GuestRequestCategory.Toiletries,
            ResponsibleCapability = "Housekeeping",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 15,
            EscalationMinutes = 25,
            EscalationRole = "Manager",
            SortOrder = 3,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableHousekeeping"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "HOUSEKEEPING_LINEN",
            DisplayName = "Linen & Pillows",
            Description = "Extra hypoallergenic pillows, feather duvets, or fresh bed linen.",
            ServiceCategory = GuestRequestCategory.ExtraPillow,
            ResponsibleCapability = "Housekeeping",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 20,
            EscalationMinutes = 30,
            EscalationRole = "Manager",
            SortOrder = 4,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableHousekeeping"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "LAUNDRY_SERVICE",
            DisplayName = "Laundry & Pressing",
            Description = "Professional washing, dry cleaning, or express garment pressing.",
            ServiceCategory = GuestRequestCategory.Laundry,
            ResponsibleCapability = "Laundry",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 60,
            EscalationMinutes = 90,
            EscalationRole = "Manager",
            SortOrder = 5,
            AvailabilityMode = "Scheduled",
            OperatingHoursStart = new TimeSpan(7, 0, 0),
            OperatingHoursEnd = new TimeSpan(22, 0, 0),
            DependentFeatureFlag = "EnableLaundryService"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "CONCIERGE_ASSISTANCE",
            DisplayName = "Concierge Assistance",
            Description = "Local dining reservations, cultural itineraries, and destination advice.",
            ServiceCategory = GuestRequestCategory.Concierge,
            ResponsibleCapability = "Concierge",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 20,
            EscalationMinutes = 35,
            EscalationRole = "Manager",
            SortOrder = 6,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableConcierge"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "TRANSPORT_AIRPORT",
            DisplayName = "Airport & Local Transfer",
            Description = "Chauffeur-driven luxury airport pickup, drop, or local excursions.",
            ServiceCategory = GuestRequestCategory.Transport,
            ResponsibleCapability = "Transport",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 45,
            EscalationMinutes = 60,
            EscalationRole = "Manager",
            SortOrder = 7,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableTransportService"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "VALET_RETRIEVAL",
            DisplayName = "Valet Retrieval",
            Description = "Request your vehicle retrieved and brought to the hotel portico.",
            ServiceCategory = GuestRequestCategory.Valet,
            ResponsibleCapability = "Valet",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 15,
            EscalationMinutes = 20,
            EscalationRole = "Manager",
            SortOrder = 8,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableValetParking"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "BELLDESK_LUGGAGE",
            DisplayName = "Luggage Assistance",
            Description = "Bell desk porter assistance for baggage check-in, storage, or collection.",
            ServiceCategory = GuestRequestCategory.Luggage,
            ResponsibleCapability = "BellDesk",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 15,
            EscalationMinutes = 25,
            EscalationRole = "Manager",
            SortOrder = 9,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableBellDesk"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "FRONTDESK_WAKEUP",
            DisplayName = "Wake-Up Call",
            Description = "Personalized morning or departure wake-up call from front desk.",
            ServiceCategory = GuestRequestCategory.WakeUpCall,
            ResponsibleCapability = "FrontDesk",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 10,
            EscalationMinutes = 15,
            EscalationRole = "FrontDeskSupervisor",
            SortOrder = 10,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableWakeUpCalls"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "DINING_ASSISTANCE",
            DisplayName = "Dining Assistance",
            Description = "Direct in-room dining assistance for custom meals and dietary requests.",
            ServiceCategory = GuestRequestCategory.DiningAssistance,
            ResponsibleCapability = "InRoomDining",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 20,
            EscalationMinutes = 30,
            EscalationRole = "ExecutiveChef",
            SortOrder = 11,
            AvailabilityMode = "Always",
            DependentFeatureFlag = "EnableRoomService"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "SPA_WELLNESS",
            DisplayName = "Spa & Wellness Inquiry",
            Description = "Ayurvedic treatments, body therapies, and wellness inquiries.",
            ServiceCategory = GuestRequestCategory.Concierge,
            ResponsibleCapability = "Concierge",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 30,
            EscalationMinutes = 45,
            EscalationRole = "Manager",
            SortOrder = 12,
            AvailabilityMode = "Scheduled",
            OperatingHoursStart = new TimeSpan(8, 0, 0),
            OperatingHoursEnd = new TimeSpan(21, 0, 0),
            DependentFeatureFlag = "EnableSpaModule"
        },
        new()
        {
            PropertyId = propertyId,
            Code = "MAINTENANCE_REPAIR",
            DisplayName = "Maintenance & Engineering",
            Description = "Report air conditioning, electrical, plumbing, or room fixture issues.",
            ServiceCategory = GuestRequestCategory.Maintenance,
            ResponsibleCapability = "Engineering",
            IsEnabled = true,
            GuestPortalVisible = true,
            SlaMinutes = 20,
            EscalationMinutes = 35,
            EscalationRole = "Manager",
            SortOrder = 13,
            AvailabilityMode = "Always",
            DependentFeatureFlag = null
        }
    };
}
