using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Recreation;

public class RecreationService(
    ApplicationDbContext db,
    PropertyConfigurationService propertyConfig,
    ILogger<RecreationService>? logger = null)
{
    public async Task<string?> UpdateFacilityStatusAsync(int facilityId, string status, string maintenanceReason = "", string actor = "Staff")
    {
        var facility = await db.RecreationFacilities.FindAsync(facilityId);
        if (facility == null) return "Recreation facility not found.";

        facility.Status = status.Trim();
        facility.MaintenanceReason = maintenanceReason.Trim();
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Recreation] Facility {Name} status updated to {Status} by {Actor}.",
            facility.FacilityName, status, actor);

        return null;
    }

    public async Task<(string? Error, PoolPass? Pass)> IssuePoolPassAsync(PoolPass pass, string actor = "Staff")
    {
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableFitnessPool))
            return ("Fitness and Pool operations are disabled for this property.", null);

        pass.IssuedAt = DateTime.UtcNow;
        db.PoolPasses.Add(pass);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Recreation] Pool pass issued to {Guest} ({Count} guests).", pass.GuestName, pass.GuestCount);
        return (null, pass);
    }

    public async Task<(string? Error, BusinessCenterBooking? Booking)> BookBusinessCenterAsync(BusinessCenterBooking booking, string actor = "Staff")
    {
        booking.CreatedAt = DateTime.UtcNow;
        booking.Status = "Confirmed";
        db.BusinessCenterBookings.Add(booking);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS BusinessCenter] Pod booked for {Guest} ({Type}) from {Start} to {End}.",
            booking.GuestName, booking.ServiceType, booking.StartTime, booking.EndTime);

        return (null, booking);
    }

    public async Task<List<RecreationFacility>> GetAllFacilitiesAsync()
    {
        return await db.RecreationFacilities.ToListAsync();
    }
}
