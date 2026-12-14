using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Application.Reservations;

/// <summary>
/// Authoritative application service governing the complete reservation lifecycle:
/// Pending -> Confirmed -> CheckedIn -> CheckedOut / Cancelled / NoShow.
/// Revalidates availability on every modification without retroactively altering historical rates.
/// </summary>
public class ReservationService(
    ApplicationDbContext db,
    RoomAvailabilityService? availability = null,
    CheckInService? checkInService = null,
    ILogger<ReservationService>? logger = null,
    HotelAuditService? audit = null,
    BookingHandoffService? bookingHandoffs = null)
{
    private readonly RoomAvailabilityService _availability = availability ?? new RoomAvailabilityService(db);
    private readonly BookingHandoffService _bookingHandoffs = bookingHandoffs ??
        new BookingHandoffService(db, new OperationalAttentionService(db));

    /// <summary>
    /// Creates a new guest reservation.
    /// </summary>
    public async Task<string?> CreateAsync(GuestBooking booking)
    {
        if (booking.CheckInDate.Date < DateTime.Today || booking.CheckOutDate.Date <= booking.CheckInDate.Date)
            return "Choose an arrival today or later and a departure after arrival.";
        if (!ReservationSource.All.Contains(booking.Source, StringComparer.Ordinal))
            return "Select a valid reservation source.";

        using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var room = await db.Room.FirstOrDefaultAsync(r =>
            r.ID == booking.RoomId && r.PropertyId == booking.PropertyId && r.Status == 1);
        if (room == null) return "Select an active room.";

        if (booking.Adults < 1 || booking.Children < 0 || booking.Adults + booking.Children > room.Occupancy)
            return "The party exceeds the selected room capacity.";

        var availResult = await _availability.CheckAsync(room.ID, booking.CheckInDate, booking.CheckOutDate);
        if (!availResult.IsAvailable)
            return availResult.Reason;

        booking.Id = 0;
        booking.RoomName = room.Name;
        booking.AssignedRoomId = room.ID;
        booking.AssignedRoomName = room.Name;
        booking.RoomCategoryId = room.RoomCategoryId;
        booking.Status = BookingStatus.Confirmed;
        if (booking.Source == ReservationSource.Unknown)
            booking.Source = ReservationSource.FrontDesk;
        booking.CreatedAt = DateTime.UtcNow;

        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        logger?.LogInformation("[SharannOS Reservations] Reservation {BookingId} created for {GuestName} (Room {RoomName}).",
            booking.Id, booking.GuestName, booking.RoomName);

        return null;
    }

    /// <summary>
    /// Confirms a pending reservation.
    /// </summary>
    public async Task<string?> ConfirmAsync(int bookingId, string actor = "Staff")
    {
        var booking = await db.GuestBookings.FindAsync(bookingId);
        if (booking == null) return "Reservation not found.";

        if (booking.Status != BookingStatus.Pending && booking.Status != BookingStatus.Confirmed)
            return $"Cannot confirm reservation in '{booking.Status}' status.";

        if (booking.Status == BookingStatus.Confirmed) return null;
        booking.Status = BookingStatus.Confirmed;
        await db.SaveChangesAsync();
        if (audit != null)
            await audit.LogAsync(nameof(GuestBooking), booking.Id.ToString(),
                "ReservationConfirmed", actor, new { booking.PropertyId });

        logger?.LogInformation("[SharannOS Reservations] Reservation {BookingId} confirmed by {Actor}.", bookingId, actor);
        return null;
    }

    /// <summary>
    /// Modifies an existing reservation (dates, room, or party size).
    /// Authoritatively revalidates availability without altering booked rates.
    /// </summary>
    public async Task<string?> ModifyAsync(
        int bookingId,
        DateTime newArrival,
        DateTime newDeparture,
        int? newRoomId,
        int adults,
        int children,
        string actor = "Staff")
    {
        var booking = await db.GuestBookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking == null) return "Reservation not found.";
        return await AmendAsync(new ReservationAmendment(
            bookingId, booking.PropertyId, booking.GuestName, booking.MobileNo, booking.Email,
            newArrival, newDeparture, newRoomId ?? booking.AssignedRoomId ?? booking.RoomId,
            adults, children, booking.BoardPlan ?? "EP", booking.SpecialRequest), actor);
    }

    public async Task<string?> AmendAsync(ReservationAmendment change, string actor = "Staff")
    {
        var guestName = change.GuestName?.Trim() ?? string.Empty;
        var mobile = change.MobileNo?.Trim() ?? string.Empty;
        var email = change.Email?.Trim() ?? string.Empty;
        var boardPlan = string.IsNullOrWhiteSpace(change.BoardPlan)
            ? "EP" : change.BoardPlan.Trim().ToUpperInvariant();
        if (guestName.Length == 0 || mobile.Length == 0)
            return "Guest name and mobile number are required.";
        if (email.Length > 0 && !new EmailAddressAttribute().IsValid(email))
            return "Enter a valid email address.";
        if (boardPlan is not ("EP" or "CP" or "MAP" or "AP"))
            return "Select a valid board plan.";
        if (change.Adults < 1 || change.Children < 0 ||
            change.CheckOutDate.Date <= change.CheckInDate.Date)
            return "Choose valid stay dates and guest counts.";

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var booking = await db.GuestBookings.FirstOrDefaultAsync(b =>
            b.Id == change.BookingId && b.PropertyId == change.PropertyId);
        if (booking == null) return "Reservation not found for this property.";
        if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
            db, booking.PropertyId, booking.Id))
            return "Finance must finish the reservation refund before changing this booking.";
        if (booking.Status != BookingStatus.Pending && booking.Status != BookingStatus.Confirmed)
            return $"Cannot amend a reservation in '{booking.Status}' status.";
        if (await db.Folios.AsNoTracking().AnyAsync(f => f.BookingId == booking.Id))
            return "An arrived reservation must be changed through the stay and folio.";

        var room = change.RoomId.HasValue
            ? await db.Room.AsNoTracking().FirstOrDefaultAsync(r =>
                r.ID == change.RoomId.Value && r.PropertyId == change.PropertyId && r.Status == 1)
            : null;
        if (change.RoomId.HasValue && room == null)
            return "Selected room is not active for this property.";
        var categoryId = room != null ? room.RoomCategoryId : booking.RoomCategoryId;
        if (room != null && change.Adults + change.Children > (room.Occupancy ?? 2))
            return $"Room maximum occupancy is {room.Occupancy ?? 2}; booking has {change.Adults + change.Children} guests.";
        if (room == null && categoryId.HasValue)
        {
            var category = await db.RoomCategories.AsNoTracking().FirstOrDefaultAsync(c =>
                c.Id == categoryId.Value && c.PropertyId == change.PropertyId && c.IsActive);
            if (category == null || change.Adults > category.MaxAdults ||
                change.Children > category.MaxChildren)
                return "The requested party exceeds category capacity.";
        }

        var datesChanged = booking.CheckInDate.Date != change.CheckInDate.Date ||
            booking.CheckOutDate.Date != change.CheckOutDate.Date;
        var pricingChanged = datesChanged || booking.Adults != change.Adults ||
            booking.Children != change.Children ||
            !string.Equals(booking.BoardPlan ?? "EP", boardPlan, StringComparison.OrdinalIgnoreCase) ||
            (room != null && room.RoomCategoryId != booking.RoomCategoryId);
        var roomChanged = (booking.AssignedRoomId ?? booking.RoomId) != change.RoomId;
        var hasQuote = await db.InventoryHolds.AsNoTracking().AnyAsync(h =>
            h.GuestBookingId == booking.Id && h.QuoteSnapshotJson != "");
        if (pricingChanged && (hasQuote || booking.GrandTotal > 0 ||
            booking.PaymentStatus == "Paid"))
            return "This priced reservation needs a new quote and finance review before dates, guests, plan, or category can change.";
        if (datesChanged)
        {
            var businessDate = await db.HotelBusinessDates.AsNoTracking()
                .Where(d => d.PropertyId == booking.PropertyId)
                .Select(d => (DateTime?)d.CurrentBusinessDate)
                .FirstOrDefaultAsync() ?? DateTime.Today;
            if (change.CheckInDate.Date < businessDate.Date)
                return "Arrival cannot be moved before the current business date.";
        }

        if (pricingChanged || roomChanged)
        {
            if (room != null)
            {
                var available = await _availability.CheckAsync(room.ID,
                    change.CheckInDate.Date, change.CheckOutDate.Date,
                    excludeBookingId: booking.Id);
                if (!available.IsAvailable) return available.Reason;
            }
            else if (categoryId.HasValue)
            {
                var available = await _availability.CheckCategoryAvailabilityAsync(
                    categoryId.Value, booking.PropertyId,
                    change.CheckInDate.Date, change.CheckOutDate.Date,
                    excludeBookingId: booking.Id);
                if (!available.IsAvailable) return available.Reason;
            }
        }

        var previous = new
        {
            booking.CheckInDate, booking.CheckOutDate, booking.Adults, booking.Children,
            RoomId = booking.AssignedRoomId ?? booking.RoomId, booking.RoomCategoryId,
            booking.BoardPlan
        };
        if (booking.GuestProfileId.HasValue && booking.MobileNo != mobile)
        {
            var tenantId = await db.HotelProperties.AsNoTracking()
                .Where(p => p.Id == booking.PropertyId).Select(p => p.TenantId)
                .FirstOrDefaultAsync();
            if (tenantId <= 0) return "Property tenant could not be resolved.";
            var profile = await db.GuestProfiles.FirstOrDefaultAsync(p =>
                p.TenantId == tenantId && p.MobileNo == mobile);
            if (profile == null)
            {
                profile = new GuestProfile
                {
                    TenantId = tenantId, FullName = guestName, MobileNo = mobile,
                    Email = email, VipTier = GuestVipTier.Standard
                };
                db.GuestProfiles.Add(profile);
                await db.SaveChangesAsync();
            }
            booking.GuestProfileId = profile.Id;
        }

        booking.GuestName = guestName;
        booking.MobileNo = mobile;
        booking.Email = email;
        booking.CheckInDate = change.CheckInDate.Date;
        booking.CheckOutDate = change.CheckOutDate.Date;
        booking.Adults = change.Adults;
        booking.Children = change.Children;
        booking.BoardPlan = boardPlan;
        booking.SpecialRequest = change.SpecialRequest?.Trim() ?? string.Empty;
        booking.AssignedRoomId = room?.ID;
        booking.AssignedRoomName = room?.Name ?? string.Empty;
        booking.RoomId = room?.ID;
        booking.RoomCategoryId = categoryId;
        if (room != null && !hasQuote)
            booking.RoomName = room.Name;
        else if (room == null && categoryId.HasValue && !hasQuote)
            booking.RoomName = await db.RoomCategories.AsNoTracking()
                .Where(c => c.Id == categoryId.Value && c.PropertyId == booking.PropertyId)
                .Select(c => c.CategoryName).FirstOrDefaultAsync() ?? booking.RoomName;
        else if (room == null && !hasQuote)
            booking.RoomName = string.Empty;

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (audit != null)
            await audit.LogAsync(nameof(GuestBooking), booking.Id.ToString(),
                "ReservationAmended", actor,
                new { booking.PropertyId, Previous = previous, Current = new
                {
                    booking.CheckInDate, booking.CheckOutDate, booking.Adults, booking.Children,
                    RoomId = booking.AssignedRoomId ?? booking.RoomId, booking.RoomCategoryId,
                    booking.BoardPlan
                } });
        logger?.LogInformation("[SharannOS Reservations] Reservation {BookingId} amended by {Actor}.",
            booking.Id, actor);
        return null;
    }

    /// <summary>
    /// Cancels a reservation with an audited reason.
    /// </summary>
    public async Task<string?> CancelAsync(int bookingId, string reason, string actor = "Staff")
    {
        if (string.IsNullOrWhiteSpace(reason))
            return "A cancellation reason is required.";

        var booking = await db.GuestBookings.FindAsync(bookingId);
        if (booking == null) return "Reservation not found.";

        if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
            db, booking.PropertyId, booking.Id))
            return "Finance must finish the reservation refund before cancellation.";

        if (booking.Status != BookingStatus.Pending && booking.Status != BookingStatus.Confirmed)
            return $"Cannot cancel a reservation in '{booking.Status}' status.";
        if (await db.Folios.AsNoTracking().AnyAsync(f => f.BookingId == booking.Id))
            return "An arrived reservation must be handled through the stay and folio.";

        booking.Status = BookingStatus.Cancelled;
        booking.CancellationReason = reason.Trim();
        booking.CancelledAt = DateTime.UtcNow;
        booking.CancelledBy = actor;
        await _bookingHandoffs.PrepareCancellationAsync(booking);
        await ReservationAmendmentRequestService.SupersedePendingAsync(db,
            booking.PropertyId, booking.Id, "Reservation cancelled before amendment settlement.", actor);

        if (booking.PaymentGuaranteeType == "CashfreePayNow" && booking.PaymentStatus == "Paid")
        {
            var captures = await db.ReservationPaymentCaptures
                .Where(c => c.GuestBookingId == booking.Id &&
                    c.Status == Domain.Reservations.ReservationPaymentCapture.Applied)
                .ToListAsync();
            foreach (var capture in captures)
                capture.ReviewReason = "Prepaid reservation cancelled; assess refund under the accepted cancellation terms.";
        }

        await db.SaveChangesAsync();
        if (audit != null)
            await audit.LogAsync(nameof(GuestBooking), booking.Id.ToString(),
                "ReservationCancelled", actor,
                new { booking.PropertyId, booking.CancellationReason, RefundReviewRequired =
                    booking.PaymentGuaranteeType == "CashfreePayNow" && booking.PaymentStatus == "Paid" });

        logger?.LogInformation("[SharannOS Reservations] Reservation {BookingId} cancelled by {Actor}. Reason: {Reason}.",
            bookingId, actor, reason);

        return null;
    }

    /// <summary>
    /// Reassigns or assigns a specific room to an active reservation.
    /// </summary>
    public async Task<string?> AssignRoomAsync(int bookingId, int roomId, string actor = "Staff")
    {
        var booking = await db.GuestBookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking == null) return "Reservation not found.";

        if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
            db, booking.PropertyId, booking.Id))
            return "Finance must finish the reservation settlement before assigning a room.";
        return await AmendAsync(new ReservationAmendment(
            booking.Id, booking.PropertyId, booking.GuestName, booking.MobileNo, booking.Email,
            booking.CheckInDate, booking.CheckOutDate, roomId,
            booking.Adults, booking.Children, booking.BoardPlan ?? "EP", booking.SpecialRequest),
            actor);
    }

    /// <summary>
    /// Marks a reservation as No-Show.
    /// </summary>
    public async Task<string?> NoShowAsync(int bookingId, string actor = "Staff")
    {
        var booking = await db.GuestBookings.FindAsync(bookingId);
        if (booking == null) return "Reservation not found.";

        if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
            db, booking.PropertyId, booking.Id))
            return "Finance must finish the reservation settlement before marking No-Show.";

        if (booking.Status != BookingStatus.Confirmed && booking.Status != BookingStatus.Pending)
            return $"Cannot mark '{booking.Status}' reservation as No-Show.";
        if (await db.Folios.AsNoTracking().AnyAsync(f => f.BookingId == booking.Id))
            return "An arrived reservation cannot be marked as No-Show.";

        var businessDate = await db.HotelBusinessDates.AsNoTracking()
            .Where(date => date.PropertyId == booking.PropertyId)
            .Select(date => (DateTime?)date.CurrentBusinessDate)
            .FirstOrDefaultAsync() ?? DateTime.Today;
        if (booking.CheckInDate.Date > businessDate.Date)
            return "A future arrival cannot be marked as No-Show.";

        booking.Status = BookingStatus.NoShow;
        await _bookingHandoffs.PrepareCancellationAsync(booking);
        await ReservationAmendmentRequestService.SupersedePendingAsync(db,
            booking.PropertyId, booking.Id, "Reservation marked No-Show before amendment settlement.", actor);
        if (booking.PaymentGuaranteeType == "CashfreePayNow" && booking.PaymentStatus == "Paid")
        {
            var captures = await db.ReservationPaymentCaptures
                .Where(c => c.GuestBookingId == booking.Id &&
                    c.Status == Domain.Reservations.ReservationPaymentCapture.Applied)
                .ToListAsync();
            foreach (var capture in captures)
                capture.ReviewReason = "Prepaid reservation marked No-Show; assess retention or refund under the accepted terms.";
        }
        await db.SaveChangesAsync();
        if (audit != null)
            await audit.LogAsync(nameof(GuestBooking), booking.Id.ToString(),
                "ReservationNoShow", actor,
                new { booking.PropertyId, BusinessDate = businessDate.Date,
                    RefundReviewRequired = booking.PaymentGuaranteeType == "CashfreePayNow" &&
                        booking.PaymentStatus == "Paid" });

        logger?.LogInformation("[SharannOS Reservations] Reservation {BookingId} marked as No-Show by {Actor}.",
            bookingId, actor);

        return null;
    }

    /// <summary>
    /// Processes a Walk-in check-in atomically.
    /// </summary>
    public async Task<string?> WalkInAsync(CheckIn model, string actor = "Staff")
    {
        if (checkInService == null)
            return "CheckInService is not configured for walk-in operations.";

        return await checkInService.CheckInAsync(model, actor);
    }
}

public sealed record ReservationAmendment(
    int BookingId,
    int PropertyId,
    string GuestName,
    string MobileNo,
    string Email,
    DateTime CheckInDate,
    DateTime CheckOutDate,
    int? RoomId,
    int Adults,
    int Children,
    string BoardPlan,
    string? SpecialRequest);
