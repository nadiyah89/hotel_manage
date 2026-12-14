using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Configuration;

/// <summary>
/// Authoritative service managing property-level modular feature toggles.
/// </summary>
public class PropertyConfigurationService(ApplicationDbContext db, ILogger<PropertyConfigurationService>? logger = null)
{
    public async Task<PropertyFeatureSettings> GetSettingsAsync(int propertyId = 1)
    {
        var settings = await db.PropertyFeatureSettings.FirstOrDefaultAsync(p => p.PropertyId == propertyId);
        if (settings != null) return settings;

        // Initialize defaults if not seeded
        settings = new PropertyFeatureSettings { PropertyId = propertyId };
        db.PropertyFeatureSettings.Add(settings);
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            // Another concurrent request may have initialized it
            return await db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == propertyId);
        }
        return settings;
    }

    public async Task<bool> IsFeatureEnabledAsync(Func<PropertyFeatureSettings, bool> featureSelector, int propertyId = 1)
    {
        var settings = await GetSettingsAsync(propertyId);
        return featureSelector(settings);
    }

    public async Task<PropertyFeatureSettings> UpdateSettingsAsync(PropertyFeatureSettings updated, string actor = "Staff")
    {
        var existing = await GetSettingsAsync(updated.PropertyId);

        existing.EnablePmsCore = true;
        existing.EnableHousekeeping = true;
        existing.EnableFolioLedger = true;
        existing.EnableGuestCrm = true;

        existing.PropertyName = updated.PropertyName;
        existing.EnableGuestRequests = updated.EnableGuestRequests;
        existing.EnableConcierge = updated.EnableConcierge;
        existing.EnableBellDesk = updated.EnableBellDesk;
        existing.EnableLaundryService = updated.EnableLaundryService;
        existing.EnableMinibar = updated.EnableMinibar;
        existing.EnableRoomService = updated.EnableRoomService;
        existing.EnableRestaurantPos = updated.EnableRestaurantPos;
        existing.EnableTransportService = updated.EnableTransportService;
        existing.EnableWakeUpCalls = updated.EnableWakeUpCalls;
        existing.EnableLostAndFound = updated.EnableLostAndFound;
        existing.EnableComplaintsAndRecovery = updated.EnableComplaintsAndRecovery;
        existing.EnableSpecialOccasions = updated.EnableSpecialOccasions;
        existing.EnableValetParking = updated.EnableValetParking;
        existing.EnableSpaModule = updated.EnableSpaModule;
        existing.EnableSalonModule = updated.EnableSalonModule;
        existing.EnableFitnessPool = updated.EnableFitnessPool;
        existing.EnableBanquets = updated.EnableBanquets;
        existing.EnableMiceModule = updated.EnableMiceModule;
        existing.EnableCorporateAccounts = updated.EnableCorporateAccounts;
        existing.EnableExecutiveLounge = updated.EnableExecutiveLounge;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Config] Property {PropertyId} feature settings updated by {Actor}.", updated.PropertyId, actor);
        return existing;
    }
}
