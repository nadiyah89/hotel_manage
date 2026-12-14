using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Events;

public class MiceAvService(
    ApplicationDbContext db,
    ILogger<MiceAvService>? logger = null)
{
    public async Task<MeetingAvRequirement> ConfigureAvRequirementAsync(int propertyId, MeetingAvRequirement req, string actor = "AvTechnician")
    {
        if (!await db.MeetingBookings.AnyAsync(b => b.Id == req.MeetingBookingId && b.PropertyId == propertyId))
            throw new KeyNotFoundException("Meeting booking not found for this property.");

        db.MeetingAvRequirements.Add(req);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS MICE AV] Hybrid AV setup configured for Booking {BookingId}. Platform: {Platform}, BW: {BW}Mbps.",
            req.MeetingBookingId, req.VideoConferencingPlatform, req.DedicatedBandwidthMbps);

        return req;
    }

    public async Task<string?> UpdateAvStatusAsync(int propertyId, int avReqId, string status, string actor = "AvTechnician")
    {
        var req = await db.MeetingAvRequirements.FirstOrDefaultAsync(r => r.Id == avReqId &&
            db.MeetingBookings.Any(b => b.Id == r.MeetingBookingId && b.PropertyId == propertyId));
        if (req == null) return "AV requirement record not found.";

        req.Status = status.Trim();
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS MICE AV] AV requirement #{Id} status set to {Status} by {Actor}.",
            avReqId, status, actor);

        return null;
    }

    public async Task<MeetingAvRequirement?> GetByBookingIdAsync(int propertyId, int bookingId)
    {
        return await db.MeetingAvRequirements.FirstOrDefaultAsync(r => r.MeetingBookingId == bookingId &&
            db.MeetingBookings.Any(b => b.Id == bookingId && b.PropertyId == propertyId));
    }
}
