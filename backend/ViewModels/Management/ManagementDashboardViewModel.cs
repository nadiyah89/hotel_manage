using Dotnetdashboard.Application.Tenancy;

namespace Dotnetdashboard.ViewModels.Management;

public class ManagementDashboardViewModel
{
    public int CurrentPropertyId { get; set; }
    public string CurrentPropertyName { get; set; } = string.Empty;
    public string CurrentPropertyCode { get; set; } = string.Empty;
    public string CurrentTenantName { get; set; } = string.Empty;
    public int AccessiblePropertyCount { get; set; }
    public int ActiveStaffCount { get; set; }
    public int RoomCount { get; set; }
    public int ServiceCount { get; set; }
    public int EnabledServiceCount { get; set; }
    public int BookingEnhancementCount { get; set; }
    public int ActiveBookingEnhancementCount { get; set; }
    public PropertyReadinessReport Readiness { get; set; } = new();
    public bool CanOpenClientAdmin { get; set; }
    public bool CanOpenPropertySettings { get; set; }
    public bool CanOpenStaffDirectory { get; set; }
    public List<ManagementFlowItemViewModel> FlowItems { get; set; } = new();
}

public class ManagementFlowItemViewModel
{
    public int Order { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Icon { get; set; } = "fa-circle";
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = "Index";
    public object? RouteValues { get; set; }
    public string StateLabel { get; set; } = string.Empty;
    public bool IsAvailable { get; set; } = true;
}
