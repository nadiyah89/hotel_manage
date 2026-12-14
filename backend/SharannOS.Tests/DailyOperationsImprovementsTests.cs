using System.Security.Claims;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace SharannOS.Tests;

public class DailyOperationsImprovementsTests
{
    [Fact]
    public async Task FrontDeskDefaultsUseOpenHotelDateAndIgnoreAnotherHotelsDate()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var businessDate = DateTime.Today.AddDays(-12);
        db.HotelBusinessDates.AddRange(new HotelBusinessDate { PropertyId = 1, CurrentBusinessDate = businessDate, IsOpen = true },
            new HotelBusinessDate { PropertyId = 2, CurrentBusinessDate = DateTime.Today.AddDays(7), IsOpen = true });
        await db.SaveChangesAsync();
        var controller = new RoomServiceController(db, null!, null!, null!, null!, null!, null!);
        var view = Assert.IsType<ViewResult>(await controller.CheckIn());
        var form = Assert.IsType<CheckIn>(view.Model);
        Assert.Equal(businessDate, form.CheckInDate);
        Assert.Equal(businessDate.AddDays(1), form.CheckOutDate);
        Assert.Equal(businessDate, (DateTime)controller.ViewBag.BusinessDate);
    }

    [Theory]
    [InlineData("Cancelled", false)]
    [InlineData("Completed", false)]
    [InlineData("New", true)]
    [InlineData("InProgress", true)]
    public void SlaOverdueOnlyAppliesToActiveRequests(string status, bool overdue)
    {
        var now = DateTime.UtcNow;
        var request = new GuestServiceRequest { Status = status, DueAt = now.AddMinutes(-10) };
        Assert.Equal(overdue, GuestRequestService.IsOverdue(request, now));
        if (!overdue) Assert.Equal(0, GuestRequestService.GetMinutesRemaining(request, now));
    }

    [Theory]
    [InlineData("DailyCleaning", "Pending", "Completed", typeof(BadRequestObjectResult))]
    [InlineData("Turndown", "Pending", "Unknown", typeof(BadRequestObjectResult))]
    [InlineData("Turndown", "Completed", "DND", typeof(ConflictObjectResult))]
    public async Task TurndownCannotModifyAnotherTaskTypeOrReopenClosedWork(string type, string initial, string target, Type expected)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var room = new Room { PropertyId = 1, Name = "101", RoomType = "Standard" };
        db.Room.Add(room);
        await db.SaveChangesAsync();
        var task = new HousekeepingTask { RoomId = room.ID, TaskType = type, Status = initial };
        db.HousekeepingTasks.Add(task);
        await db.SaveChangesAsync();
        var controller = new HousekeepingController(db, null!, null!, NullLogger<HousekeepingController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Housekeeping") }, "test")) } }
        };
        var result = await controller.UpdateTurndown(task.Id, target, null);
        Assert.IsType(expected, result);
        await db.Entry(task).ReloadAsync();
        Assert.Equal(initial, task.Status);
    }
}
