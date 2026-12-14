using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class CategoryAvailabilityNightTests
{
    [Fact]
    public async Task BookingsOnDifferentNights_DoNotConsumeTwoUnitsAtOnce()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var category = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.AddRange(
            new Room { ID = 901, PropertyId = 1, RoomCategoryId = category.Id, Name = "901", Status = 1 },
            new Room { ID = 902, PropertyId = 1, RoomCategoryId = category.Id, Name = "902", Status = 1 });

        var arrival = DateTime.Today.AddDays(10);
        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, GuestName = "First", MobileNo = "1",
                CheckInDate = arrival, CheckOutDate = arrival.AddDays(1), Status = BookingStatus.Confirmed },
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, GuestName = "Second", MobileNo = "2",
                CheckInDate = arrival.AddDays(1), CheckOutDate = arrival.AddDays(2), Status = BookingStatus.Confirmed });
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        var result = await availability.CheckCategoryAvailabilityAsync(category.Id, 1, arrival, arrival.AddDays(2));

        Assert.True(result.IsAvailable);
        Assert.Equal(2, result.TotalRoomsCount);
        Assert.Equal(1, result.OccupiedOrReservedCount);
        Assert.Equal(1, result.AvailableRoomsCount);

        db.GuestBookings.Add(new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, GuestName = "Third", MobileNo = "3",
            CheckInDate = arrival.AddDays(1), CheckOutDate = arrival.AddDays(2), Status = BookingStatus.Confirmed });
        await db.SaveChangesAsync();

        var soldOut = await availability.CheckCategoryAvailabilityAsync(category.Id, 1, arrival, arrival.AddDays(2));
        Assert.False(soldOut.IsAvailable);
        Assert.Equal(2, soldOut.OccupiedOrReservedCount);
    }
}
