using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class BookingPaymentModeTests
{
    [Theory]
    [InlineData("CashfreePayNow")]
    [InlineData("OnlinePrepayment")]
    [InlineData("UnexpectedMode")]
    public async Task CreateBooking_RejectsPaymentModesWithoutReservationSettlement(string paymentMode)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var controller = new BookingController(
            db,
            new RoomAvailabilityService(db),
            new PropertyBookingEnhancementService(db, new PropertyConfigurationService(db)),
            new BookingHandoffService(db, new OperationalAttentionService(db)),
            new TaxService());

        var response = await controller.CreateBooking(paymentMode);

        Assert.IsType<BadRequestObjectResult>(response);
        Assert.Empty(await db.GuestBookings.ToListAsync());
    }
}
