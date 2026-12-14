using System.Text.Json;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reservations;

public sealed record ReservationAmendmentQuote(
    int BookingId,
    string GuestName,
    decimal CurrentTotal,
    BookingQuoteSnapshot Proposed,
    decimal Difference);

public sealed class ReservationAmendmentQuoteService(
    ApplicationDbContext db,
    RoomAvailabilityService availability,
    TaxService tax)
{
    public async Task<(ReservationAmendmentQuote? Quote, string? Error)> PreviewAsync(
        int propertyId, int bookingId, DateTime checkIn, DateTime checkOut,
        int categoryId, int adults, int children)
    {
        var booking = await db.GuestBookings.AsNoTracking().FirstOrDefaultAsync(b =>
            b.Id == bookingId && b.PropertyId == propertyId);
        if (booking == null) return (null, "Reservation not found for this hotel.");
        if (booking.Status != BookingStatus.Confirmed || booking.PaymentGuaranteeType != "CashfreePayNow" ||
            booking.PaymentStatus != "Paid")
            return (null, "A price preview is available for confirmed prepaid reservations.");
        if (await db.Folios.AsNoTracking().AnyAsync(f => f.BookingId == bookingId))
            return (null, "An arrived stay must be changed through its folio.");

        var originalJson = await db.InventoryHolds.AsNoTracking()
            .Where(h => h.GuestBookingId == bookingId && h.PropertyId == propertyId &&
                h.Status == InventoryHold.Consumed && h.QuoteSnapshotJson != "")
            .OrderByDescending(h => h.CreatedAtUtc)
            .Select(h => h.QuoteSnapshotJson)
            .FirstOrDefaultAsync();
        BookingQuoteSnapshot? original;
        try { original = originalJson == null ? null : JsonSerializer.Deserialize<BookingQuoteSnapshot>(originalJson); }
        catch (JsonException) { original = null; }
        if (original == null || original.PropertyId != propertyId ||
            original.RoomCategoryId != booking.RoomCategoryId ||
            original.CheckInDate.Date != booking.CheckInDate.Date ||
            original.CheckOutDate.Date != booking.CheckOutDate.Date ||
            original.Adults != booking.Adults || original.Children != booking.Children ||
            original.GrandTotal != booking.GrandTotal || original.Currency != "INR" ||
            original.GrandTotal != original.SubTotal + original.TaxAmount ||
            original.SubTotal != original.RoomSubTotal + original.EnhancementsSubTotal ||
            original.TaxAmount != original.RoomTaxAmount + original.EnhancementsTaxAmount ||
            original.Enhancements == null || string.IsNullOrWhiteSpace(original.CancellationTerms))
            return (null, "The accepted booking quote needs Finance review before repricing.");
        if (original.EnhancementsSubTotal != original.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.BasePrice) ||
            original.EnhancementsTaxAmount != original.Enhancements.Where(line => line.IsGuaranteed).Sum(line => line.TaxAmount))
            return (null, "The accepted booking quote needs Finance review before repricing.");

        var businessDate = await db.HotelBusinessDates.AsNoTracking()
            .Where(d => d.PropertyId == propertyId)
            .Select(d => (DateTime?)d.CurrentBusinessDate)
            .FirstOrDefaultAsync() ?? DateTime.Today;
        if (checkIn.Date < businessDate.Date || checkOut.Date <= checkIn.Date)
            return (null, "Choose an arrival on or after the hotel business date and a later departure.");

        var category = await db.RoomCategories.AsNoTracking().FirstOrDefaultAsync(c =>
            c.Id == categoryId && c.PropertyId == propertyId && c.IsActive);
        if (category == null || category.BasePrice < 0)
            return (null, "Select an active room category with a valid rate for this hotel.");
        if (adults < 1 || children < 0 || adults > category.MaxAdults || children > category.MaxChildren)
            return (null, "The requested party exceeds category capacity.");

        var available = await availability.CheckCategoryAvailabilityAsync(
            categoryId, propertyId, checkIn.Date, checkOut.Date, excludeBookingId: bookingId);
        if (!available.IsAvailable) return (null, available.Reason);

        var nights = (checkOut.Date - checkIn.Date).Days;
        var guests = adults + children;
        var roomSubtotal = category.BasePrice * nights;
        var roomTax = tax.CalculateRoomTax(category.BasePrice, roomSubtotal).TotalTax;
        var lines = new List<BookingQuoteEnhancement>();
        foreach (var prior in original.Enhancements)
        {
            if (prior.Quantity is < 1 or > 10 || prior.TaxRate is < 0 or > 1 || prior.UnitPrice < 0)
                return (null, "A saved add-on needs Finance review before repricing.");
            var basePrice = prior.PricingType switch
            {
                BookingEnhancementPricingType.FixedPerBooking => prior.UnitPrice * prior.Quantity,
                BookingEnhancementPricingType.PerNight => prior.UnitPrice * nights * prior.Quantity,
                BookingEnhancementPricingType.PerGuest => prior.UnitPrice * guests * prior.Quantity,
                BookingEnhancementPricingType.PerGuestPerNight => prior.UnitPrice * guests * nights * prior.Quantity,
                BookingEnhancementPricingType.ComplimentaryOrRequest => 0m,
                _ => -1m
            };
            if (basePrice < 0) return (null, "An unsupported add-on needs Finance review before repricing.");
            var lineTax = decimal.Round(basePrice * prior.TaxRate, 2, MidpointRounding.AwayFromZero);
            lines.Add(new BookingQuoteEnhancement
            {
                PropertyBookingEnhancementId = prior.PropertyBookingEnhancementId,
                Code = prior.Code,
                DisplayName = prior.DisplayName,
                Category = prior.Category,
                PricingType = prior.PricingType,
                UnitPrice = prior.UnitPrice,
                Quantity = prior.Quantity,
                NightsCount = nights,
                GuestsCount = guests,
                BasePrice = basePrice,
                TaxRate = prior.TaxRate,
                TaxAmount = lineTax,
                GrandTotal = basePrice + lineTax,
                IsGuaranteed = prior.IsGuaranteed,
                OperationalHandoffType = prior.OperationalHandoffType,
                GuestNotes = prior.GuestNotes
            });
        }

        var enhancementSubtotal = lines.Where(line => line.IsGuaranteed).Sum(line => line.BasePrice);
        var enhancementTax = lines.Where(line => line.IsGuaranteed).Sum(line => line.TaxAmount);
        var subtotal = roomSubtotal + enhancementSubtotal;
        var totalTax = roomTax + enhancementTax;
        var proposed = new BookingQuoteSnapshot
        {
            PropertyId = propertyId,
            RoomCategoryId = categoryId,
            CategoryName = category.CategoryName,
            CheckInDate = checkIn.Date,
            CheckOutDate = checkOut.Date,
            Adults = adults,
            Children = children,
            Currency = original.Currency,
            NightlyRoomTariff = category.BasePrice,
            RoomSubTotal = roomSubtotal,
            RoomTaxAmount = roomTax,
            EnhancementsSubTotal = enhancementSubtotal,
            EnhancementsTaxAmount = enhancementTax,
            SubTotal = subtotal,
            TaxAmount = totalTax,
            GrandTotal = subtotal + totalTax,
            CancellationTerms = original.CancellationTerms,
            Enhancements = lines
        };
        return (new ReservationAmendmentQuote(booking.Id, booking.GuestName,
            booking.GrandTotal, proposed, proposed.GrandTotal - booking.GrandTotal), null);
    }
}
