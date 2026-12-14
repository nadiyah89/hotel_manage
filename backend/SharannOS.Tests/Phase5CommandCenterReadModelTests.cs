using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class Phase5CommandCenterReadModelTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        // Seed initial business date if not present
        if (!await db.HotelBusinessDates.AnyAsync())
        {
            db.HotelBusinessDates.Add(new HotelBusinessDate
            {
                Id = 1,
                CurrentBusinessDate = new DateTime(2026, 9, 15),
                IsOpen = true,
                OpenedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return (db, connection);
    }

    private static (CommandCenterReadService Service, ApplicationDbContext Db, SqliteConnection Conn) CreateService(ApplicationDbContext db, SqliteConnection conn)
    {
        var managerCmdSvc = new ManagerCommandCenterService(db);
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var nightAuditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);

        var service = new CommandCenterReadService(db, managerCmdSvc, configSvc, nightAuditSvc);
        return (service, db, conn);
    }

    private static ClaimsPrincipal CreateUser(string role)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, $"User_{role}"),
            new(ClaimTypes.Role, role)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static Room CreateTestRoom(int id, string name, int floor, string roomType, int price) => new()
    {
        ID = id,
        Name = name,
        Floor = floor,
        RoomType = roomType,
        Price = price,
        Occupancy = 2,
        Adult = 2,
        Children = 0,
        ExtraAdult = 0,
        BedType = "King",
        Extension = id,
        Amenity = "WiFi, Minibar",
        Status = 1
    };

    [Fact]
    public async Task ReadModel_UsesAuthoritativeHotelBusinessDate_NotSystemToday()
    {
        var (db, conn) = await CreateTestDbAsync();
        var (service, _, _) = CreateService(db, conn);

        var result = await service.GetCommandCenterModelAsync(1, "immersive", "all", CreateUser("Manager"));

        Assert.Equal(new DateTime(2026, 9, 15), result.BusinessDate);
        Assert.True(result.IsBusinessDateOpen);

        await conn.CloseAsync();
    }

    [Fact]
    public async Task ReadModel_RoleBasedFinancialVisibility_ShieldsFolioFromStaff()
    {
        var (db, conn) = await CreateTestDbAsync();
        var (service, _, _) = CreateService(db, conn);

        // Seed a room, stay, and folio
        var room = CreateTestRoom(101, "101", 1, "Royal Deluxe", 12000);
        db.Room.Add(room);

        var stay = new CheckIn
        {
            Id = 501,
            RoomId = 101,
            GuestName = "Lord Sterling",
            MobileNo = "+919876543210",
            Email = "sterling@luxury.test",
            IdentityProof = "PASSPORT-UK-12345",
            Remarks = "VIP Guest",
            Adults = 2,
            CheckInDate = new DateTime(2026, 9, 15),
            CheckOutDate = new DateTime(2026, 9, 18),
            TotalAmount = 36000,
            AdvancePaid = 10000
        };
        db.CheckIns.Add(stay);

        var folio = new Folio
        {
            Id = 8801,
            CheckInId = 501,
            GuestName = "Lord Sterling",
            RoomName = "101",
            Status = "Open",
            AdvancePaid = 10000,
            Currency = "INR"
        };
        folio.Items.Add(new FolioItem
        {
            Description = "Royal Suite Night 1",
            Quantity = 1,
            UnitPrice = 12000,
            NetAmount = 12000,
            TaxAmount = 2160
        });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // 1. Staff Request -> Folio must be null, GuestName must be masked
        var staffResult = await service.GetCommandCenterModelAsync(1, "immersive", "all", CreateUser("Staff"));
        Assert.False(staffResult.CanViewFinancials);
        Assert.False(staffResult.CanManageRooms);
        var staffRoom = staffResult.Floors.SelectMany(f => f.Rooms).FirstOrDefault(r => r.RoomId == 101);
        Assert.NotNull(staffRoom);
        Assert.Null(staffRoom.FolioBalance);
        Assert.Equal("Resident Guest", staffRoom.GuestName);

        // 2. Manager Request -> Folio must be present, GuestName visible
        var mgrResult = await service.GetCommandCenterModelAsync(1, "immersive", "all", CreateUser("Manager"));
        Assert.True(mgrResult.CanViewFinancials);
        Assert.True(mgrResult.CanManageRooms);
        var mgrRoom = mgrResult.Floors.SelectMany(f => f.Rooms).FirstOrDefault(r => r.RoomId == 101);
        Assert.NotNull(mgrRoom);
        Assert.NotNull(mgrRoom.FolioBalance);
        Assert.Equal(2000m, mgrRoom.FolioBalance); // 12000 NetAmount - 10000 AdvancePaid = 2000
        Assert.Equal("Lord Sterling", mgrRoom.GuestName);

        await conn.CloseAsync();
    }

    [Fact]
    public async Task ReadModel_UrgentQueue_PrioritizesOverdueAndCriticalItems()
    {
        var (db, conn) = await CreateTestDbAsync();
        var (service, _, _) = CreateService(db, conn);

        // Add standard request (Due in 10 mins)
        db.GuestServiceRequests.Add(new GuestServiceRequest
        {
            Id = 1,
            RoomId = 201,
            Category = "Towel Delivery",
            Description = "Extra towels requested",
            Priority = "Normal",
            Status = GuestRequestStatus.New,
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            DueAt = DateTime.UtcNow.AddMinutes(10) // Alert threshold < 15 mins
        });

        // Add overdue SLA request
        db.GuestServiceRequests.Add(new GuestServiceRequest
        {
            Id = 2,
            RoomId = 202,
            Category = "AC Repair",
            Description = "AC malfunctioning",
            Priority = "Urgent",
            Status = GuestRequestStatus.Escalated,
            CreatedAt = DateTime.UtcNow.AddHours(-1),
            DueAt = DateTime.UtcNow.AddMinutes(-10) // OVERDUE
        });

        // Add room and out of order maintenance operation
        db.Room.Add(CreateTestRoom(203, "203", 2, "Deluxe", 8000));
        db.RoomOperations.Add(new RoomOperation
        {
            RoomId = 203,
            CleaningStatus = CleaningStatus.Maintenance,
            UpdatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var result = await service.GetCommandCenterModelAsync(1, "quickops", "all", CreateUser("Manager"));

        Assert.NotEmpty(result.UrgentActions);
        var firstAction = result.UrgentActions.First();
        Assert.Equal("Critical", firstAction.Severity);

        // Verify overdue item is flagged
        var overdueItem = result.UrgentActions.FirstOrDefault(a => a.EntityId == 2);
        Assert.NotNull(overdueItem);
        Assert.True(overdueItem.IsOverdue);
        Assert.Equal("Critical", overdueItem.Severity);

        await conn.CloseAsync();
    }

    [Fact]
    public async Task ReadModel_EmptyState_GracefullyHandledWithoutExceptions()
    {
        var (db, conn) = await CreateTestDbAsync();
        var (service, _, _) = CreateService(db, conn);

        var result = await service.GetCommandCenterModelAsync(1, "immersive", "all", CreateUser("Manager"));

        Assert.NotNull(result);
        Assert.Empty(result.Floors);
        Assert.Empty(result.UrgentActions);
        Assert.Equal(0, result.Telemetry.TotalRooms);
        Assert.Equal(0m, result.Telemetry.OccupancyPercent);

        await conn.CloseAsync();
    }

    [Fact]
    public async Task OmniSearch_ShieldsFoliosFromNonFinancialRoles()
    {
        var (db, conn) = await CreateTestDbAsync();
        var (service, _, _) = CreateService(db, conn);

        var room = CreateTestRoom(301, "301", 3, "Executive Suite", 25000);
        db.Room.Add(room);

        var stay = new CheckIn
        {
            Id = 601,
            RoomId = 301,
            GuestName = "Ambassador Gupta",
            MobileNo = "+919999988888",
            Email = "gupta@embassy.test",
            IdentityProof = "DIPLOMATIC-ID-99",
            Remarks = "Diplomatic protocol",
            Adults = 1,
            CheckInDate = new DateTime(2026, 9, 15),
            CheckOutDate = new DateTime(2026, 9, 20)
        };
        db.CheckIns.Add(stay);

        var folio = new Folio
        {
            Id = 9901,
            CheckInId = 601,
            GuestName = "Ambassador Gupta",
            RoomName = "301",
            Status = "Open",
            Currency = "INR"
        };
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // 1. Staff search for "Gupta"
        var staffResults = await service.OmniSearchAsync("Gupta", 1, CreateUser("Staff"));
        Assert.DoesNotContain(staffResults, r => r.Category == "Folio");
        Assert.Contains(staffResults, r => r.Category == "Guest" && r.Title == "Ambassador Gupta");

        // 2. Manager search for "Gupta"
        var mgrResults = await service.OmniSearchAsync("Gupta", 1, CreateUser("Manager"));
        Assert.Contains(mgrResults, r => r.Category == "Folio");
        Assert.Contains(mgrResults, r => r.Category == "Guest");

        await conn.CloseAsync();
    }
}
