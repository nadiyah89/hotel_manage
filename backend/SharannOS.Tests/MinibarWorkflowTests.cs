using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Minibar;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class MinibarWorkflowTests
{
    [Fact]
    public async Task Posting_IsPropertyScoped_Validated_AndRetrySafe()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        db.Room.AddRange(
            new Room { ID = 101, PropertyId = 1, Name = "101", Status = 1 },
            new Room { ID = 201, PropertyId = 2, Name = "201", Status = 1 });
        db.CheckIns.AddRange(
            new CheckIn { Id = 501, PropertyId = 1, RoomId = 101, GuestName = "Guest A", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) },
            new CheckIn { Id = 601, PropertyId = 2, RoomId = 201, GuestName = "Guest B", CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1) });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var tax = new TaxService(Options.Create(new TaxOptions()));
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var config = new PropertyConfigurationService(db);
        var minibar = new MinibarService(db, posting, NullLogger<MinibarService>.Instance, config);

        var foreign = await minibar.RecordAndPostConsumptionAsync(601, 201, "201", "Water", 1, 100, 5, propertyId: 1);
        Assert.False(foreign.Success);
        var wrongRoom = await minibar.RecordAndPostConsumptionAsync(501, 201, "201", "Water", 1, 100, 5, propertyId: 1);
        Assert.False(wrongRoom.Success);
        var invalidAmount = await minibar.RecordAndPostConsumptionAsync(501, 101, "101", "Water", -1, 100, 5, propertyId: 1);
        Assert.False(invalidAmount.Success);
        Assert.Empty(await db.MinibarConsumptions.ToListAsync());

        var first = await minibar.RecordAndPostConsumptionAsync(501, 101, "ignored", "Water", 2, 100, 10,
            customIdempotencyKey: "frontdesk-501-water-1", propertyId: 1);
        Assert.True(first.Success);
        Assert.False(first.AlreadyPosted);
        Assert.Equal(210m, first.AmountCharged);

        var retry = await minibar.RecordAndPostConsumptionAsync(501, 101, "101", "Water", 2, 100, 10,
            customIdempotencyKey: "frontdesk-501-water-1", propertyId: 1);
        Assert.True(retry.Success);
        Assert.True(retry.AlreadyPosted);
        Assert.Single(await db.MinibarConsumptions.ToListAsync());
        Assert.Single(await db.FolioItems.Where(i => i.SourceType == "Minibar").ToListAsync());

        var changedPayload = await minibar.RecordAndPostConsumptionAsync(501, 101, "101", "Water", 3, 100, 10,
            customIdempotencyKey: "frontdesk-501-water-1", propertyId: 1);
        Assert.False(changedPayload.Success);

        var settings = await config.GetSettingsAsync(1);
        settings.EnableMinibar = false;
        await config.UpdateSettingsAsync(settings);
        var disabled = await minibar.RecordAndPostConsumptionAsync(501, 101, "101", "Water", 1, 100, 5, propertyId: 1);
        Assert.False(disabled.Success);
        Assert.Single(await db.MinibarConsumptions.ToListAsync());

        settings.EnableMinibar = true;
        await config.UpdateSettingsAsync(settings);
        var folio = await db.Folios.SingleAsync(f => f.CheckInId == 501);
        folio.Status = FolioStatus.Closed;
        await db.SaveChangesAsync();
        var closed = await minibar.RecordAndPostConsumptionAsync(501, 101, "101", "Juice", 1, 80, 4, propertyId: 1);
        Assert.False(closed.Success);
        Assert.Single(await db.MinibarConsumptions.ToListAsync());
    }

    [Fact]
    public void ChargeEndpoint_RequiresStaffRoleAndAntiforgeryToken()
    {
        Assert.Equal("Admin,Manager,FrontDesk", Assert.IsType<AuthorizeAttribute>(
            Attribute.GetCustomAttribute(typeof(MinibarController), typeof(AuthorizeAttribute))).Roles);
        Assert.NotNull(Attribute.GetCustomAttribute(
            typeof(MinibarController).GetMethod(nameof(MinibarController.PostCharge))!,
            typeof(ValidateAntiForgeryTokenAttribute)));
    }
}
