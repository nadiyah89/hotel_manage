using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class OwnerPortfolioTests
{
    [Fact]
    public async Task Portfolio_AggregatesOwnHotels_WithoutForeignOrVoidedAmounts()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var tenant = new Tenant { TenantCode = "GROUP-A", Name = "Group A" };
        var foreignTenant = new Tenant { TenantCode = "GROUP-B", Name = "Group B" };
        db.Tenants.AddRange(tenant, foreignTenant);
        await db.SaveChangesAsync();

        var hotelA = new HotelProperty { TenantId = tenant.Id, PropertyCode = "A", Name = "Hotel A" };
        var hotelB = new HotelProperty { TenantId = tenant.Id, PropertyCode = "B", Name = "Hotel B" };
        var foreignHotel = new HotelProperty { TenantId = foreignTenant.Id, PropertyCode = "F", Name = "Foreign Hotel" };
        db.HotelProperties.AddRange(hotelA, hotelB, foreignHotel);
        await db.SaveChangesAsync();

        var rooms = new[]
        {
            new Room { PropertyId = hotelA.Id, Name = "A1" },
            new Room { PropertyId = hotelA.Id, Name = "A2" },
            new Room { PropertyId = hotelB.Id, Name = "B1" },
            new Room { PropertyId = foreignHotel.Id, Name = "F1" }
        };
        db.Room.AddRange(rooms);
        await db.SaveChangesAsync();

        var stays = new[]
        {
            new CheckIn { PropertyId = hotelA.Id, RoomId = rooms[0].ID, GuestName = "A Guest" },
            new CheckIn { PropertyId = hotelB.Id, RoomId = rooms[2].ID, GuestName = "B Guest" },
            new CheckIn { PropertyId = foreignHotel.Id, RoomId = rooms[3].ID, GuestName = "Foreign Guest" }
        };
        db.CheckIns.AddRange(stays);
        await db.SaveChangesAsync();

        var folios = stays.Select(s => new Folio { CheckInId = s.Id, GuestName = s.GuestName }).ToArray();
        db.Folios.AddRange(folios);
        await db.SaveChangesAsync();

        var day = new DateTime(2026, 9, 17);
        db.FolioItems.AddRange(
            new FolioItem { FolioId = folios[0].Id, Type = FolioItemType.RoomCharge, NetAmount = 1000, Quantity = 1, PostedAt = day },
            new FolioItem { FolioId = folios[0].Id, Type = FolioItemType.Food, NetAmount = 200, PostedAt = day },
            new FolioItem { FolioId = folios[0].Id, Type = FolioItemType.RoomCharge, NetAmount = 75, PostedAt = day.AddDays(-1) },
            new FolioItem { FolioId = folios[0].Id, Type = FolioItemType.RoomCharge, NetAmount = 8000, IsVoided = true, PostedAt = day },
            new FolioItem { FolioId = folios[1].Id, Type = FolioItemType.RoomCharge, NetAmount = 500, Quantity = 1, PostedAt = day },
            new FolioItem { FolioId = folios[2].Id, Type = FolioItemType.RoomCharge, NetAmount = 9999, PostedAt = day });
        db.StayPayments.AddRange(
            new StayPayment { CheckInId = stays[0].Id, Amount = 600, Status = PaymentStatus.Settled, SettledAt = day },
            new StayPayment { CheckInId = stays[1].Id, Amount = 500, Status = PaymentStatus.Settled, SettledAt = day },
            new StayPayment { CheckInId = stays[1].Id, Amount = -100, Status = PaymentStatus.Refunded, SettledAt = day },
            new StayPayment { CheckInId = stays[1].Id, Amount = 4000, Status = PaymentStatus.Pending, SettledAt = day },
            new StayPayment { CheckInId = stays[2].Id, Amount = 9999, Status = PaymentStatus.Settled, SettledAt = day });
        db.HousekeepingTasks.AddRange(
            new HousekeepingTask { RoomId = rooms[0].ID, TaskType = HousekeepingTaskType.Maintenance, Status = HousekeepingTaskStatus.Pending, Notes = "Repair air conditioning" },
            new HousekeepingTask { RoomId = rooms[2].ID, TaskType = HousekeepingTaskType.CheckOutCleaning, Status = HousekeepingTaskStatus.Completed, CompletedAt = day, Notes = "Cleaned" },
            new HousekeepingTask { RoomId = rooms[3].ID, TaskType = HousekeepingTaskType.Maintenance, Status = HousekeepingTaskStatus.Pending, Notes = "Foreign request" });
        db.RoomOperations.Add(new RoomOperation { RoomId = rooms[2].ID, CleaningStatus = CleaningStatus.Inspected });
        await db.SaveChangesAsync();

        var result = await new OwnerPortfolioService(db).GetAsync(tenant.Id, day, "today");

        Assert.Equal("Group A", result.TenantName);
        Assert.Equal(2, result.Properties.Count);
        Assert.Equal(3, result.TotalRooms);
        Assert.Equal(2, result.OccupiedRooms);
        Assert.Equal(1700m, result.Revenue);
        Assert.Equal(1000m, result.Collected);
        Assert.Equal(750m, result.Adr);
        Assert.Equal(500m, result.RevPar);
        Assert.Equal(1200m, result.Properties.Single(p => p.PropertyId == hotelA.Id).Revenue);
        Assert.Equal(500m, result.Properties.Single(p => p.PropertyId == hotelB.Id).Revenue);
        Assert.Single(result.PendingMaintenance);
        Assert.Equal(hotelA.Id, result.PendingMaintenance[0].PropertyId);
        Assert.Single(result.PendingInspections);
        Assert.Equal(hotelB.Id, result.PendingInspections[0].PropertyId);

        var yesterday = await new OwnerPortfolioService(db).GetAsync(tenant.Id, day, "yesterday");
        Assert.Equal(day.AddDays(-1), yesterday.BusinessDate);
        Assert.Equal(75m, yesterday.Revenue);
    }

    [Fact]
    public void CsvExport_UsesInvariantNumbers_AndEscapesSpreadsheetFormulas()
    {
        var report = new OwnerPortfolioViewModel
        {
            TenantName = "=unsafe group",
            BusinessDate = new DateTime(2026, 12, 4),
            Period = "today",
            Properties = [new OwnerPortfolioProperty
            {
                Code = "H-1", Name = "+unsafe hotel", TotalRooms = 2, OccupiedRooms = 1,
                Revenue = 1234.5m, RoomRevenue = 1200m, Collected = -50m,
                RoomNights = 1, AvailableRoomNights = 2
            }]
        };

        var csv = System.Text.Encoding.UTF8.GetString(OwnerPortfolioCsvExporter.Create(report));
        Assert.Contains("\"'=unsafe group\"", csv);
        Assert.Contains("\"'+unsafe hotel\"", csv);
        Assert.Contains("\"1234.5\"", csv);
        Assert.Contains("\"-50\"", csv);
        Assert.DoesNotContain("\"'-50\"", csv);
    }
}
