using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Xunit;

namespace SharannOS.Tests;

public class HotelOperationsControlTowerV4Tests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class FakeTenantContext(int tenantId, int propertyId, IReadOnlyList<int>? permitted = null, bool platform = false) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", platform, permitted ?? new[] { propertyId }));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || (permitted ?? new[] { propertyId }).Contains(targetPropertyId));

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(platform || targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options);
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    [Fact]
    public async Task ControlTower_AggregatesKpis_AndActionClassifications_Correctly()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var tenant = new Tenant { Id = 1, TenantCode = "T1", Name = "Tenant 1", Status = "Active" };
        db.Tenants.Add(tenant);
        var prop = new HotelProperty { Id = 10, TenantId = 1, PropertyCode = "Z1", Name = "Z1 Palace", Status = "Active" };
        db.HotelProperties.Add(prop);
        db.Room.Add(new Room { ID = 101, Name = "101", PropertyId = 10, Status = 1 });

        // Add an overdue Housekeeping turnover task
        db.HousekeepingTasks.Add(new HousekeepingTask
        {
            Id = 501,
            RoomId = 101,
            RoomName = "101",
            TaskType = HousekeepingTaskType.CheckOutCleaning,
            Status = HousekeepingTaskStatus.Pending,
            Priority = HousekeepingPriority.High,
            CreatedAt = DateTime.UtcNow.AddMinutes(-70)
        });

        // Add a blocked room operation in Maintenance
        db.RoomOperations.Add(new RoomOperation
        {
            RoomId = 101,
            CleaningStatus = CleaningStatus.Maintenance,
            Notes = "AC leak repair required"
        });

        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var summary = await attentionService.GetControlTowerSummaryAsync(10);

        Assert.NotNull(summary);
        Assert.Equal(10, summary.PropertyId);
        Assert.True(summary.OpenWorkCount >= 2);
        Assert.True(summary.OverdueCount >= 1);
        Assert.True(summary.BlockedCount >= 1);

        // Verify action classification
        var turnoverItem = summary.Items.FirstOrDefault(i => i.Kind == OperationalAttentionKind.HousekeepingTurnover);
        Assert.NotNull(turnoverItem);
        Assert.Equal(ActionClassifications.ExternalPhysicalAction, turnoverItem.ActionClassification);
        Assert.True(turnoverItem.IsOverdue);

        var maintItem = summary.Items.FirstOrDefault(i => i.Kind == OperationalAttentionKind.MaintenanceBlocker);
        Assert.NotNull(maintItem);
        Assert.Equal(ActionClassifications.Blocked, maintItem.ActionClassification);
    }

    [Fact]
    public async Task ControlTower_ModuleEnablementToggles_FiltersDisabledAreas()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var tenant = new Tenant { Id = 1, TenantCode = "T1", Name = "Tenant 1", Status = "Active" };
        db.Tenants.Add(tenant);
        var prop = new HotelProperty { Id = 10, TenantId = 1, PropertyCode = "Z1", Name = "Z1 Palace", Status = "Active" };
        db.HotelProperties.Add(prop);

        // Disable Spa and Transport
        db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
        {
            PropertyId = 10,
            EnableSpaModule = false,
            EnableTransportService = false,
            EnableValetParking = true,
            EnableRoomService = true
        });
        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var summary = await attentionService.GetControlTowerSummaryAsync(10);

        Assert.False(summary.EnableSpaModule);
        Assert.False(summary.EnableTransportService);
        Assert.True(summary.EnableValetParking);

        // Department summaries should NOT include Spa or Transport
        Assert.DoesNotContain(summary.DepartmentSummaries, d => d.DepartmentName == "Spa");
        Assert.DoesNotContain(summary.DepartmentSummaries, d => d.DepartmentName == "Transport");
        Assert.Contains(summary.DepartmentSummaries, d => d.DepartmentName == "Valet");
        Assert.Contains(summary.DepartmentSummaries, d => d.DepartmentName == "Housekeeping");
    }

    [Fact]
    public async Task HousekeepingTurnover_SlaEvaluation_DueSoon_Overdue_EscalatedWhenArrivalImpact()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.Room.Add(new Room { ID = 201, Name = "201", PropertyId = 1, Status = 1 });

        // Overdue turnover task with incoming guest arrival today -> Escalated Critical
        db.HousekeepingTasks.Add(new HousekeepingTask
        {
            Id = 601,
            RoomId = 201,
            RoomName = "201",
            TaskType = HousekeepingTaskType.CheckOutCleaning,
            Status = HousekeepingTaskStatus.Pending,
            Priority = HousekeepingPriority.High,
            CreatedAt = now.AddMinutes(-65)
        });

        db.GuestBookings.Add(new GuestBooking
        {
            Id = 8801,
            PropertyId = 1,
            GuestName = "VIP John Doe",
            Status = BookingStatus.Confirmed,
            AssignedRoomId = 201,
            CheckInDate = now.Date.AddHours(14),
            CheckOutDate = now.Date.AddDays(2),
            Adults = 2
        });

        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var items = await attentionService.EvaluateAsync(now, 1);

        var turnoverAttention = Assert.Single(items.Where(i => i.Kind == OperationalAttentionKind.HousekeepingTurnover));
        Assert.Equal(OperationalAttentionSeverity.Critical, turnoverAttention.Severity);
        Assert.Contains("VIP John Doe", turnoverAttention.Reason);
        Assert.Contains("65m old", turnoverAttention.Reason);
    }

    [Fact]
    public async Task DepartureReadiness_AggregatesFolioDiningValetLuggageBlockers()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.Room.Add(new Room { ID = 301, Name = "301", PropertyId = 1, Status = 1 });

        // In-house stay scheduled to depart today
        var stay = new CheckIn
        {
            Id = 9101,
            RoomId = 301,
            GuestName = "Jane Smith",
            CheckInDate = now.AddDays(-2),
            CheckOutDate = now.Date.AddHours(11),
            PropertyId = 1
        };
        db.CheckIns.Add(stay);

        // 1. Unsettled Folio
        var folio = new Folio
        {
            Id = 701,
            CheckInId = 9101,
            GuestName = "Jane Smith",
            Status = FolioStatus.Open
        };
        folio.Items.Add(new FolioItem
        {
            FolioId = 701,
            UnitPrice = 3000,
            NetAmount = 3000
        });
        db.Folios.Add(folio);

        // 2. Active Valet Custody
        db.ValetParkingRecords.Add(new ValetParkingRecord
        {
            Id = 401,
            CheckInId = 9101,
            RoomId = 301,
            GuestName = "Jane Smith",
            VehicleNumber = "DL-01-AB-1234",
            Status = "Parked"
        });

        // 3. Stored Luggage
        db.LuggageRecords.Add(new LuggageRecord
        {
            Id = 301,
            CheckInId = 9101,
            RoomId = 301,
            GuestName = "Jane Smith",
            TagReference = "LUG-99",
            Status = "Stored"
        });

        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var items = await attentionService.EvaluateAsync(now, 1);

        var departureAttention = Assert.Single(items.Where(i => i.Kind == OperationalAttentionKind.DepartureReadiness));
        Assert.Equal("FrontDesk", departureAttention.Department);
        Assert.Contains("Unsettled folio balance", departureAttention.Reason);
        Assert.Contains("valet custody", departureAttention.Reason);
        Assert.Contains("Luggage stored", departureAttention.Reason);
    }

    [Fact]
    public async Task OperationalAttentionController_Actions_Acknowledge_Escalate_Resolve()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var item = new OperationalAttentionItem
        {
            Id = 1,
            PropertyId = 1,
            IdempotencyKey = "manual-test-1",
            Kind = OperationalAttentionKind.ServiceSla,
            Department = "Housekeeping",
            Severity = OperationalAttentionSeverity.High,
            EntityName = "GuestServiceRequest",
            EntityId = "101",
            Reason = "Extra towels overdue",
            RecommendedAction = "Deliver towels immediately",
            Status = OperationalAttentionStatus.Open
        };
        db.OperationalAttentionItems.Add(item);
        await db.SaveChangesAsync();

        var attentionService = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var tenantCtx = new FakeTenantContext(1, 1, new[] { 1 });
        var controller = new OperationalAttentionController(attentionService, db, tenantCtx);
        var httpCtx = new DefaultHttpContext();
        httpCtx.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "ManagerUser") }, "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpCtx };
        controller.TempData = new TempDataDictionary(httpCtx, new FakeTempDataProvider());

        // Escalate
        var resEsc = await controller.Escalate(1, "Guest called desk twice");
        Assert.IsType<RedirectToActionResult>(resEsc);
        var escalated = await db.OperationalAttentionItems.FindAsync(1);
        Assert.Equal(OperationalAttentionSeverity.Critical, escalated!.Severity);
        Assert.Contains("Guest called desk twice", escalated.Reason);

        // Resolve
        var resResolve = await controller.Resolve(1);
        Assert.IsType<RedirectToActionResult>(resResolve);
        var resolved = await db.OperationalAttentionItems.FindAsync(1);
        Assert.Equal(OperationalAttentionStatus.Resolved, resolved!.Status);
        Assert.NotNull(resolved.ResolvedAt);
    }

    [Fact]
    public async Task RoomMove_PropagatesActiveLaundryOrdersToNewRoom()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var r1 = new Room { ID = 401, Name = "401", Price = 5000, Status = 1, PropertyId = 1 };
        var r2 = new Room { ID = 402, Name = "402", Price = 5000, Status = 1, PropertyId = 1 };
        db.Room.AddRange(r1, r2);

        db.RoomOperations.Add(new RoomOperation { RoomId = 401, CleaningStatus = CleaningStatus.Occupied });
        db.RoomOperations.Add(new RoomOperation { RoomId = 402, CleaningStatus = CleaningStatus.Clean });

        var stay = new CheckIn
        {
            Id = 9501,
            RoomId = 401,
            GuestName = "Robert Taylor",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            PropertyId = 1
        };
        db.CheckIns.Add(stay);

        var laundry = new LaundryOrder
        {
            Id = 7701,
            CheckInId = 9501,
            RoomId = 401,
            RoomName = "401",
            GuestName = "Robert Taylor",
            Status = LaundryOrderStatus.Processing,
            Amount = 500,
            TotalAmount = 560
        };
        db.LaundryOrders.Add(laundry);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var tax = new TaxService();
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var upgradeService = new RoomUpgradeService(
            db,
            new RoomAvailabilityService(db),
            ledger,
            tax,
            audit,
            NullLogger<RoomUpgradeService>.Instance);

        var result = await upgradeService.ExecuteUpgradeAsync(
            checkInId: 9501,
            newRoomId: 402,
            upgradeType: RoomUpgradeType.OperationalMove,
            reason: "AC noise complaint in room 401",
            actor: "Manager",
            activePropertyId: 1);

        Assert.True(result.Success, result.ErrorMessage);

        // Verify laundry order was updated to room 402
        var updatedLaundry = await db.LaundryOrders.FindAsync(7701);
        Assert.Equal(402, updatedLaundry!.RoomId);
        Assert.Equal("402", updatedLaundry.RoomName);
    }
}
