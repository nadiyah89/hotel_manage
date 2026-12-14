using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Domain.Reservations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Reservations;

/// <summary>
/// Authoritative application service for hotel check-in.
/// Validates room cleanliness, date ranges, capacity, availability,
/// atomically transitions room to Occupied, transitions linked reservation to Checked in,
/// computes initial folio charges, and records the stay.
/// </summary>
public class CheckInService(
    ApplicationDbContext db,
    RoomAvailabilityService availability,
    ILogger<CheckInService> logger,
    Dotnetdashboard.Application.Tax.TaxService? taxService = null,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null)
{
    private readonly Dotnetdashboard.Application.Tax.TaxService _taxService = taxService ?? new Dotnetdashboard.Application.Tax.TaxService();

    /// <summary>
    /// Performs a hotel check-in.
    /// Returns null on success; returns a user-facing error message on failure.
    /// </summary>
    public async Task<string?> CheckInAsync(
        CheckIn model,
        string recordedBy,
        int? bookingId = null,
        bool bypassCleaningCheck = false)
    {
        // 1. Date validation
        if (model.CheckOutDate <= model.CheckInDate)
            return "Check-out date must be after check-in date.";
        if (model.Adults < 1)
            return "At least one adult guest is required.";
        if (model.Children < 0)
            return "Number of children cannot be negative.";
        if (model.AdvancePaid < 0)
            return "Advance paid cannot be negative.";

        BookingQuoteSnapshot? bookingQuote = null;
        string? acceptedQuoteJson = null;
        GuestBooking? reservation = null;
        if (bookingId.HasValue)
        {
            reservation = await db.GuestBookings.AsNoTracking().FirstOrDefaultAsync(b =>
                b.Id == bookingId.Value && b.PropertyId == model.PropertyId &&
                b.Status == BookingStatus.Confirmed);
            if (reservation == null)
                return "Confirmed reservation not found for this property.";
            if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
                db, model.PropertyId, reservation.Id))
                return "Finance must finish the reservation refund before check-in.";
            if (reservation.PaymentGuaranteeType == "CashfreePayNow" && reservation.PaymentStatus != "Paid")
                return "Online reservation payment needs finance review before check-in.";

            var hold = await db.InventoryHolds.AsNoTracking()
                .Where(h => h.GuestBookingId == reservation.Id && h.PropertyId == model.PropertyId &&
                    h.Status == InventoryHold.Consumed)
                .OrderByDescending(h => h.CreatedAtUtc).FirstOrDefaultAsync();
            if (reservation.Source == ReservationSource.DirectWeb && hold == null)
                return "The booking quote needs review before check-in.";
            if (hold != null)
            {
                acceptedQuoteJson = hold.QuoteSnapshotJson;
                try { bookingQuote = JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson); }
                catch (JsonException) { return "The booking quote could not be read."; }
                if (bookingQuote == null || bookingQuote.Currency != "INR" ||
                    bookingQuote.PropertyId != model.PropertyId ||
                    bookingQuote.RoomCategoryId != reservation.RoomCategoryId ||
                    bookingQuote.GrandTotal != reservation.GrandTotal ||
                    bookingQuote.GrandTotal != hold.QuotedTotal ||
                    bookingQuote.Enhancements == null ||
                    bookingQuote.SubTotal != bookingQuote.RoomSubTotal + bookingQuote.EnhancementsSubTotal ||
                    bookingQuote.TaxAmount != bookingQuote.RoomTaxAmount + bookingQuote.EnhancementsTaxAmount ||
                    bookingQuote.GrandTotal != bookingQuote.SubTotal + bookingQuote.TaxAmount ||
                    bookingQuote.EnhancementsSubTotal != bookingQuote.Enhancements
                        .Where(line => line.IsGuaranteed).Sum(line => line.BasePrice) ||
                    bookingQuote.EnhancementsTaxAmount != bookingQuote.Enhancements
                        .Where(line => line.IsGuaranteed).Sum(line => line.TaxAmount))
                    return "The booking quote needs review before check-in.";
                if (model.CheckInDate.Date != reservation.CheckInDate.Date ||
                    model.CheckOutDate.Date != reservation.CheckOutDate.Date ||
                    bookingQuote.CheckInDate.Date != reservation.CheckInDate.Date ||
                    bookingQuote.CheckOutDate.Date != reservation.CheckOutDate.Date)
                    return "The check-in dates do not match the reservation.";
                if (model.Adults != bookingQuote.Adults || model.Children != bookingQuote.Children ||
                    reservation.Adults != bookingQuote.Adults || reservation.Children != bookingQuote.Children)
                    return "The guest count does not match the reservation quote. Review the booking before check-in.";
            }

            if (reservation.PaymentStatus == "Paid" &&
                reservation.PaymentGuaranteeType == "CashfreePayNow")
            {
                var capture = await db.ReservationPaymentCaptures.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.GuestBookingId == reservation.Id &&
                        c.Status == ReservationPaymentCapture.Applied);
                var netPaid = capture == null ? null : await ReservationRefundService.GetNetSettledAmountAsync(
                    db, capture, model.PropertyId);
                if (capture == null || bookingQuote == null || netPaid != reservation.GrandTotal)
                    return "Online reservation payment needs finance review before check-in.";
                if (model.AdvancePaid > 0 && model.AdvancePaid != capture.Amount)
                    return "This reservation was paid online. Do not collect another advance at check-in.";
            }
        }

        // 2. Room existence and status
        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == model.RoomId && r.PropertyId == model.PropertyId && r.Status == 1);
        if (room == null)
            return "Selected room does not exist or is inactive.";
        if (bookingQuote != null && room.RoomCategoryId != bookingQuote.RoomCategoryId)
            return "Selected room does not match the booked room category.";

        // 3. Room capacity check
        if (model.Adults + model.Children > room.Occupancy)
            return $"This room has a maximum occupancy of {room.Occupancy} persons.";

        // 4. Room availability check (authoritative)
        var availResult = await availability.CheckAsync(
            model.RoomId,
            model.CheckInDate,
            model.CheckOutDate,
            excludeBookingId: bookingId);

        if (!availResult.IsAvailable)
            return availResult.Reason;

        // 5. A completed cleaning task is still awaiting supervisor approval.
        var roomOp = await db.RoomOperations.FindAsync(model.RoomId);
        if (!bypassCleaningCheck)
        {
            var status = roomOp?.CleaningStatus ?? CleaningStatus.Uninspected;
            if (CleaningStatus.IsOutOfInventory(status))
                return $"Room #{room.Name} is currently {status.ToLowerInvariant()}.";
            if (!CleaningStatus.IsReadyForGuest(status))
                return $"Room #{room.Name} is currently {status}. It must be Clean before check-in.";
        }

        // 6. Calculate initial folio charges (room rate * nights + taxes)
        var nights = Math.Max(1, (model.CheckOutDate.Date - model.CheckInDate.Date).Days);
        var nightlyPrice = bookingQuote?.NightlyRoomTariff ?? (decimal)(room.Price ?? 0);
        var baseRoomCharge = bookingQuote?.RoomSubTotal ?? nights * nightlyPrice;
        
        var extraAdults = bookingQuote == null ? Math.Max(0, model.Adults - (room.Adult ?? 0)) : 0;
        decimal extraGuestCharge = 0;
        if (extraAdults > 0 && (room.ExtraAdult ?? 0) > 0)
        {
            extraGuestCharge = extraAdults * (decimal)(room.ExtraAdult ?? 0) * nights;
        }

        var roomTax = bookingQuote == null
            ? _taxService.CalculateRoomTax(nightlyPrice, baseRoomCharge)
            : new Dotnetdashboard.Application.Tax.TaxBreakdown(
                baseRoomCharge > 0 ? bookingQuote.RoomTaxAmount / baseRoomCharge : 0,
                baseRoomCharge, bookingQuote.RoomTaxAmount, 0, 0, 0);
        var extraTax = extraGuestCharge > 0 ? _taxService.CalculateRoomTax(nightlyPrice, extraGuestCharge) : null;

        var subTotal = baseRoomCharge + extraGuestCharge;
        var totalTax = roomTax.TotalTax + (extraTax?.TotalTax ?? 0m);
        var computedGrandTotal = subTotal + totalTax;

        if (bookingQuote != null)
        {
            model.TotalAmount = bookingQuote.GrandTotal;
            if (reservation?.PaymentStatus == "Paid" &&
                reservation.PaymentGuaranteeType == "CashfreePayNow")
                model.AdvancePaid = bookingQuote.GrandTotal;
        }
        else if (model.TotalAmount <= 0)
        {
            model.TotalAmount = computedGrandTotal;
        }

        if (model.AdvancePaid > model.TotalAmount)
            return "Advance paid cannot exceed the total amount.";

        // Normalize non-null string properties for database persistence
        model.GuestName = model.GuestName?.Trim() ?? string.Empty;
        model.MobileNo = model.MobileNo?.Trim() ?? string.Empty;
        model.Email = model.Email?.Trim() ?? string.Empty;
        model.IdentityProof = model.IdentityProof?.Trim() ?? string.Empty;
        model.Remarks = model.Remarks?.Trim() ?? string.Empty;

        // 7. Persist atomically
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            GuestBooking? linkedBooking = null;
            if (bookingId.HasValue)
            {
                linkedBooking = await db.GuestBookings.AsNoTracking().FirstOrDefaultAsync(b =>
                    b.Id == bookingId.Value && b.PropertyId == model.PropertyId);
                if (linkedBooking == null || linkedBooking.Status != BookingStatus.Confirmed)
                    return "This reservation is no longer confirmed. Refresh before check-in.";
                if (await ReservationAmendmentRequestService.HasUnresolvedRefundAsync(
                    db, model.PropertyId, linkedBooking.Id))
                    return "Finance must finish the reservation refund before check-in.";
                if (linkedBooking.CheckInDate.Date != model.CheckInDate.Date ||
                    linkedBooking.CheckOutDate.Date != model.CheckOutDate.Date ||
                    linkedBooking.GuestName != reservation?.GuestName ||
                    linkedBooking.MobileNo != reservation.MobileNo ||
                    linkedBooking.Email != reservation.Email ||
                    linkedBooking.BoardPlan != reservation.BoardPlan ||
                    linkedBooking.AssignedRoomId != reservation.AssignedRoomId ||
                    linkedBooking.PaymentGuaranteeType != reservation.PaymentGuaranteeType ||
                    linkedBooking.PaymentStatus != reservation.PaymentStatus ||
                    (bookingQuote != null && (linkedBooking.Adults != bookingQuote.Adults ||
                        linkedBooking.Children != bookingQuote.Children ||
                        linkedBooking.RoomCategoryId != bookingQuote.RoomCategoryId ||
                        linkedBooking.GrandTotal != bookingQuote.GrandTotal)))
                    return "The reservation changed. Refresh before check-in.";
                if (bookingQuote != null)
                {
                    var currentQuoteJson = await db.InventoryHolds.AsNoTracking()
                        .Where(h => h.GuestBookingId == linkedBooking.Id &&
                            h.PropertyId == model.PropertyId && h.Status == InventoryHold.Consumed)
                        .OrderByDescending(h => h.CreatedAtUtc)
                        .Select(h => h.QuoteSnapshotJson).FirstOrDefaultAsync();
                    if (currentQuoteJson != acceptedQuoteJson)
                        return "The accepted booking quote changed. Refresh before check-in.";
                    if (linkedBooking.PaymentGuaranteeType == "CashfreePayNow")
                    {
                        var currentCapture = await db.ReservationPaymentCaptures.AsNoTracking()
                            .FirstOrDefaultAsync(c => c.GuestBookingId == linkedBooking.Id &&
                                c.Status == ReservationPaymentCapture.Applied);
                        var currentNetPaid = currentCapture == null ? null :
                            await ReservationRefundService.GetNetSettledAmountAsync(
                                db, currentCapture, model.PropertyId);
                        if (linkedBooking.PaymentStatus != "Paid" || currentCapture == null ||
                            currentNetPaid != bookingQuote.GrandTotal)
                            return "Online reservation payment needs Finance review before check-in.";
                    }
                }
            }

            var currentRoom = await db.Room.AsNoTracking().FirstOrDefaultAsync(r =>
                r.ID == model.RoomId && r.PropertyId == model.PropertyId && r.Status == 1);
            if (currentRoom == null || currentRoom.Occupancy < model.Adults + model.Children ||
                currentRoom.Price != room.Price || currentRoom.ExtraAdult != room.ExtraAdult ||
                currentRoom.Adult != room.Adult ||
                (bookingQuote != null && currentRoom.RoomCategoryId != bookingQuote.RoomCategoryId))
                return "The selected room changed. Refresh before check-in.";

            if (roomOp != null)
            {
                await db.Entry(roomOp).ReloadAsync();
                if (db.Entry(roomOp).State == EntityState.Detached) roomOp = null;
            }
            roomOp ??= await db.RoomOperations.FirstOrDefaultAsync(o => o.RoomId == model.RoomId);
            if (!bypassCleaningCheck &&
                !CleaningStatus.IsReadyForGuest(roomOp?.CleaningStatus ?? CleaningStatus.Uninspected))
                return "The room is no longer ready. Refresh its housekeeping status before check-in.";

            // Re-verify availability inside transaction to prevent race conditions
            var raceCheck = await availability.CheckAsync(
                model.RoomId,
                model.CheckInDate,
                model.CheckOutDate,
                excludeBookingId: bookingId);

            if (!raceCheck.IsAvailable)
                return raceCheck.Reason;

            // The saved reservation and paid add-ons determine included breakfast covers.
            if (reservation != null)
                model.BoardPlan = reservation.BoardPlan ?? BoardPlanTypes.EP;

            var includedBreakfast = bookingQuote?.Enhancements.Any(line =>
                line.Code == "BREAKFAST_PKG" && line.IsGuaranteed && line.GrandTotal > 0) == true;
            if (BoardPlanTypes.HasBreakfastIncluded(model.BoardPlan) || includedBreakfast)
            {
                model.IncludedAdultBreakfastCovers = model.Adults;
                model.IncludedChildBreakfastCovers = model.Children;
            }
            else
            {
                model.IncludedAdultBreakfastCovers = 0;
                model.IncludedChildBreakfastCovers = 0;
            }

            model.CreatedAt = DateTime.UtcNow;
            db.CheckIns.Add(model);
            await db.SaveChangesAsync();

            // Assign room housekeeping state to "Occupied"
            if (roomOp == null)
            {
                roomOp = new RoomOperation { RoomId = model.RoomId };
                db.RoomOperations.Add(roomOp);
            }
            roomOp.CleaningStatus = CleaningStatus.Occupied;
            roomOp.UpdatedAt = DateTime.UtcNow;
            roomOp.UpdatedBy = recordedBy;
            await db.SaveChangesAsync();

            // Transition linked reservation to "Checked in"
            if (bookingId.HasValue)
            {
                linkedBooking = await db.GuestBookings.FirstOrDefaultAsync(b =>
                    b.Id == bookingId.Value && b.PropertyId == model.PropertyId);
            }
            else
            {
                linkedBooking = await db.GuestBookings.FirstOrDefaultAsync(b =>
                    b.PropertyId == model.PropertyId &&
                    b.RoomId == model.RoomId &&
                    (b.Status == "Pending" || b.Status == "Confirmed") &&
                    b.CheckInDate.Date == model.CheckInDate.Date);
            }

            if (linkedBooking != null)
            {
                linkedBooking.Status = "Checked in";
                await ReservationAmendmentRequestService.SupersedePendingAsync(db,
                    linkedBooking.PropertyId, linkedBooking.Id,
                    "Guest checked in before amendment settlement.", recordedBy);
                await db.SaveChangesAsync();
                logger.LogInformation("[SharannOS Audit] Linked reservation {BookingId} transitioned to 'Checked in'.", linkedBooking.Id);
            }

            // Phase 2: Create persistent Folio ledger for stay
            var folio = new Dotnetdashboard.Domain.Finance.Folio
            {
                CheckInId = model.Id,
                BookingId = linkedBooking?.Id ?? bookingId,
                GuestName = model.GuestName,
                RoomName = room.Name,
                Status = Dotnetdashboard.Domain.Finance.FolioStatus.Open,
                OpenedAt = DateTime.UtcNow,
                CreatedBy = recordedBy,
                Currency = "INR",
                AdvancePaid = model.AdvancePaid,
                ConcurrencyToken = Guid.NewGuid().ToString("N")
            };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            // Post initial RoomCharge item
            var roomItem = new Dotnetdashboard.Domain.Finance.FolioItem
            {
                FolioId = folio.Id,
                Type = Dotnetdashboard.Domain.Finance.FolioItemType.RoomCharge,
                Description = $"Room Accommodation ({nights} night{(nights > 1 ? "s" : "")} @ {nightlyPrice:F2}/night)",
                Quantity = nights,
                UnitPrice = nightlyPrice,
                TaxAmount = roomTax.TotalTax,
                DiscountAmount = 0m,
                NetAmount = baseRoomCharge + roomTax.TotalTax,
                SourceType = "CheckIn",
                SourceId = model.Id.ToString(),
                IdempotencyKey = $"room-charge-{model.Id}",
                PostedAt = DateTime.UtcNow,
                PostedBy = recordedBy
            };
            db.FolioItems.Add(roomItem);

            if (bookingQuote != null)
            {
                foreach (var line in bookingQuote.Enhancements.Where(line => line.IsGuaranteed && line.GrandTotal > 0))
                {
                    db.FolioItems.Add(new Dotnetdashboard.Domain.Finance.FolioItem
                    {
                        FolioId = folio.Id,
                        Type = Dotnetdashboard.Domain.Finance.FolioItemType.Service,
                        Description = line.DisplayName,
                        Quantity = line.Quantity,
                        UnitPrice = line.Quantity > 0 ? line.BasePrice / line.Quantity : line.BasePrice,
                        TaxAmount = line.TaxAmount,
                        NetAmount = line.GrandTotal,
                        SourceType = "BookingEnhancement",
                        SourceId = $"{bookingId}:{line.PropertyBookingEnhancementId}",
                        IdempotencyKey = $"booking-enhancement-{bookingId}-{line.PropertyBookingEnhancementId}",
                        PostedAt = DateTime.UtcNow,
                        PostedBy = recordedBy
                    });
                }
            }

            // Post ExtraGuest charge if applicable
            if (extraGuestCharge > 0 && extraTax != null)
            {
                var extraItem = new Dotnetdashboard.Domain.Finance.FolioItem
                {
                    FolioId = folio.Id,
                    Type = Dotnetdashboard.Domain.Finance.FolioItemType.ExtraGuest,
                    Description = $"Extra Guest Charges ({extraAdults} guest{(extraAdults > 1 ? "s" : "")} x {nights} night{(nights > 1 ? "s" : "")})",
                    Quantity = extraAdults * nights,
                    UnitPrice = (decimal)(room.ExtraAdult ?? 0),
                    TaxAmount = extraTax.TotalTax,
                    DiscountAmount = 0m,
                    NetAmount = extraGuestCharge + extraTax.TotalTax,
                    SourceType = "CheckIn",
                    SourceId = model.Id.ToString(),
                    IdempotencyKey = $"extra-guest-{model.Id}",
                    PostedAt = DateTime.UtcNow,
                    PostedBy = recordedBy
                };
                db.FolioItems.Add(extraItem);
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            logger.LogInformation("[SharannOS Audit] Stay {StayId} checked in by {Actor} for Room {RoomId}. Folio {FolioId} opened. Total: {Total}, Advance: {Advance}.",
                model.Id, recordedBy, model.RoomId, folio.Id, model.TotalAmount, model.AdvancePaid);

            // Central Automation Engine event publishing (Isolated from check-in transaction outcome)
            if (automationEngine != null)
            {
                try
                {
                    await automationEngine.PublishAsync(
                        Dotnetdashboard.Domain.Automation.AutomationEventTypes.GuestCheckedIn,
                        nameof(CheckIn),
                        model.Id.ToString(),
                        new
                        {
                            GuestName = model.GuestName,
                            Email = model.Email,
                            MobileNo = model.MobileNo,
                            RoomNumber = model.RoomId.ToString(),
                            CheckInDate = model.CheckInDate.ToString("dd MMM yyyy"),
                            CheckOutDate = model.CheckOutDate.ToString("dd MMM yyyy")
                        },
                        model.PropertyId,
                        recordedBy);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to publish GuestCheckedIn event for Stay {StayId} (isolated)", model.Id);
                }
            }

            return null; // success
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            logger.LogError(ex, "[SharannOS Error] Failed to process check-in for Room {RoomId}.", model.RoomId);
            throw;
        }
    }
}
