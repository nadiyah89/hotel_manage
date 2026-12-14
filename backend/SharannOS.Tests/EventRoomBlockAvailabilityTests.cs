using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class EventRoomBlockAvailabilityTests
{
    [Fact]
    public async Task BlockAffectsOnlyItsPropertyAndOnlyUntilReleaseOrCutoff()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var firstCategory = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
        var secondCategory = new RoomCategory { PropertyId = 2, CategoryName = "Deluxe", ShortCode = "DLX" };
        db.RoomCategories.AddRange(firstCategory, secondCategory);
        await db.SaveChangesAsync();
        db.Room.AddRange(
            new Room { ID = 901, PropertyId = 1, RoomCategoryId = firstCategory.Id, Name = "901", Status = 1 },
            new Room { ID = 902, PropertyId = 2, RoomCategoryId = secondCategory.Id, Name = "902", Status = 1 });

        var arrival = DateTime.UtcNow.Date.AddDays(10);
        var block = new EventRoomBlock
        {
            PropertyId = 1, RoomCategoryId = firstCategory.Id,
            GroupName = "Conference", RoomType = "Deluxe", BlockedRoomsCount = 1,
            StartDate = arrival, EndDate = arrival.AddDays(2), CutoffDate = arrival.AddDays(-2)
        };
        db.EventRoomBlocks.Add(block);
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        Assert.False((await availability.CheckCategoryAvailabilityAsync(firstCategory.Id, 1, arrival, arrival.AddDays(1))).IsAvailable);
        Assert.True((await availability.CheckCategoryAvailabilityAsync(secondCategory.Id, 2, arrival, arrival.AddDays(1))).IsAvailable);
        Assert.False((await availability.CheckAsync(901, arrival, arrival.AddDays(1))).IsAvailable);
        Assert.True((await availability.CheckAsync(902, arrival, arrival.AddDays(1))).IsAvailable);

        block.IsReleased = true;
        await db.SaveChangesAsync();
        Assert.True((await availability.CheckCategoryAvailabilityAsync(firstCategory.Id, 1, arrival, arrival.AddDays(1))).IsAvailable);

        block.IsReleased = false;
        block.CutoffDate = DateTime.UtcNow.Date.AddDays(-1);
        await db.SaveChangesAsync();
        Assert.True((await availability.CheckCategoryAvailabilityAsync(firstCategory.Id, 1, arrival, arrival.AddDays(1))).IsAvailable);
    }

    [Fact]
    public async Task BlocksAndBookingsOnSeparateNightsDoNotConsumeTwoUnitsTogether()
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

        var arrival = DateTime.UtcNow.Date.AddDays(10);
        db.EventRoomBlocks.Add(new EventRoomBlock
        {
            PropertyId = 1, RoomCategoryId = category.Id,
            GroupName = "Conference", BlockedRoomsCount = 1,
            StartDate = arrival, EndDate = arrival.AddDays(1), CutoffDate = arrival.AddDays(-2)
        });
        db.GuestBookings.Add(new GuestBooking
        {
            PropertyId = 1, RoomCategoryId = category.Id, GuestName = "Guest", MobileNo = "1",
            Status = BookingStatus.Confirmed, CheckInDate = arrival.AddDays(1), CheckOutDate = arrival.AddDays(2)
        });
        await db.SaveChangesAsync();

        var result = await new RoomAvailabilityService(db).CheckCategoryAvailabilityAsync(category.Id, 1, arrival, arrival.AddDays(2));
        Assert.True(result.IsAvailable);
        Assert.Equal(1, result.AvailableRoomsCount);
    }

    [Fact]
    public async Task ExistingSqliteRoomBlocksGainScopeColumnsWithoutLosingRows()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"EventRoomBlocks\"");
        await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE ""EventRoomBlocks"" (
            ""Id"" INTEGER PRIMARY KEY, ""EventMasterAccountId"" INTEGER NULL, ""WeddingPlanId"" INTEGER NULL,
            ""GroupName"" TEXT NOT NULL, ""RoomType"" TEXT NOT NULL, ""BlockedRoomsCount"" INTEGER NOT NULL,
            ""StartDate"" TEXT NOT NULL, ""EndDate"" TEXT NOT NULL, ""AgreedNightlyRate"" TEXT NOT NULL,
            ""CutoffDate"" TEXT NOT NULL, ""IsReleased"" INTEGER NOT NULL, ""ReleasedAt"" TEXT NULL,
            ""Notes"" TEXT NOT NULL);");
        await db.Database.ExecuteSqlRawAsync(@"INSERT INTO ""EventRoomBlocks""
            (""Id"", ""GroupName"", ""RoomType"", ""BlockedRoomsCount"", ""StartDate"", ""EndDate"",
             ""AgreedNightlyRate"", ""CutoffDate"", ""IsReleased"", ""Notes"")
            VALUES (7, 'Existing group', 'Deluxe', 1, '2030-01-01', '2030-01-02', '0', '2029-12-30', 0, '');");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var oldBlock = await db.EventRoomBlocks.SingleAsync(b => b.Id == 7);
        Assert.Null(oldBlock.PropertyId);
        Assert.Null(oldBlock.RoomCategoryId);
        Assert.Equal("Existing group", oldBlock.GroupName);

        db.EventRoomBlocks.Add(new EventRoomBlock
        {
            PropertyId = 1, RoomCategoryId = 2, GroupName = "New group", RoomType = "Suite",
            BlockedRoomsCount = 1, StartDate = DateTime.UtcNow.Date.AddDays(10),
            EndDate = DateTime.UtcNow.Date.AddDays(11), CutoffDate = DateTime.UtcNow.Date.AddDays(8)
        });
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.EventRoomBlocks.CountAsync());
    }
}
