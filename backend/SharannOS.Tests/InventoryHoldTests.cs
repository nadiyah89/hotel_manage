using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class InventoryHoldTests
{
    [Fact]
    public async Task LastRoom_IsHeldUntilExpiry_ThenAvailableAgain()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var category = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { ID = 901, PropertyId = 1, RoomCategoryId = category.Id, Name = "901", Status = 1 });
        await db.SaveChangesAsync();

        var arrival = DateTime.Today.AddDays(10);
        var availability = new RoomAvailabilityService(db);
        var holds = new InventoryHoldService(db, availability);

        var first = await holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(2), 5000m);
        Assert.NotNull(first);
        Assert.Null(await holds.TryCreateAsync(1, category.Id, arrival.AddDays(1), arrival.AddDays(3), 5000m));

        first.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        var second = await holds.TryCreateAsync(1, category.Id, arrival.AddDays(1), arrival.AddDays(3), 5000m);
        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task NewReview_ReplacesPreviousHoldWithoutConsumingAnotherRoom()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var category = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { ID = 901, PropertyId = 1, RoomCategoryId = category.Id, Name = "901", Status = 1 });
        await db.SaveChangesAsync();

        var arrival = DateTime.Today.AddDays(10);
        var holds = new InventoryHoldService(db, new RoomAvailabilityService(db));
        var first = await holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(1), 5000m);
        Assert.NotNull(first);
        var replacement = await holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(1), 5500m, first.Id);
        Assert.NotNull(replacement);
        Assert.Equal(InventoryHold.Released, first.Status);
        Assert.Equal(InventoryHold.Active, replacement.Status);
        Assert.Single(await db.InventoryHolds.Where(h => h.Status == InventoryHold.Active).ToListAsync());
    }

    [Fact]
    public async Task ExistingSqliteDatabase_GetsInventoryHoldTableWithoutRecreatingBookings()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"InventoryHolds\"");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        db.InventoryHolds.Add(new InventoryHold
        {
            PropertyId = 1, RoomCategoryId = 1,
            CheckInDate = DateTime.Today.AddDays(1), CheckOutDate = DateTime.Today.AddDays(2),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10)
        });
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.InventoryHolds.CountAsync());
    }

    [Fact]
    public async Task ExistingSqliteDatabase_GetsVerifiedWebhookInbox()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"PaymentWebhookInbox\"");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        db.PaymentWebhookInbox.Add(new PaymentWebhookInbox
        {
            Id = new string('A', 64), OrderId = "CF-ORDER-1", RawBody = "{}"
        });
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.PaymentWebhookInbox.CountAsync());
    }

    [Fact]
    public async Task ReviewRetryReturnsSameHold_AndRejectsChangedDetails()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var category = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { ID = 901, PropertyId = 1, RoomCategoryId = category.Id, Name = "901", Status = 1 });
        await db.SaveChangesAsync();

        var arrival = DateTime.Today.AddDays(10);
        var key = Guid.NewGuid().ToString("N");
        var holds = new InventoryHoldService(db, new RoomAvailabilityService(db));
        var first = await holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(1), 5000m, idempotencyKey: key);
        var retry = await holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(1), 5000m, idempotencyKey: key);

        Assert.NotNull(first);
        Assert.Equal(first.Id, retry?.Id);
        Assert.Single(await db.InventoryHolds.ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            holds.TryCreateAsync(1, category.Id, arrival, arrival.AddDays(1), 6000m, idempotencyKey: key));
        Assert.Single(await db.InventoryHolds.ToListAsync());
    }

    [Fact]
    public async Task ExpirySweepChangesOnlyDueActiveHolds_AndCanBeRetried()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        db.InventoryHolds.AddRange(
            new InventoryHold { PropertyId = 1, RoomCategoryId = 1, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1) },
            new InventoryHold { PropertyId = 1, RoomCategoryId = 1, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(1) },
            new InventoryHold { PropertyId = 1, RoomCategoryId = 1, Status = InventoryHold.Consumed,
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1) });
        await db.SaveChangesAsync();

        var holds = new InventoryHoldService(db, new RoomAvailabilityService(db));
        Assert.Equal(1, await holds.ExpireDueAsync());
        Assert.Equal(0, await holds.ExpireDueAsync());
        Assert.Equal(1, await db.InventoryHolds.AsNoTracking().CountAsync(h => h.Status == InventoryHold.Expired));
        Assert.Equal(1, await db.InventoryHolds.AsNoTracking().CountAsync(h => h.Status == InventoryHold.Active));
        Assert.Equal(1, await db.InventoryHolds.AsNoTracking().CountAsync(h => h.Status == InventoryHold.Consumed));
    }

    [Fact]
    public async Task ExistingHoldTableGainsQuoteColumnWithoutLosingHold()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"InventoryHolds\" DROP COLUMN \"QuoteSnapshotJson\"");
        await db.Database.ExecuteSqlRawAsync(@"INSERT INTO ""InventoryHolds""
            (""Id"", ""PropertyId"", ""RoomCategoryId"", ""CheckInDate"", ""CheckOutDate"",
             ""QuotedTotal"", ""Status"", ""CreatedAtUtc"", ""ExpiresAtUtc"")
            VALUES ('oldhold', 1, 1, '2030-01-01', '2030-01-02', '5000', 'Expired',
                    '2029-12-01', '2029-12-01');");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var oldHold = await db.InventoryHolds.SingleAsync(h => h.Id == "oldhold");
        Assert.Equal(string.Empty, oldHold.QuoteSnapshotJson);
        oldHold.QuoteSnapshotJson = "{}";
        await db.SaveChangesAsync();
        Assert.Equal("{}", (await db.InventoryHolds.AsNoTracking().SingleAsync(h => h.Id == "oldhold")).QuoteSnapshotJson);
    }
}
