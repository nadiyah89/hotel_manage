using System;
using System.Collections.Generic;
using System.Linq;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.ViewModels.Tenancy;

namespace Dotnetdashboard.ViewModels.Configuration;

public class ServiceCatalogIndexViewModel
{
    public int PropertyId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyCode { get; set; } = string.Empty;
    public List<PropertyServiceCatalogItem> Items { get; set; } = new();
    public List<PropertyServiceCatalogItem> AllItems { get; set; } = new();
    public List<string> ReadinessWarnings { get; set; } = new();
    public List<string> AvailableCapabilities { get; set; } = new();
    public List<string> AvailableEscalationRoles { get; set; } = new();
    public List<ServiceCatalogPropertyOption> AccessibleProperties { get; set; } = new();
    public string? ActiveFilterDepartment { get; set; }
    public string? SearchTerm { get; set; }
    public string? AlertSuccess { get; set; }
    public string? AlertError { get; set; }

    public int TotalServicesCount => AllItems.Count;
    public int EnabledServicesCount => AllItems.Count(i => i.IsEnabled);
    public int GuestPortalVisibleCount => AllItems.Count(i => i.IsEnabled && i.GuestPortalVisible);
}

public class ServiceCatalogUpdateInput
{
    public int Id { get; set; }
    public int PropertyId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ResponsibleCapability { get; set; } = string.Empty;
    public int SlaMinutes { get; set; }
    public int EscalationMinutes { get; set; }
    public string EscalationRole { get; set; } = "Manager";
    public bool IsEnabled { get; set; }
    public bool GuestPortalVisible { get; set; }
    public string AvailabilityMode { get; set; } = "Always";
    public string? OperatingHoursStart { get; set; }
    public string? OperatingHoursEnd { get; set; }
    public bool IsChargeable { get; set; }
    public decimal? BasePrice { get; set; }
}

public class ServiceCatalogToggleInput
{
    public int PropertyId { get; set; }
    public int ItemId { get; set; }
    public bool IsEnabled { get; set; }
}

public class ServiceCatalogResetInput
{
    public int PropertyId { get; set; }
    public string? Code { get; set; }
}

public class ServiceCatalogPropertyOption
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}
