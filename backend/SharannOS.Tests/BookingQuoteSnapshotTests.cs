using System.Text.Json;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Booking;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class BookingQuoteSnapshotTests
{
    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task ConfirmationUsesReviewedPriceAndEnhancementAfterCatalogEdit()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var tenant = new Tenant { TenantCode = "TEST", Name = "Test group" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "P1", Name = "Test Hotel" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var category = new RoomCategory { PropertyId = property.Id, CategoryName = "Deluxe", ShortCode = "DLX", BasePrice = 5000m };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { ID = 901, PropertyId = property.Id, RoomCategoryId = category.Id, Name = "901", Status = 1 });
        var enhancement = new PropertyBookingEnhancement
        {
            PropertyId = property.Id, TenantId = tenant.Id, Code = "BREAKFAST",
            DisplayName = "Breakfast", Price = 400m, TaxRate = 0.18m,
            PricingType = BookingEnhancementPricingType.FixedPerBooking,
            OperationalHandoffType = BookingEnhancementHandoffType.None
        };
        db.PropertyBookingEnhancements.Add(enhancement);
        var hiddenEnhancement = new PropertyBookingEnhancement
        {
            PropertyId = property.Id, TenantId = tenant.Id, Code = "STAFF_ONLY",
            DisplayName = "Staff only package", Price = 300m, TaxRate = 0.18m,
            IsEnabled = true, BookingVisible = false,
            PricingType = BookingEnhancementPricingType.FixedPerBooking,
            OperationalHandoffType = BookingEnhancementHandoffType.None
        };
        db.PropertyBookingEnhancements.Add(hiddenEnhancement);
        var invalidDependency = new PropertyBookingEnhancement
        {
            PropertyId = property.Id, TenantId = tenant.Id, Code = "INVALID_DEPENDENCY",
            DisplayName = "Invalid dependency", Price = 500m, TaxRate = 0.18m,
            IsEnabled = true, BookingVisible = true, DependentFeatureFlag = "EnableSpaaModule",
            PricingType = BookingEnhancementPricingType.FixedPerBooking,
            OperationalHandoffType = BookingEnhancementHandoffType.None
        };
        db.PropertyBookingEnhancements.Add(invalidDependency);
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        var controller = new BookingController(
            db, availability,
            new PropertyBookingEnhancementService(db, new PropertyConfigurationService(db)),
            new BookingHandoffService(db, new OperationalAttentionService(db)),
            new TaxService());
        var httpContext = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new EmptyTempDataProvider());

        var arrival = DateTime.Today.AddDays(10);
        var input = new BookingGuestDetailsViewModel
        {
            ReviewKey = Guid.NewGuid().ToString("N"),
            Search = new BookingSearchViewModel
            {
                PropertyId = property.Id, CheckInDate = arrival, CheckOutDate = arrival.AddDays(1), Adults = 2
            },
            RoomCategoryId = category.Id,
            GuestName = "Test Guest", MobileNo = "9999999999", Email = "guest@example.com"
        };
        var selected = JsonSerializer.Serialize(new[]
        {
            new SelectedEnhancementItemInput { EnhancementId = enhancement.Id, Quantity = 1 },
            new SelectedEnhancementItemInput { EnhancementId = enhancement.Id, Quantity = 1 },
            new SelectedEnhancementItemInput { EnhancementId = hiddenEnhancement.Id, Quantity = 1 },
            new SelectedEnhancementItemInput { EnhancementId = invalidDependency.Id, Quantity = 1 }
        });
        Assert.IsType<BadRequestObjectResult>(await controller.Review(input,
            JsonSerializer.Serialize(new[] { new SelectedEnhancementItemInput
            {
                EnhancementId = enhancement.Id, Quantity = int.MaxValue
            } })));
        var review = Assert.IsType<ViewResult>(await controller.Review(input, selected));
        var reviewed = Assert.IsType<BookingReviewViewModel>(review.Model);
        Assert.Equal(400m, reviewed.EnhancementsSubTotal);
        Assert.Single(reviewed.ConfirmedEnhancements);

        category.BasePrice = 9000m;
        enhancement.Price = 1000m;
        enhancement.IsEnabled = false;
        await db.SaveChangesAsync();

        var response = await controller.CreateBooking("PayAtHotel");
        Assert.IsType<RedirectToActionResult>(response);
        var booking = await db.GuestBookings.Include(b => b.EnhancementSnapshots).SingleAsync();
        Assert.Equal(Dotnetdashboard.Models.ReservationSource.DirectWeb, booking.Source);
        Assert.Equal(reviewed.GrandTotal, booking.GrandTotal);
        Assert.Equal(400m, Assert.Single(booking.EnhancementSnapshots).UnitPrice);
        var hold = await db.InventoryHolds.SingleAsync();
        Assert.Equal(InventoryHold.Consumed, hold.Status);
        Assert.Equal(reviewed.CancellationTerms,
            JsonSerializer.Deserialize<BookingQuoteSnapshot>(hold.QuoteSnapshotJson)?.CancellationTerms);
        var confirmation = Assert.IsType<ViewResult>(await controller.Confirmation(booking.Id));
        Assert.Equal(reviewed.CancellationTerms,
            Assert.IsType<BookingConfirmationViewModel>(confirmation.Model).CancellationTerms);
    }

    [Fact]
    public async Task RequestOnlyEnhancementKeepsEstimateButDoesNotIncreaseBookingTotal()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var tenant = new Tenant { TenantCode = "QUOTE", Name = "Quote test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "Q1", Name = "Quote Hotel" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var category = new RoomCategory
        {
            PropertyId = property.Id, CategoryName = "Deluxe", ShortCode = "DLX", BasePrice = 5000m
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { ID = 902, PropertyId = property.Id, RoomCategoryId = category.Id, Name = "902", Status = 1 });
        var transfer = new PropertyBookingEnhancement
        {
            PropertyId = property.Id, TenantId = tenant.Id, Code = "TRANSFER_REQUEST",
            DisplayName = "Transfer request", Price = 3500m, TaxRate = 0m,
            IsGuaranteed = false, IsEnabled = true, BookingVisible = true,
            PricingType = BookingEnhancementPricingType.FixedPerBooking,
            OperationalHandoffType = BookingEnhancementHandoffType.Transport
        };
        db.PropertyBookingEnhancements.Add(transfer);
        await db.SaveChangesAsync();

        var controller = new BookingController(
            db, new RoomAvailabilityService(db),
            new PropertyBookingEnhancementService(db, new PropertyConfigurationService(db)),
            new BookingHandoffService(db, new OperationalAttentionService(db)), new TaxService());
        var context = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        controller.TempData = new TempDataDictionary(context, new EmptyTempDataProvider());
        var arrival = DateTime.Today.AddDays(10);
        var input = new BookingGuestDetailsViewModel
        {
            ReviewKey = Guid.NewGuid().ToString("N"),
            Search = new BookingSearchViewModel
            {
                PropertyId = property.Id, CheckInDate = arrival,
                CheckOutDate = arrival.AddDays(1), Adults = 2
            },
            RoomCategoryId = category.Id, GuestName = "Request Guest",
            MobileNo = "9999999999", Email = "request@example.com"
        };
        var selected = JsonSerializer.Serialize(new[]
        {
            new SelectedEnhancementItemInput { EnhancementId = transfer.Id, Quantity = 1 }
        });

        var review = Assert.IsType<BookingReviewViewModel>(
            Assert.IsType<ViewResult>(await controller.Review(input, selected)).Model);
        Assert.Empty(review.ConfirmedEnhancements);
        Assert.Single(review.RequestedEnhancements);
        Assert.Equal(0m, review.EnhancementsSubTotal);
        Assert.Equal(0m, review.EnhancementsTaxAmount);
        Assert.Equal(review.RoomSubTotal + review.RoomTaxAmount, review.GrandTotal);

        Assert.IsType<RedirectToActionResult>(await controller.CreateBooking("PayAtHotel"));
        var booking = await db.GuestBookings.Include(b => b.EnhancementSnapshots).SingleAsync();
        Assert.Equal(0m, booking.EnhancementsTotal);
        Assert.Equal(review.GrandTotal, booking.GrandTotal);
        var snapshot = Assert.Single(booking.EnhancementSnapshots);
        Assert.False(snapshot.IsGuaranteed);
        Assert.Equal(0m, snapshot.TaxRate);
        Assert.Equal(3500m, snapshot.GrandTotal);
    }
}
