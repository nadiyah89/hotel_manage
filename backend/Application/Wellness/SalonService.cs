using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Wellness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Wellness;

public class SalonService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    PropertyConfigurationService propertyConfig,
    ILogger<SalonService>? logger = null)
{
    public async Task<(string? Error, SalonBooking? Booking)> BookAppointmentAsync(SalonBooking booking, string actor = "Staff", int? propertyId = null)
    {
        var targetPropertyId = propertyId ?? booking.PropertyId;

        // Guardrail 16: Module Disable Enforcement
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableSalonModule, targetPropertyId))
            return ("Salon module is disabled for this property.", null);

        var service = await db.SalonServiceItems.FirstOrDefaultAsync(s =>
            s.Id == booking.ServiceItemId &&
            s.IsActive &&
            s.PropertyId == targetPropertyId);
        if (service == null)
            return ("Selected salon service is unavailable.", null);

        if (booking.CheckInId.HasValue)
        {
            var stayAllowed = await db.CheckIns.AnyAsync(c => c.Id == booking.CheckInId.Value && c.PropertyId == targetPropertyId);
            if (!stayAllowed)
                return ("Selected in-house stay is invalid for this property.", null);
        }

        if (booking.RoomId.HasValue)
        {
            var roomProperty = await db.Room
                .Where(r => r.ID == booking.RoomId.Value)
                .Select(r => (int?)r.PropertyId)
                .FirstOrDefaultAsync();
            if (roomProperty.HasValue && roomProperty.Value != targetPropertyId)
                return ("Selected room is invalid for this property.", null);
        }

        booking.PropertyId = targetPropertyId;
        booking.ServiceName = service.Name;
        booking.DurationMinutes = service.DurationMinutes;
        booking.BufferMinutes = service.BufferMinutes;
        booking.Price = service.Price;
        booking.TaxAmount = decimal.Round(service.Price * 0.18m, 2, MidpointRounding.AwayFromZero);
        booking.TotalAmount = booking.Price + booking.TaxAmount;

        var totalSlotMinutes = service.DurationMinutes + service.BufferMinutes;
        booking.ScheduledEndTime = booking.ScheduledStartTime.AddMinutes(totalSlotMinutes);

        // Guardrail 11: Prevent Stylist Double-Booking
        if (!string.IsNullOrWhiteSpace(booking.StylistName))
        {
            var stylistConflict = await db.SalonBookings.AnyAsync(b =>
                b.PropertyId == targetPropertyId &&
                b.StylistName == booking.StylistName &&
                b.Status != "Cancelled" && b.Status != "NoShow" &&
                b.ScheduledStartTime < booking.ScheduledEndTime &&
                b.ScheduledEndTime > booking.ScheduledStartTime);

            if (stylistConflict)
                return ($"Stylist '{booking.StylistName}' is already booked during this appointment window.", null);
        }

        booking.Status = "Confirmed";
        booking.CreatedAt = DateTime.UtcNow;
        booking.HandledBy = actor;
        if (string.IsNullOrWhiteSpace(booking.IdempotencyKey))
            booking.IdempotencyKey = $"salon-booking-{Guid.NewGuid():N}";

        db.SalonBookings.Add(booking);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Salon] Booking {BookingId} confirmed for {Guest} with stylist '{Stylist}' by {Actor}.",
            booking.Id, booking.GuestName, booking.StylistName, actor);

        return (null, booking);
    }

    public async Task<string?> UpdateStatusAsync(int bookingId, string newStatus, string actor = "Staff", int? propertyId = null)
    {
        var booking = await db.SalonBookings.FirstOrDefaultAsync(b =>
            b.Id == bookingId &&
            (!propertyId.HasValue || b.PropertyId == propertyId.Value));
        if (booking == null) return "Salon booking not found.";

        booking.Status = newStatus.Trim();
        if (newStatus == "Completed")
            booking.CompletedAt = DateTime.UtcNow;

        booking.HandledBy = actor;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<FolioPostingResult> BillToRoomFolioAsync(int bookingId, string actor = "Staff", int? propertyId = null)
    {
        return await folioPostingService.PostSalonBookingToFolioAsync(bookingId, actor, propertyId: propertyId);
    }

    public async Task<List<SalonBooking>> GetActiveBookingsAsync(int? propertyId = null)
    {
        return await db.SalonBookings
            .Where(b => (!propertyId.HasValue || b.PropertyId == propertyId.Value) &&
                        b.Status != "Completed" && b.Status != "Cancelled" && b.Status != "NoShow")
            .OrderBy(b => b.ScheduledStartTime)
            .ToListAsync();
    }
}
