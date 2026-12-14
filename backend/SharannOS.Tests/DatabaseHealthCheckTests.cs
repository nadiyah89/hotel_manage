using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace SharannOS.Tests;

public class DatabaseHealthCheckTests
{
    [Fact]
    public async Task SqliteHealthCheck_DetectsMissingParentRecords()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var check = new DatabaseHealthCheck(db);
        var context = new HealthCheckContext();
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(context)).Status);

        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF;");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO AspNetUserRoles (UserId, RoleId) VALUES ('missing-user', 'missing-role');");
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;");

        var result = await check.CheckHealthAsync(context);
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("foreign key", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SqliteHealthCheck_DetectsMembershipWithoutUser()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Tenants (Id,TenantCode,Name,LegalName,Status,CreatedAt) VALUES (1,'T','Test','Test','Active','2026-12-04');");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO HotelProperties (Id,TenantId,PropertyCode,Name,Status,CreatedAt) VALUES (1,1,'P','Property','Active','2026-12-04');");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO UserPropertyAccesses (UserId,TenantId,PropertyId,AccessRole,IsActive,CreatedAt) VALUES ('missing',1,1,'Staff',1,'2026-12-04');");

        var result = await new DatabaseHealthCheck(db).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("Management records", result.Description);
    }
}
