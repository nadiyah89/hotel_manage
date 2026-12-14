namespace Dotnetdashboard.Domain.Configuration;

/// <summary>
/// Authoritative property-level modular configuration.
/// Allows properties to cleanly enable or disable individual hotel operations
/// without dead routes or database errors.
/// </summary>
public class PropertyFeatureSettings
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = "Sharann Luxury Palace & Resorts";

    // Core Modules (Always True for Full-Service Hotels)
    public bool EnablePmsCore { get; set; } = true;
    public bool EnableHousekeeping { get; set; } = true;
    public bool EnableFolioLedger { get; set; } = true;
    public bool EnableGuestCrm { get; set; } = true;
    public bool EnableGuestRequests { get; set; } = true;

    // Operational Ancillaries (Configurable per Property)
    public bool EnableConcierge { get; set; } = true;
    public bool EnableBellDesk { get; set; } = true;
    public bool EnableLaundryService { get; set; } = true;
    public bool EnableMinibar { get; set; } = true;
    public bool EnableRoomService { get; set; } = true;
    public bool EnableRestaurantPos { get; set; } = true;
    public bool EnableTransportService { get; set; } = true;
    public bool EnableWakeUpCalls { get; set; } = true;
    public bool EnableLostAndFound { get; set; } = true;
    public bool EnableComplaintsAndRecovery { get; set; } = true;
    public bool EnableSpecialOccasions { get; set; } = true;

    // Extended Facilities (Property Specific)
    public bool EnableValetParking { get; set; } = false;
    public bool EnableSpaModule { get; set; } = false;
    public bool EnableSalonModule { get; set; } = false;
    public bool EnableFitnessPool { get; set; } = false;
    public bool EnableBanquets { get; set; } = false;
    public bool EnableMiceModule { get; set; } = false;
    public bool EnableCorporateAccounts { get; set; } = false;
    public bool EnableExecutiveLounge { get; set; } = false;
}
