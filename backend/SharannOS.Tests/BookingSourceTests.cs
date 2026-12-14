using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class BookingSourceTests
{
    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task ExistingSqliteBooking_GainsUnknownSourceWithoutLosingReservation()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.GuestBookings.Add(new GuestBooking
        {
            PropertyId = 1, GuestName = "Historical Guest", MobileNo = "9000000000",
            CheckInDate = DateTime.UtcNow.Date.AddDays(2),
            CheckOutDate = DateTime.UtcNow.Date.AddDays(3)
        });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"GuestBookings\" DROP COLUMN \"Source\"");
        db.ChangeTracker.Clear();

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var booking = await db.GuestBookings.SingleAsync();
        Assert.Equal("Historical Guest", booking.GuestName);
        Assert.Equal(ReservationSource.Unknown, booking.Source);
    }

    [Fact]
    public async Task StaffRegister_FiltersByStoredSource()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, GuestName = "Phone Guest", MobileNo = "1", Source = ReservationSource.Phone },
            new GuestBooking { PropertyId = 1, GuestName = "Web Guest", MobileNo = "2", Source = ReservationSource.DirectWeb },
            new GuestBooking { PropertyId = 2, GuestName = "Other Property", MobileNo = "3", Source = ReservationSource.Phone });
        await db.SaveChangesAsync();

        var result = await new GuestBookingsController(db, new RoomAvailabilityService(db))
            .Index(null, null, null, null, null, null, ReservationSource.Phone);
        var bookings = Assert.IsType<List<GuestBooking>>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Phone Guest", Assert.Single(bookings).GuestName);
    }

    [Fact]
    public async Task RoomRequest_OverridesPostedSourceAndProperty()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Room.Add(new Room { ID = 971, PropertyId = 2, Name = "971", Status = 1 });
        await db.SaveChangesAsync();

        using var httpClient = new HttpClient();
        var controller = new GuestController(db,
            new CashfreePaymentService(httpClient, Options.Create(new CashfreeOptions())),
            new RoomAvailabilityService(db));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new EmptyTempDataProvider());
        await controller.BookRoom(new GuestBooking
        {
            RoomId = 971, PropertyId = 1, Source = ReservationSource.DirectWeb,
            GuestName = "Room Guest", MobileNo = "9000000001",
            CheckInDate = DateTime.UtcNow.Date.AddDays(2),
            CheckOutDate = DateTime.UtcNow.Date.AddDays(3)
        });

        var booking = await db.GuestBookings.SingleAsync();
        Assert.Equal(ReservationSource.GuestRoomRequest, booking.Source);
        Assert.Equal(2, booking.PropertyId);
    }
}
