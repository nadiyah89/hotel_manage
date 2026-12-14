using System.Security.Claims;
using System.Text.Json;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Realtime;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public class DepartmentNotificationTests
{
    [Fact]
    public async Task BellCountsAllUnreadAndReadActionsCannotTouchOtherDepartmentsOrHotels()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection().AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(connection));
        services.AddIdentityCore<ApplicationUsers>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
        await using var provider = services.BuildServiceProvider();
        var db = provider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        var own = Enumerable.Range(0, 20).Select(i => new StaffNotification { PropertyId = 1, Department = "frontdesk", EventId = Guid.NewGuid().ToString(), Title = "Arrival", CreatedAtUtc = DateTime.UtcNow.AddMinutes(-i) }).ToList();
        var finance = new StaffNotification { PropertyId = 1, Department = "accounts", EventId = Guid.NewGuid().ToString(), Title = "Finance" };
        var foreign = new StaffNotification { PropertyId = 2, Department = "frontdesk", EventId = Guid.NewGuid().ToString(), Title = "Other hotel" };
        db.StaffNotifications.AddRange(own);
        db.StaffNotifications.AddRange(finance, foreign);
        await db.SaveChangesAsync();
        var controller = new NotificationsController(db, new Scope(), provider.GetRequiredService<UserManager<ApplicationUsers>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "FrontDesk"), new Claim(ClaimTypes.NameIdentifier, "staff") }, "test")) } }
        };
        var recent = Assert.IsType<JsonResult>(await controller.Recent());
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(recent.Value));
        Assert.Equal(15, json.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(20, json.RootElement.GetProperty("unreadCount").GetInt32());
        Assert.IsType<NotFoundResult>(await controller.MarkRead(finance.Id));
        Assert.IsType<NotFoundResult>(await controller.MarkRead(foreign.Id));
        await controller.MarkAllRead();
        var readIds = await db.StaffNotificationReceipts.Select(r => r.NotificationId).ToListAsync();
        Assert.Equal(20, readIds.Count);
        Assert.DoesNotContain(finance.Id, readIds);
        Assert.DoesNotContain(foreign.Id, readIds);
    }

    private class Scope : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken token = default) => Task.FromResult(new TenantPropertyContext(1, 1, "Hotel tenant", "Hotel", false, new[] { 1 }));
        public Task<bool> CanAccessPropertyAsync(int id, CancellationToken token = default) => Task.FromResult(id == 1);
        public Task<bool> CanAccessTenantAsync(int id, CancellationToken token = default) => Task.FromResult(id == 1);
        public Task SelectPropertyAsync(int id, CancellationToken token = default) => Task.CompletedTask;
    }
}
