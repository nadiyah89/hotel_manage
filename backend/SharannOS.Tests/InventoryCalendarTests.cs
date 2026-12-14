using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Inventory;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class InventoryCalendarTests
{
    [Fact]
    public async Task CalendarCountsEachSourceOnItsOwnNight_WithoutDoubleCountingCheckIn()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var category = new RoomCategory { PropertyId = 1, CategoryName = "Garden", ShortCode = "GDN" };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        for (var id = 801; id <= 804; id++)
            db.Room.Add(new Room { ID = id, PropertyId = 1, RoomCategoryId = category.Id, Name = id.ToString(), Status = 1 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 804, CleaningStatus = CleaningStatus.OutOfService });

        var start = DateTime.UtcNow.Date.AddDays(10);
        db.CheckIns.Add(new CheckIn { RoomId = 801, PropertyId = 1, GuestName = "In house", MobileNo = "1",
            Email = "stay@example.test", IdentityProof = "Test", Adults = 1,
            CheckInDate = start, CheckOutDate = start.AddDays(1) });
        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, RoomId = 801,
                GuestName = "Checked in", MobileNo = "1", Status = BookingStatus.CheckedIn,
                CheckInDate = start, CheckOutDate = start.AddDays(1) },
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id,
                GuestName = "Reserved", MobileNo = "2", Status = BookingStatus.Confirmed,
                CheckInDate = start, CheckOutDate = start.AddDays(1) });
        db.InventoryHolds.Add(new InventoryHold { PropertyId = 1, RoomCategoryId = category.Id,
            CheckInDate = start.AddDays(1), CheckOutDate = start.AddDays(2),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(5) });
        db.EventRoomBlocks.Add(new EventRoomBlock { PropertyId = 1, RoomCategoryId = category.Id,
            GroupName = "Group", BlockedRoomsCount = 1, StartDate = start.AddDays(2),
            EndDate = start.AddDays(3), CutoffDate = start.AddDays(2) });
        var task = new HousekeepingTask { RoomId = 803, RoomName = "803", TaskType = HousekeepingTaskType.Maintenance,
            Status = HousekeepingTaskStatus.Approved, Notes = "Repair" };
        db.HousekeepingTasks.Add(task);
        await db.SaveChangesAsync();
        db.MaintenanceRoomBlocks.Add(new MaintenanceRoomBlock { HousekeepingTaskId = task.Id, PropertyId = 1,
            RoomId = 803, StartDate = start.AddDays(3), EndDate = start.AddDays(4),
            ApprovedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        var days = await availability.GetCategoryInventoryDaysAsync(category.Id, 1, start, 5);
        Assert.Equal(5, days.Count);
        Assert.All(days, day => { Assert.Equal(4, day.PhysicalRooms); Assert.Equal(1, day.OutOfServiceRooms); });
        Assert.Equal((1, 1, 0, 0, 0, 1),
            (days[0].ActiveStays, days[0].Reservations, days[0].Holds, days[0].EventBlocks,
                days[0].MaintenanceBlocks, days[0].AvailableRooms));
        Assert.Equal(1, days[1].Holds);
        Assert.Equal(1, days[2].EventBlocks);
        Assert.Equal(1, days[3].MaintenanceBlocks);
        Assert.Equal(1, days[4].MaintenanceBlocks);
        Assert.Equal(2, days[4].AvailableRooms);

        var search = await availability.CheckCategoryAvailabilityAsync(category.Id, 1, start, start.AddDays(5));
        Assert.Equal(days.Min(d => d.AvailableRooms), search.AvailableRoomsCount);

        var hold = await db.InventoryHolds.SingleAsync();
        hold.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        var maintenanceBlock = await db.MaintenanceRoomBlocks.SingleAsync();
        maintenanceBlock.ReleasedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var updated = await availability.GetCategoryInventoryDaysAsync(category.Id, 1, start, 5);
        Assert.Equal(0, updated[1].Holds);
        Assert.Equal(0, updated[3].MaintenanceBlocks);
        Assert.Equal(3, updated[4].AvailableRooms);

        var reconciliation = new InventoryReconciliationService(db, availability);
        var page = Assert.IsType<ViewResult>(await new InventoryCalendarController(db, availability, reconciliation)
            .Index(category.Id, start, 5));
        Assert.Equal(5, Assert.IsType<InventoryCalendarViewModel>(page.Model).Days.Count);

        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, GuestName = "Extra A",
                MobileNo = "3", Status = BookingStatus.Confirmed, CheckInDate = start, CheckOutDate = start.AddDays(1) },
            new GuestBooking { PropertyId = 1, RoomCategoryId = category.Id, GuestName = "Extra B",
                MobileNo = "4", Status = BookingStatus.Confirmed, CheckInDate = start, CheckOutDate = start.AddDays(1) });
        await db.SaveChangesAsync();

        var scan = await reconciliation.ScanAsync(1, start, 5);
        var shortage = Assert.Single(scan.Shortages);
        Assert.Equal(start, shortage.Day.Date);
        Assert.Equal(1, shortage.MissingRooms);
        var scanPage = Assert.IsType<ViewResult>(await new InventoryCalendarController(db, availability, reconciliation)
            .Index(category.Id, start, 5, scan: true));
        Assert.Single(Assert.IsType<InventoryCalendarViewModel>(scanPage.Model).Reconciliation!.Shortages);
    }

    [Fact]
    public async Task CalendarRejectsOtherPropertyCategoryAndExcessiveRange()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.RoomCategories.Add(new RoomCategory { Id = 90, PropertyId = 2, CategoryName = "Private", ShortCode = "PRI" });
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        Assert.Empty(await availability.GetCategoryInventoryDaysAsync(90, 1, DateTime.UtcNow.Date, 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            availability.GetCategoryInventoryDaysAsync(90, 1, DateTime.UtcNow.Date, 32));
        var controller = new InventoryCalendarController(db, availability,
            new InventoryReconciliationService(db, availability));
        Assert.IsType<NotFoundResult>(await controller.Index(90));
        var scan = await new InventoryReconciliationService(db, availability)
            .ScanAsync(1, DateTime.UtcNow.Date, 1);
        Assert.Equal(0, scan.CategoriesChecked);
        Assert.Empty(scan.Shortages);
    }

    [Fact]
    public async Task ReconciliationFindsCommitmentInCategoryWithNoActiveRooms()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.RoomCategories.Add(new RoomCategory { Id = 91, PropertyId = 1, CategoryName = "Closed Wing", ShortCode = "CLW" });
        var night = DateTime.UtcNow.Date.AddDays(4);
        db.GuestBookings.Add(new GuestBooking { PropertyId = 1, RoomCategoryId = 91,
            GuestName = "Existing", MobileNo = "1", Status = BookingStatus.Confirmed,
            CheckInDate = night, CheckOutDate = night.AddDays(1) });
        await db.SaveChangesAsync();

        var availability = new RoomAvailabilityService(db);
        var scan = await new InventoryReconciliationService(db, availability).ScanAsync(1, night, 1);
        var issue = Assert.Single(scan.Shortages);
        Assert.Equal(1, issue.MissingRooms);
        Assert.Equal(0, issue.Day.PhysicalRooms);
    }
}
