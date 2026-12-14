using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Booking;

/// <summary>
/// Pre-arrival operational handoff service.
/// Safely transforms confirmed or requested booking enhancements into operational departmental workflows:
/// - Transport bookings (Airport Pickup / Drop)
/// - Spa requests (Appointment scheduling)
/// - Special Occasions (Floral & Cake setup)
/// - Valet parking arrival preparation
/// - Front Desk Operational Attention (Early check-in / late checkout)
/// Uses the snapshot's stable booking/enhancement/handoff key for idempotency.
/// </summary>
public class BookingHandoffService
{
    private readonly ApplicationDbContext _db;
    private readonly Operations.OperationalAttentionService _attentionService;
    private readonly ILogger<BookingHandoffService>? _logger;

    public BookingHandoffService(
        ApplicationDbContext db,
        Operations.OperationalAttentionService attentionService,
        ILogger<BookingHandoffService>? logger = null)
    {
        _db = db;
        _attentionService = attentionService;
        _logger = logger;
    }

    /// <summary>
    /// Processes all pending enhancement snapshots for a booking and generates corresponding departmental work.
    /// Fully idempotent.
    /// </summary>
    public async Task ProcessHandoffsForBookingAsync(int bookingId)
    {
        var booking = await _db.GuestBookings
            .Include(b => b.EnhancementSnapshots)
            .FirstOrDefaultAsync(b => b.Id == bookingId);

        if (booking == null || booking.Status != BookingStatus.Confirmed) return;

        foreach (var snapshot in booking.EnhancementSnapshots)
        {
            if (snapshot.HandoffStatus != "Pending" || snapshot.OperationalHandoffType == BookingEnhancementHandoffType.None)
            {
                continue;
            }

            var idempotencyKey = snapshot.HandoffIdempotencyKey ?? $"BK{booking.Id}_ENH{snapshot.Id}_{snapshot.OperationalHandoffType}";

            try
            {
                switch (snapshot.OperationalHandoffType)
                {
                    case BookingEnhancementHandoffType.Transport:
                        await DispatchTransportHandoffAsync(booking, snapshot, idempotencyKey);
                        break;

                    case BookingEnhancementHandoffType.Spa:
                        await DispatchSpaHandoffAsync(booking, snapshot, idempotencyKey);
                        break;

                    case BookingEnhancementHandoffType.SpecialOccasion:
                        await DispatchSpecialOccasionHandoffAsync(booking, snapshot, idempotencyKey);
                        break;

                    case BookingEnhancementHandoffType.Valet:
                        await DispatchValetHandoffAsync(booking, snapshot, idempotencyKey);
                        break;

                    case BookingEnhancementHandoffType.FrontDeskAttention:
                    case BookingEnhancementHandoffType.HousekeepingAttention:
                        await DispatchAttentionHandoffAsync(booking, snapshot, idempotencyKey);
                        break;

                    default:
                        snapshot.HandoffStatus = "NotApplicable";
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "[SharannOS Handoff] Failed to process handoff {Key} for Booking #{BookingId}",
                    idempotencyKey, bookingId);
            }
        }

        await _db.SaveChangesAsync();
    }

    // The caller commits these changes with the reservation status transition.
    public async Task PrepareCancellationAsync(GuestBooking booking)
    {
        var snapshots = await _db.BookingEnhancementSnapshots
            .Where(s => s.GuestBookingId == booking.Id &&
                (s.HandoffStatus == "Pending" || s.HandoffStatus == "Dispatched"))
            .ToListAsync();

        foreach (var snapshot in snapshots)
        {
            var key = snapshot.HandoffIdempotencyKey ??
                $"BK{booking.Id}_ENH{snapshot.Id}_{snapshot.OperationalHandoffType}";
            var reviewRequired = false;

            if (snapshot.HandoffStatus == "Dispatched" &&
                snapshot.OperationalHandoffType == BookingEnhancementHandoffType.Transport &&
                snapshot.IsGuaranteed)
            {
                if (!int.TryParse(snapshot.HandoffEntityId, out var transportId))
                {
                    reviewRequired = true;
                }
                else
                {
                    var transport = await _db.TransportBookings.FirstOrDefaultAsync(t =>
                        t.Id == transportId && t.Notes.Contains(key) &&
                        (t.PropertyId == booking.PropertyId || !t.PropertyId.HasValue));
                    if (transport == null) reviewRequired = true;
                    else if (transport.Status is "Scheduled" or "Dispatched")
                    {
                        transport.Status = "Cancelled";
                        transport.CancelledAt = DateTime.UtcNow;
                        transport.Notes += $" | Reservation #{booking.Id} cancelled.";
                    }
                    else if (transport.Status != "Cancelled") reviewRequired = true;
                }
            }
            else if (snapshot.HandoffStatus == "Dispatched" &&
                snapshot.OperationalHandoffType == BookingEnhancementHandoffType.SpecialOccasion)
            {
                if (!int.TryParse(snapshot.HandoffEntityId, out var occasionId))
                {
                    reviewRequired = true;
                }
                else
                {
                    var occasion = await _db.SpecialOccasions.FirstOrDefaultAsync(o =>
                        o.Id == occasionId && o.Notes.Contains(key) &&
                        (o.PropertyId == booking.PropertyId || !o.PropertyId.HasValue));
                    if (occasion == null) reviewRequired = true;
                    else if (occasion.Status == "Planned") occasion.Status = "Cancelled";
                    else if (occasion.Status != "Cancelled") reviewRequired = true;
                }
            }
            else if (snapshot.HandoffStatus == "Dispatched" &&
                snapshot.OperationalHandoffType == BookingEnhancementHandoffType.Spa)
            {
                var spaBooking = await _db.SpaBookings.FirstOrDefaultAsync(s =>
                    s.PropertyId == booking.PropertyId && s.IdempotencyKey == key);
                if (spaBooking?.Status is "Requested" or "Confirmed")
                    spaBooking.Status = "Cancelled";
                else if (spaBooking != null && spaBooking.Status != "Cancelled")
                    reviewRequired = true;
            }

            var attentionKeys = new[] { key, $"ATT_{key}" };
            var attentionItems = await _db.OperationalAttentionItems
                .Where(i => i.PropertyId == booking.PropertyId && attentionKeys.Contains(i.IdempotencyKey) &&
                    i.Status == OperationalAttentionStatus.Open)
                .ToListAsync();
            foreach (var item in attentionItems)
            {
                item.Status = OperationalAttentionStatus.Resolved;
                item.ResolvedAt = DateTime.UtcNow;
                item.UpdatedAt = DateTime.UtcNow;
            }

            snapshot.HandoffStatus = reviewRequired ? "ReviewRequired" : "Cancelled";
            if (reviewRequired)
            {
                await _attentionService.UpsertOpenAsync(
                    idempotencyKey: $"REVIEW_{key}",
                    kind: OperationalAttentionKind.ServiceSla,
                    department: snapshot.OperationalHandoffType == BookingEnhancementHandoffType.Transport
                        ? "Transport" : snapshot.OperationalHandoffType == BookingEnhancementHandoffType.Valet
                            ? "Valet" : snapshot.OperationalHandoffType == BookingEnhancementHandoffType.Spa
                                ? "Wellness" : "FrontDesk",
                    severity: OperationalAttentionSeverity.High,
                    entityName: nameof(GuestBooking),
                    entityId: booking.Id.ToString(),
                    reason: $"Reservation #{booking.Id} is {booking.Status} after {snapshot.DisplayName} work started or was completed.",
                    recommendedAction: "Review the operational work and any charge or refund before closing this item.",
                    dueAt: DateTime.UtcNow,
                    propertyId: booking.PropertyId);
            }
        }
    }

    private async Task DispatchTransportHandoffAsync(GuestBooking booking, BookingEnhancementSnapshot snapshot, string idempotencyKey)
    {
        if (!snapshot.IsGuaranteed)
        {
            var request = await _attentionService.UpsertOpenAsync(
                idempotencyKey: idempotencyKey,
                kind: OperationalAttentionKind.TransportAssignment,
                department: "Transport",
                severity: OperationalAttentionSeverity.Normal,
                entityName: nameof(GuestBooking),
                entityId: booking.Id.ToString(),
                reason: $"Airport transfer requested by {booking.GuestName} for arrival {booking.CheckInDate:dd MMM yyyy}; subject to flight and vehicle confirmation.",
                recommendedAction: "Confirm flight details, vehicle availability, and price with the guest before scheduling transport.",
                dueAt: booking.CheckInDate.Date.AddDays(-1).AddHours(12),
                propertyId: booking.PropertyId);

            snapshot.HandoffStatus = "Dispatched";
            snapshot.HandoffEntityId = request.Id.ToString();
            return;
        }

        var existingTransport = await _db.TransportBookings
            .FirstOrDefaultAsync(t => t.Notes.Contains(idempotencyKey));

        if (existingTransport != null)
        {
            snapshot.HandoffStatus = "Dispatched";
            snapshot.HandoffEntityId = existingTransport.Id.ToString();
            return;
        }

        var transport = new TransportBooking
        {
            PropertyId = booking.PropertyId,
            GuestName = booking.GuestName,
            ContactNumber = booking.MobileNo,
            BookingType = "AirportPickup",
            PickupLocation = "Airport Arrival Terminal",
            DropLocation = "Hotel Main Lobby",
            ScheduledDateTime = booking.CheckInDate.Date.AddHours(14), // Default check-in time or estimated
            PassengerCount = booking.Adults + booking.Children,
            VehicleType = "LuxurySedan",
            EstimatedAmount = snapshot.TotalBasePrice,
            Status = "Scheduled",
            Notes = $"Pre-arrival booking enhancement. IdempotencyKey: {idempotencyKey}. Guest Notes: {snapshot.GuestNotes ?? "None"}",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "BookingEngine"
        };

        _db.TransportBookings.Add(transport);
        await _db.SaveChangesAsync();

        snapshot.HandoffStatus = "Dispatched";
        snapshot.HandoffEntityId = transport.Id.ToString();

        // Also register high-visibility arrival attention
        await _attentionService.UpsertOpenAsync(
            idempotencyKey: $"ATT_{idempotencyKey}",
            kind: OperationalAttentionKind.TransportAssignment,
            department: "Transport",
            severity: OperationalAttentionSeverity.Normal,
            entityName: nameof(TransportBooking),
            entityId: transport.Id.ToString(),
            reason: $"Chauffeured airport transfer booked for {booking.GuestName} arriving {booking.CheckInDate:dd MMM yyyy}.",
            recommendedAction: "Assign chauffeur and coordinate flight details prior to arrival.",
            dueAt: booking.CheckInDate.Date.AddHours(10),
            propertyId: booking.PropertyId);
    }

    private async Task DispatchSpaHandoffAsync(GuestBooking booking, BookingEnhancementSnapshot snapshot, string idempotencyKey)
    {
        var existingAttention = await _db.OperationalAttentionItems
            .FirstOrDefaultAsync(a => a.IdempotencyKey == idempotencyKey);

        if (existingAttention != null)
        {
            snapshot.HandoffStatus = "Dispatched";
            snapshot.HandoffEntityId = existingAttention.Id.ToString();
            return;
        }

        // Spa booking requires treatment room & therapist scheduling; create Operational Attention for Spa Concierge
        var item = await _attentionService.UpsertOpenAsync(
            idempotencyKey: idempotencyKey,
            kind: OperationalAttentionKind.ServiceSla,
            department: "Wellness",
            severity: OperationalAttentionSeverity.Normal,
            entityName: nameof(GuestBooking),
            entityId: booking.Id.ToString(),
            reason: $"Guest {booking.GuestName} requested {snapshot.DisplayName} ({snapshot.Quantity} guest(s)).",
            recommendedAction: "Contact guest to schedule preferred treatment time slot and assign therapist.",
            dueAt: booking.CheckInDate.Date.AddHours(12),
            propertyId: booking.PropertyId);

        snapshot.HandoffStatus = "Dispatched";
        snapshot.HandoffEntityId = item.Id.ToString();
    }

    private async Task DispatchValetHandoffAsync(GuestBooking booking, BookingEnhancementSnapshot snapshot, string idempotencyKey)
    {
        var item = await _attentionService.UpsertOpenAsync(
            idempotencyKey: idempotencyKey,
            kind: OperationalAttentionKind.ArrivalReadiness,
            department: "Valet",
            severity: OperationalAttentionSeverity.Normal,
            entityName: nameof(GuestBooking),
            entityId: booking.Id.ToString(),
            reason: $"Valet parking reserved for {booking.GuestName}, arriving {booking.CheckInDate:dd MMM yyyy}.",
            recommendedAction: "Prepare a parking bay and confirm vehicle and EV charging details with the guest. Record the vehicle at arrival.",
            dueAt: booking.CheckInDate.Date.AddHours(12),
            propertyId: booking.PropertyId);

        snapshot.HandoffStatus = "Dispatched";
        snapshot.HandoffEntityId = item.Id.ToString();
    }

    private async Task DispatchSpecialOccasionHandoffAsync(GuestBooking booking, BookingEnhancementSnapshot snapshot, string idempotencyKey)
    {
        var existingOccasion = await _db.SpecialOccasions
            .FirstOrDefaultAsync(o => o.Notes.Contains(idempotencyKey));

        if (existingOccasion != null)
        {
            snapshot.HandoffStatus = "Dispatched";
            snapshot.HandoffEntityId = existingOccasion.Id.ToString();
            return;
        }

        var occasion = new SpecialOccasion
        {
            PropertyId = booking.PropertyId,
            GuestName = booking.GuestName,
            OccasionType = "Celebration",
            OccasionDate = booking.CheckInDate.Date,
            Notes = $"Pre-arrival enhancement: {snapshot.DisplayName}. IdempotencyKey: {idempotencyKey}. Notes: {snapshot.GuestNotes ?? "Celebration setup requested."}",
            HousekeepingAmenityRequested = true,
            PastryAmenityRequested = true,
            FrontDeskGreetingRequested = true,
            Status = "Planned",
            CreatedAt = DateTime.UtcNow
        };

        _db.SpecialOccasions.Add(occasion);
        await _db.SaveChangesAsync();

        snapshot.HandoffStatus = "Dispatched";
        snapshot.HandoffEntityId = occasion.Id.ToString();

        // Operational attention for Guest Experience / Front Desk
        await _attentionService.UpsertOpenAsync(
            idempotencyKey: $"ATT_{idempotencyKey}",
            kind: OperationalAttentionKind.ArrivalReadiness,
            department: "FrontDesk",
            severity: OperationalAttentionSeverity.Normal,
            entityName: nameof(SpecialOccasion),
            entityId: occasion.Id.ToString(),
            reason: $"Special occasion setup requested for {booking.GuestName} on arrival date {booking.CheckInDate:dd MMM yyyy}.",
            recommendedAction: "Coordinate with Housekeeping and Patisserie for welcome amenities in room.",
            dueAt: booking.CheckInDate.Date.AddHours(12),
            propertyId: booking.PropertyId);
    }

    private async Task DispatchAttentionHandoffAsync(GuestBooking booking, BookingEnhancementSnapshot snapshot, string idempotencyKey)
    {
        var dept = snapshot.OperationalHandoffType == BookingEnhancementHandoffType.HousekeepingAttention ? "Housekeeping" : "FrontDesk";
        var reason = $"{snapshot.DisplayName} requested for {booking.GuestName}. (Status: {(snapshot.IsGuaranteed ? "Confirmed" : "Request Subject to Availability")})";
        var action = snapshot.Code == "EARLY_CHECKIN"
            ? "Prioritize room turnover so room is inspected and ready by 10:00 AM."
            : "Review departure schedule on check-out date to confirm extended stay availability.";

        var item = await _attentionService.UpsertOpenAsync(
            idempotencyKey: idempotencyKey,
            kind: OperationalAttentionKind.ArrivalReadiness,
            department: dept,
            severity: OperationalAttentionSeverity.Normal,
            entityName: nameof(GuestBooking),
            entityId: booking.Id.ToString(),
            reason: reason,
            recommendedAction: action,
            dueAt: (snapshot.Code == "LATE_CHECKOUT" ? booking.CheckOutDate : booking.CheckInDate).Date.AddHours(9),
            propertyId: booking.PropertyId);

        snapshot.HandoffStatus = "Dispatched";
        snapshot.HandoffEntityId = item.Id.ToString();
    }
}
