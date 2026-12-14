using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Events;

public class MiceService(
    ApplicationDbContext db,
    PropertyConfigurationService propertyConfig,
    ILogger<MiceService>? logger = null)
{
    public async Task<bool> IsSpaceAvailableAsync(
        int propertyId,
        int eventSpaceId,
        DateTime startTime,
        DateTime endTime,
        int? excludeBookingId = null)
    {
        var now = DateTime.UtcNow;
        if (!await db.EventSpaces.AnyAsync(s => s.Id == eventSpaceId && s.PropertyId == propertyId && s.Status == "Active"))
            return false;

        // Query active overlapping bookings
        // Guardrail 12: A booking conflicts if it is Confirmed OR (Tentative AND hold has not expired)
        var conflict = await db.MeetingBookings.AnyAsync(b =>
            b.PropertyId == propertyId && b.EventSpaceId == eventSpaceId &&
            (!excludeBookingId.HasValue || b.Id != excludeBookingId.Value) &&
            b.Status != MiceBookingStatus.Cancelled &&
            (b.Status == MiceBookingStatus.Confirmed ||
             (b.Status == MiceBookingStatus.Tentative && (!b.TentativeHoldExpiresAt.HasValue || b.TentativeHoldExpiresAt.Value > now))) &&
            b.StartDateTime < endTime &&
            b.EndDateTime > startTime);

        return !conflict;
    }

    public async Task<(string? Error, MeetingBooking? Booking)> CreateBookingAsync(
        int propertyId,
        MeetingBooking booking,
        string actor = "MiceSales",
        int tentativeHoldHours = 48)
    {
        // Guardrail 16: Module Disable Enforcement
        if (propertyId <= 0)
            return ("Select a valid property.", null);
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableMiceModule, propertyId))
            return ("MICE / Conference module is disabled for this property.", null);

        var space = await db.EventSpaces.FirstOrDefaultAsync(s => s.Id == booking.EventSpaceId && s.PropertyId == propertyId && s.Status == "Active");
        if (space == null)
            return ("Selected event venue space is unavailable or inactive.", null);

        booking.PropertyId = propertyId;
        booking.EventSpaceName = space.Name;

        // Capacity check based on setup style
        var maxCapacity = booking.SetupStyle.ToLowerInvariant() switch
        {
            "theater" => space.TheaterCapacity,
            "classroom" => space.ClassroomCapacity,
            "boardroom" => space.BoardroomCapacity,
            "banquet" => space.BanquetCapacity,
            "cocktail" => space.CocktailCapacity,
            _ => space.TheaterCapacity
        };

        if (booking.AttendeeCount > maxCapacity)
            return ($"Requested attendee count ({booking.AttendeeCount}) exceeds venue '{space.Name}' maximum capacity ({maxCapacity}) for setup style '{booking.SetupStyle}'.", null);

        // Guardrail 12: Authoritative venue conflict prevention
        var isAvail = await IsSpaceAvailableAsync(propertyId, booking.EventSpaceId, booking.StartDateTime, booking.EndDateTime);
        if (!isAvail)
            return ($"Venue '{space.Name}' is already reserved or held during the requested schedule.", null);

        if (booking.Status == MiceBookingStatus.Tentative)
        {
            if (!booking.TentativeHoldExpiresAt.HasValue)
                booking.TentativeHoldExpiresAt = DateTime.UtcNow.AddHours(tentativeHoldHours);
        }

        booking.CreatedAt = DateTime.UtcNow;
        booking.CreatedBy = actor;

        db.MeetingBookings.Add(booking);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS MICE] Booking {BookingId} ('{Event}') created for Venue '{Space}' by {Actor}.",
            booking.Id, booking.EventName, space.Name, actor);

        return (null, booking);
    }

    public async Task<string?> ConfirmBookingAsync(int propertyId, int bookingId, decimal depositPaid, string actor = "MiceSales")
    {
        var booking = await db.MeetingBookings.FirstOrDefaultAsync(b => b.Id == bookingId && b.PropertyId == propertyId);
        if (booking == null) return "Meeting booking not found.";

        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableMiceModule, propertyId))
            return "MICE / Conference module is disabled for this property.";

        // Revalidate availability before confirming
        var isAvail = await IsSpaceAvailableAsync(propertyId, booking.EventSpaceId, booking.StartDateTime, booking.EndDateTime, excludeBookingId: booking.Id);
        if (!isAvail)
            return "Cannot confirm booking: venue has another conflicting confirmed booking.";

        booking.Status = MiceBookingStatus.Confirmed;
        booking.DepositPaid += depositPaid;
        booking.TentativeHoldExpiresAt = null;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS MICE] Booking {BookingId} confirmed by {Actor} with deposit {Deposit}.",
            bookingId, actor, depositPaid);

        return null;
    }

    public async Task<string?> CancelBookingAsync(int propertyId, int bookingId, string actor = "Staff")
    {
        var booking = await db.MeetingBookings.FirstOrDefaultAsync(b => b.Id == bookingId && b.PropertyId == propertyId);
        if (booking == null) return "Meeting booking not found.";

        booking.Status = MiceBookingStatus.Cancelled;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<int> ReleaseExpiredTentativeHoldsAsync(int propertyId)
    {
        var now = DateTime.UtcNow;
        var expired = await db.MeetingBookings
            .Where(b => b.PropertyId == propertyId && b.Status == MiceBookingStatus.Tentative && b.TentativeHoldExpiresAt.HasValue && b.TentativeHoldExpiresAt.Value < now)
            .ToListAsync();

        foreach (var b in expired)
        {
            b.Status = MiceBookingStatus.Cancelled;
        }

        await db.SaveChangesAsync();
        return expired.Count;
    }

    public async Task<List<MeetingBooking>> GetActiveBookingsAsync(int propertyId)
    {
        return await db.MeetingBookings
            .Where(b => b.PropertyId == propertyId && b.Status != MiceBookingStatus.Cancelled && b.Status != MiceBookingStatus.Completed)
            .OrderBy(b => b.StartDateTime)
            .ToListAsync();
    }
}
