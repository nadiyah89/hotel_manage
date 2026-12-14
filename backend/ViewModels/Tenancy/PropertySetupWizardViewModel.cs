using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.ViewModels.Tenancy;

public class PropertySetupWizardViewModel
{
    public HotelProperty Property { get; set; } = new();
    public Tenant Tenant { get; set; } = new();
    public List<HotelProperty> AuthorizedProperties { get; set; } = new();
    public int ActiveStep { get; set; } = 1;

    public CompanyProfile Profile { get; set; } = new();
    public PropertyFeatureSettings Features { get; set; } = new();

    public List<RoomCategory> Categories { get; set; } = new();
    public List<Room> Rooms { get; set; } = new();

    public List<DiningVenue> Venues { get; set; } = new();
    public List<DiningTable> Tables { get; set; } = new();

    public List<SpaTreatmentRoom> SpaRooms { get; set; } = new();
    public List<SpaTherapist> SpaTherapists { get; set; } = new();

    public List<UserPropertyAccess> StaffMemberships { get; set; } = new();
    public List<ApplicationUsers> AvailableTenantUsers { get; set; } = new();

    public PropertyReadinessReport Readiness { get; set; } = new();

    // Provider Configuration Status
    public string CashfreeStatus { get; set; } = "Not Configured";
    public string EmailStatus { get; set; } = "Not Configured";
    public string WhatsAppStatus { get; set; } = "Not Configured";

    // Flash / alert messages
    public string? StatusMessage { get; set; }
    public string? ErrorMessage { get; set; }
}
