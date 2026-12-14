using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Laundry;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using Xunit;

namespace SharannOS.Tests;

public class OperationalAutomationV2Tests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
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
    public async Task GuestRequest_HousekeepingCategory_CreatesSingleOperationalHousekeepingTask()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 1201, Name = "1201", Status = 1, PropertyId = 1 });
        await db.SaveChangesAsync();

        var service = new GuestRequestService(
            db,
            Options.Create(new GuestRequestSlaOptions()),
            NullLogger<GuestRequestService>.Instance);

        var request = await service.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = 1201,
            RoomName = "1201",
            GuestName = "Aarya Mehta",
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Please send two bath towels.",
            Priority = "High"
        });

        var tasks = await db.HousekeepingTasks.Where(t => t.RoomId == 1201).ToListAsync();
        Assert.Single(tasks);
        Assert.Equal("Housekeeping", request.Department);
        Assert.Equal(HousekeepingPriority.High, tasks[0].Priority);
        Assert.Contains($"GuestRequest #{request.Id}", tasks[0].Notes);
    }

    [Fact]
    public async Task GuestRequest_MaintenanceCategory_CreatesSingleEngineeringMaintenanceTask()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 1202, Name = "1202", Status = 1, PropertyId = 1 });
        await db.SaveChangesAsync();

        var service = new GuestRequestService(
            db,
            Options.Create(new GuestRequestSlaOptions()),
            NullLogger<GuestRequestService>.Instance);

        var request = await service.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = 1202,
            RoomName = "1202",
            GuestName = "Kabir Sethi",
            Category = GuestRequestCategory.Maintenance,
            Description = "Air-conditioning panel is not responding.",
            Priority = "High"
        });

        var tasks = await db.HousekeepingTasks.Where(t => t.RoomId == 1202).ToListAsync();
        Assert.Single(tasks);
        Assert.Equal("Engineering", request.Department);
        Assert.Equal(HousekeepingTaskType.Maintenance, tasks[0].TaskType);
        Assert.Equal(HousekeepingPriority.High, tasks[0].Priority);
        Assert.Contains($"GuestRequest #{request.Id}", tasks[0].Notes);
    }

    [Fact]
    public async Task MaintenanceTask_Resolution_ReturnsRoomToDirtyForHousekeepingTurnover()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 1203, Name = "1203", Status = 1, PropertyId = 1 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 1203, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var taskService = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db,
            cleaning,
            audit,
            NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);

        var task = await taskService.CreateTaskAsync(
            roomId: 1203,
            taskType: HousekeepingTaskType.Maintenance,
            priority: HousekeepingPriority.High,
            actor: "EngineeringLead",
            notes: "Electrical panel diagnostic");

        Assert.Equal(CleaningStatus.Clean, await cleaning.GetStatusAsync(1203));
        Assert.NotNull(await taskService.AssignTaskAsync(task.Id, "EngineeringLead", "ChiefEngineer"));
        Assert.NotNull(await taskService.CompleteCleaningTaskAsync(task.Id, "EngineeringLead"));
        var reviewError = await taskService.ReviewMaintenanceRequestAsync(task.Id, true, "Manager", 1);
        Assert.Null(reviewError);
        Assert.Equal(CleaningStatus.Maintenance, await cleaning.GetStatusAsync(1203));

        var assignError = await taskService.AssignTaskAsync(task.Id, "EngineeringLead", "ChiefEngineer");
        Assert.Null(assignError);

        var completeError = await taskService.CompleteCleaningTaskAsync(task.Id, "EngineeringLead", "Panel reset and verified");
        Assert.Null(completeError);

        var reloadedTask = await db.HousekeepingTasks.FindAsync(task.Id);
        var roomOp = await db.RoomOperations.FirstAsync(o => o.RoomId == 1203);
        Assert.NotNull(reloadedTask);
        Assert.Equal(HousekeepingTaskStatus.Completed, reloadedTask!.Status);
        Assert.Equal(CleaningStatus.Dirty, roomOp.CleaningStatus);
    }

    [Fact]
    public async Task HousekeepingController_CreateMaintenanceTask_LeavesRoomAvailableUntilApproval()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        db.Room.Add(new Room { ID = 1204, Name = "1204", Status = 1, PropertyId = 1 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 1204, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var taskService = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db,
            cleaning,
            audit,
            NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var requestService = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()));
        var controller = new HousekeepingController(
            db,
            taskService,
            cleaning,
            NullLogger<HousekeepingController>.Instance,
            requestService);

        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(ClaimTypes.Name, "EngineeringManager"),
                new Claim(ClaimTypes.Role, "Manager")
            },
            "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());

        var result = await controller.CreateTask(
            roomId: 1204,
            taskType: HousekeepingTaskType.Maintenance,
            priority: HousekeepingPriority.High,
            notes: "QA air-conditioning inspection required");

        Assert.IsType<RedirectToActionResult>(result);
        var task = await db.HousekeepingTasks.SingleAsync(t => t.RoomId == 1204);
        var roomOp = await db.RoomOperations.SingleAsync(o => o.RoomId == 1204);
        Assert.Equal(HousekeepingTaskType.Maintenance, task.TaskType);
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);
        Assert.Equal(CleaningStatus.Clean, roomOp.CleaningStatus);
    }

    [Fact]
    public async Task MaintenanceApproval_BlocksAvailability_AndRejectionLeavesInventoryOpen()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        db.Room.AddRange(
            new Room { ID = 1210, Name = "1210", Status = 1, PropertyId = 1 },
            new Room { ID = 1211, Name = "1211", Status = 1, PropertyId = 1 });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var availability = new RoomAvailabilityService(db);
        var start = DateTime.UtcNow.Date.AddDays(1);

        var approved = await service.CreateTaskAsync(1210, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Engineer", "Water leak");
        var rejected = await service.CreateTaskAsync(1211, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.Normal, "Engineer", "Inspect outlet");
        Assert.True((await availability.CheckAsync(1210, start, start.AddDays(1))).IsAvailable);
        Assert.Null(await service.ReviewMaintenanceRequestAsync(approved.Id, true, "Manager", 1));
        Assert.Null(await service.ReviewMaintenanceRequestAsync(rejected.Id, false, "Manager", 1));
        Assert.False((await availability.CheckAsync(1210, start, start.AddDays(1))).IsAvailable);
        Assert.True((await availability.CheckAsync(1211, start, start.AddDays(1))).IsAvailable);
        Assert.Equal(HousekeepingTaskStatus.Cancelled, rejected.Status);
        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(approved.Id, true, "Manager", 1));
        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(rejected.Id, true, "Manager", 2));
    }

    [Fact]
    public async Task MaintenanceApproval_RequiresAssignedReservationToBeMoved()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        db.Room.Add(new Room { ID = 1212, Name = "1212", Status = 1, PropertyId = 1 });
        db.GuestBookings.Add(new GuestBooking
        {
            RoomId = 1212, AssignedRoomId = 1212, PropertyId = 1,
            GuestName = "Test Guest", MobileNo = "1234567890", Status = BookingStatus.Confirmed,
            CheckInDate = DateTime.UtcNow.Date.AddDays(2), CheckOutDate = DateTime.UtcNow.Date.AddDays(3)
        });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var request = await service.CreateTaskAsync(1212, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Engineer", "Broken lock");

        var error = await service.ReviewMaintenanceRequestAsync(request.Id, true, "Manager", 1);
        Assert.Contains("Reassign", error);
        Assert.Equal(HousekeepingTaskStatus.Pending, request.Status);
        Assert.Equal(CleaningStatus.Uninspected, await cleaning.GetStatusAsync(1212));
    }

    [Fact]
    public async Task MaintenanceApproval_DoesNotOversellCategoryCommitments()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        db.RoomCategories.Add(new RoomCategory { Id = 55, PropertyId = 1, CategoryName = "Garden", ShortCode = "GDN" });
        db.Room.AddRange(
            new Room { ID = 1213, Name = "1213", Status = 1, PropertyId = 1, RoomCategoryId = 55 },
            new Room { ID = 1214, Name = "1214", Status = 1, PropertyId = 1, RoomCategoryId = 55 });
        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, RoomCategoryId = 55, GuestName = "A", MobileNo = "1",
                Status = BookingStatus.Confirmed, CheckInDate = DateTime.UtcNow.Date.AddDays(2), CheckOutDate = DateTime.UtcNow.Date.AddDays(3) },
            new GuestBooking { PropertyId = 1, RoomCategoryId = 55, GuestName = "B", MobileNo = "2",
                Status = BookingStatus.Confirmed, CheckInDate = DateTime.UtcNow.Date.AddDays(2), CheckOutDate = DateTime.UtcNow.Date.AddDays(3) });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var request = await service.CreateTaskAsync(1213, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Engineer", "Replace fan");

        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(request.Id, true, "Manager", 1));
        Assert.Equal(HousekeepingTaskStatus.Pending, request.Status);
        Assert.Equal(CleaningStatus.Uninspected, await cleaning.GetStatusAsync(1213));
    }

    [Fact]
    public async Task ScheduledMaintenance_BlocksOnlyApprovedNights_AndRepairReleasesIt()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        db.RoomCategories.Add(new RoomCategory { Id = 56, PropertyId = 1, CategoryName = "Lake", ShortCode = "LAK" });
        db.Room.AddRange(
            new Room { ID = 1215, Name = "1215", Status = 1, PropertyId = 1, RoomCategoryId = 56 },
            new Room { ID = 1216, Name = "1216", Status = 1, PropertyId = 1, RoomCategoryId = 56 });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var availability = new RoomAvailabilityService(db);
        var start = DateTime.UtcNow.Date.AddDays(5);
        var end = start.AddDays(2);
        var task = await service.CreateTaskAsync(1215, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.Normal, "Engineer", "Replace AC", 1, start, end);

        Assert.True((await availability.CheckAsync(1215, start, end)).IsAvailable);
        Assert.Null(await service.ReviewMaintenanceRequestAsync(task.Id, true, "Manager", 1));
        Assert.True((await availability.CheckAsync(1215, start.AddDays(-1), start)).IsAvailable);
        Assert.False((await availability.CheckAsync(1215, start, end)).IsAvailable);
        Assert.False((await availability.CheckAsync(1215, end, end.AddDays(1))).IsAvailable);
        Assert.Equal(1, (await availability.CheckCategoryAvailabilityAsync(56, 1, start, end)).AvailableRoomsCount);
        Assert.Equal(CleaningStatus.Uninspected, await cleaning.GetStatusAsync(1215));

        Assert.Null(await service.CompleteCleaningTaskAsync(task.Id, "Engineer", "AC tested"));
        Assert.Equal(CleaningStatus.Dirty, await cleaning.GetStatusAsync(1215));
        Assert.False((await availability.CheckAsync(1215, start, end)).IsAvailable);
        Assert.Null(await cleaning.TransitionStatusAsync(1215, CleaningStatus.Cleaning, "Housekeeper"));
        Assert.Null(await cleaning.TransitionStatusAsync(1215, CleaningStatus.Inspected, "Housekeeper"));
        Assert.Null(await cleaning.TransitionStatusAsync(1215, CleaningStatus.Clean, "Manager"));
        Assert.True((await availability.CheckAsync(1215, start, end)).IsAvailable);
        Assert.NotNull((await db.MaintenanceRoomBlocks.SingleAsync(b => b.HousekeepingTaskId == task.Id)).ReleasedAtUtc);
    }

    [Fact]
    public async Task ScheduledMaintenance_ApprovalRejectsOverlappingCommitments()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        db.RoomCategories.Add(new RoomCategory { Id = 57, PropertyId = 1, CategoryName = "Hill", ShortCode = "HIL" });
        db.Room.AddRange(
            new Room { ID = 1217, Name = "1217", Status = 1, PropertyId = 1, RoomCategoryId = 57 },
            new Room { ID = 1218, Name = "1218", Status = 1, PropertyId = 1, RoomCategoryId = 57 });
        var start = DateTime.UtcNow.Date.AddDays(5);
        db.GuestBookings.AddRange(
            new GuestBooking { PropertyId = 1, RoomCategoryId = 57, GuestName = "A", MobileNo = "1",
                Status = BookingStatus.Confirmed, CheckInDate = start, CheckOutDate = start.AddDays(1) },
            new GuestBooking { PropertyId = 1, RoomCategoryId = 57, GuestName = "B", MobileNo = "2",
                Status = BookingStatus.Confirmed, CheckInDate = start, CheckOutDate = start.AddDays(1) });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var task = await service.CreateTaskAsync(1217, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Engineer", "Paint room", 1, start, start.AddDays(1));

        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(task.Id, true, "Manager", 1));
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);
        Assert.Null((await db.MaintenanceRoomBlocks.AsNoTracking()
            .SingleAsync(b => b.HousekeepingTaskId == task.Id)).ApprovedAtUtc);

        var booking = await db.GuestBookings.FirstAsync(b => b.GuestName == "B");
        booking.Status = BookingStatus.Cancelled;
        await db.SaveChangesAsync();
        Assert.Null(await service.ReviewMaintenanceRequestAsync(task.Id, true, "Manager", 1));
        Assert.False((await new RoomAvailabilityService(db).CheckAsync(1217, start, start.AddDays(1))).IsAvailable);
    }

    [Fact]
    public async Task ScheduledMaintenance_ApprovalIsPropertyScopedAndProtectsAssignedBookings()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        var start = DateTime.UtcNow.Date.AddDays(4);
        db.Room.Add(new Room { ID = 1219, Name = "1219", Status = 1, PropertyId = 2 });
        db.GuestBookings.Add(new GuestBooking
        {
            PropertyId = 2, RoomId = 1219, AssignedRoomId = 1219,
            GuestName = "Reserved Guest", MobileNo = "123", Status = BookingStatus.Confirmed,
            CheckInDate = start.AddDays(2), CheckOutDate = start.AddDays(3)
        });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, audit);
        var service = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(
            db, cleaning, audit, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var task = await service.CreateTaskAsync(1219, HousekeepingTaskType.Maintenance,
            HousekeepingPriority.High, "Engineer", "Replace carpet", 2, start, start.AddDays(1));

        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(task.Id, true, "Other Manager", 1));
        Assert.NotNull(await service.ReviewMaintenanceRequestAsync(task.Id, true, "Manager", 2));
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);
        Assert.Null((await db.MaintenanceRoomBlocks.AsNoTracking()
            .SingleAsync(b => b.HousekeepingTaskId == task.Id)).ApprovedAtUtc);
    }

    [Fact]
    public async Task SchemaUpgrade_AddsScheduledMaintenanceTableToExistingSqliteDatabase()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"MaintenanceRoomBlocks\"");

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        Assert.Equal(0, await db.MaintenanceRoomBlocks.CountAsync());
    }

    [Fact]
    public async Task GuestRequest_TransportAndValet_RouteToOperationalDepartments()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var service = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()));

        var transport = await service.CreateRequestAsync(new GuestServiceRequest
        {
            GuestName = "Nikhil Rao",
            RoomName = "904",
            Category = GuestRequestCategory.Transport,
            Description = "Airport drop at 8 PM."
        });

        var valet = await service.CreateRequestAsync(new GuestServiceRequest
        {
            GuestName = "Nikhil Rao",
            RoomName = "904",
            Category = GuestRequestCategory.Valet,
            Description = "Bring vehicle to porch."
        });

        Assert.Equal("Transport", transport.Department);
        Assert.Equal("Valet", valet.Department);
        Assert.Contains("Transport", GuestRequestService.ValidDepartments);
        Assert.Contains("Valet", GuestRequestService.ValidDepartments);
    }

    [Fact]
    public async Task OperationalAttention_OverdueGuestRequest_OpensAndAutoResolves()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.GuestServiceRequests.Add(new GuestServiceRequest
        {
            Id = 3101,
            RoomId = 401,
            RoomName = "401",
            GuestName = "Ira Sen",
            Category = GuestRequestCategory.Toiletries,
            Department = "Housekeeping",
            Description = "Need dental kit.",
            Status = GuestRequestStatus.New,
            TargetResolutionMinutes = 10,
            CreatedAt = now.AddMinutes(-30),
            DueAt = now.AddMinutes(-20)
        });
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);

        var item = Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.ServiceSla));
        Assert.Equal(OperationalAttentionSeverity.Critical, item.Severity);
        Assert.Equal("Housekeeping", item.Department);

        var request = await db.GuestServiceRequests.FindAsync(3101);
        request!.Status = GuestRequestStatus.Completed;
        request.CompletedAt = now;
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(now.AddMinutes(1));
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.ServiceSla);

        var resolved = await db.OperationalAttentionItems.SingleAsync(i => i.Kind == OperationalAttentionKind.ServiceSla);
        Assert.Equal(OperationalAttentionStatus.Resolved, resolved.Status);
    }

    [Fact]
    public async Task OperationalAttention_DirtyAssignedArrival_OpensAndAutoResolvesWhenRoomClean()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.Room.Add(new Room { ID = 2204, Name = "2204", Status = 1, PropertyId = 1 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 2204, CleaningStatus = CleaningStatus.Dirty });
        db.GuestBookings.Add(new GuestBooking
        {
            Id = 204,
            GuestName = "Guest B",
            MobileNo = "9999999999",
            Email = "guest@example.com",
            Status = BookingStatus.Confirmed,
            AssignedRoomId = 2204,
            AssignedRoomName = "2204",
            CheckInDate = now.AddHours(2),
            CheckOutDate = now.AddDays(2),
            Adults = 2,
            PropertyId = 1
        });
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);

        var arrivalRisk = Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.ArrivalReadiness));
        Assert.Equal("Housekeeping", arrivalRisk.Department);
        Assert.Contains("Dirty", arrivalRisk.Reason);

        var roomOp = await db.RoomOperations.FindAsync(2204);
        roomOp!.CleaningStatus = CleaningStatus.Clean;
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(now.AddMinutes(5));
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.ArrivalReadiness);
    }

    [Fact]
    public async Task OperationalAttention_TransportWithoutDriver_OpensAndAutoResolvesAfterAssignment()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.TransportBookings.Add(new TransportBooking
        {
            Id = 410,
            GuestName = "Leela Kapoor",
            ContactNumber = "9999999999",
            BookingType = "AirportDrop",
            ScheduledDateTime = now.AddMinutes(45),
            Status = "Scheduled",
            PickupLocation = "Lobby",
            DropLocation = "Airport"
        });
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);

        var transportRisk = Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.TransportAssignment));
        Assert.Equal("Transport", transportRisk.Department);

        var booking = await db.TransportBookings.FindAsync(410);
        booking!.DriverName = "Ravi";
        booking.VehicleNumber = "DL 01 AB 1001";
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(now.AddMinutes(5));
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.TransportAssignment);
    }

    [Fact]
    public async Task LaundryWorkflow_LinksStay_CreatesAttention_ResolvesAndPostsOnce()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.Room.Add(new Room { ID = 1501, Name = "1501", Status = 1, PropertyId = 1, Price = 12000 });
        db.CheckIns.Add(new CheckIn
        {
            Id = 501,
            RoomId = 1501,
            GuestName = "Mira Shah",
            MobileNo = "9999999999",
            CheckInDate = now.AddDays(-1),
            CheckOutDate = now.AddDays(2),
            TotalAmount = 12000,
            PropertyId = 1
        });
        db.Folios.Add(new Folio
        {
            Id = 501,
            CheckInId = 501,
            GuestName = "Mira Shah",
            RoomName = "1501",
            Status = FolioStatus.Open,
            OpenedAt = now,
            Currency = "INR",
            CreatedBy = "Test"
        });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var tax = new TaxService();
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var laundry = new LaundryService(db, posting, NullLogger<LaundryService>.Instance);

        var order = await laundry.RequestLaundryPickupAsync(new LaundryOrder
        {
            RoomId = 1501,
            RoomName = "1501",
            GuestName = "",
            ServiceType = "Express",
            ItemCount = 2,
            Amount = 1000,
            TaxAmount = 50
        });

        Assert.Equal(501, order.CheckInId);
        Assert.Equal("Mira Shah", order.GuestName);

        order.CreatedAt = now.AddHours(-3);
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);
        Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.LaundryCollection));

        Assert.Null(await laundry.UpdateStatusAsync(order.Id, LaundryOrderStatus.Collected, "Laundry"));
        Assert.Null(await laundry.UpdateStatusAsync(order.Id, LaundryOrderStatus.Processing, "Laundry"));
        Assert.Null(await laundry.UpdateStatusAsync(order.Id, LaundryOrderStatus.Ready, "Laundry"));
        order.CreatedAt = now.AddHours(-5);
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(now);
        Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.LaundryDelivery));

        Assert.Null(await laundry.UpdateStatusAsync(order.Id, LaundryOrderStatus.Delivered, "Laundry"));
        Assert.Null(await laundry.UpdateStatusAsync(order.Id, LaundryOrderStatus.Delivered, "Laundry"));

        open = await attention.EvaluateAsync(now.AddMinutes(1));
        Assert.DoesNotContain(open, i => i.Kind is OperationalAttentionKind.LaundryCollection or OperationalAttentionKind.LaundryDelivery);
        Assert.Single(await db.FolioItems.Where(i => i.SourceType == "LaundryOrder" && i.SourceId == order.Id.ToString()).ToListAsync());
    }

    [Fact]
    public async Task SupplierDueAttention_OpensForDueSoonAndResolvesWhenPaid()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var now = DateTime.UtcNow;
        db.Purchases.Add(new Purchase
        {
            Id = 91,
            Supplier = "Royal Linen Co",
            PurchaseAccount = "Linen",
            InvoiceNo = "PU-91",
            PurchaseInvoiceNo = "RL-91",
            InvoiceDate = now.Date.AddDays(-10),
            DueDate = now.Date.AddDays(-1),
            PaymentStatus = "Unpaid",
            Total = 5000
        });
        await db.SaveChangesAsync();

        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var open = await attention.EvaluateAsync(now);
        var supplier = Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.SupplierDue));
        Assert.Equal(OperationalAttentionSeverity.Critical, supplier.Severity);

        var supplierSvc = new SupplierAutomationService(db, attention, NullLogger<SupplierAutomationService>.Instance);
        Assert.Null(await supplierSvc.RecordSupplierPaymentAsync(91, "Finance"));
        Assert.Null(await supplierSvc.RecordSupplierPaymentAsync(91, "Finance"));

        open = await attention.EvaluateAsync(now.AddMinutes(1));
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.SupplierDue);
        Assert.Equal("Paid", (await db.Purchases.FindAsync(91))!.PaymentStatus);
    }

    [Fact]
    public async Task NightAuditReadiness_UsesAuthoritativeValidationAndAutoResolves()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var bizDate = DateTime.UtcNow.Date;
        db.HotelBusinessDates.Add(new Dotnetdashboard.Domain.Audit.HotelBusinessDate { Id = 1, CurrentBusinessDate = bizDate, IsOpen = true, OpenedAt = bizDate });
        db.Room.Add(new Room { ID = 2001, Name = "2001", Status = 1, PropertyId = 1 });
        db.CheckIns.Add(new CheckIn
        {
            Id = 2001,
            RoomId = 2001,
            GuestName = "Late Departure",
            MobileNo = "9999999999",
            CheckInDate = bizDate.AddDays(-2),
            CheckOutDate = bizDate,
            TotalAmount = 1000,
            PropertyId = 1
        });
        await db.SaveChangesAsync();

        var nightAudit = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance, nightAudit);

        var open = await attention.EvaluateAsync(bizDate.AddHours(22));
        Assert.Single(open.Where(i => i.Kind == OperationalAttentionKind.NightAuditReadiness));

        db.StayDepartures.Add(new StayDeparture { CheckInId = 2001, DepartedAt = DateTime.UtcNow, RecordedBy = "FrontDesk" });
        await db.SaveChangesAsync();

        open = await attention.EvaluateAsync(bizDate.AddHours(23));
        Assert.DoesNotContain(open, i => i.Kind == OperationalAttentionKind.NightAuditReadiness);
    }

    [Fact]
    public async Task RoomChange_NewOperationalRequestsUseAuthoritativeNewRoom()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var roomA = new Room { ID = 3001, Name = "3001", Status = 1, PropertyId = 1, Price = 8000 };
        var roomB = new Room { ID = 3002, Name = "3002", Status = 1, PropertyId = 1, Price = 9000 };
        db.Room.AddRange(roomA, roomB);
        db.RoomOperations.AddRange(
            new RoomOperation { RoomId = 3001, CleaningStatus = CleaningStatus.Occupied },
            new RoomOperation { RoomId = 3002, CleaningStatus = CleaningStatus.Clean });
        db.CheckIns.Add(new CheckIn
        {
            Id = 3001,
            RoomId = 3001,
            GuestName = "Room Move Guest",
            MobileNo = "9999999999",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            TotalAmount = 16000,
            PropertyId = 1
        });
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var tax = new TaxService();
        var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var upgradeSvc = new RoomUpgradeService(
            db,
            new RoomAvailabilityService(db),
            ledger,
            tax,
            audit,
            NullLogger<RoomUpgradeService>.Instance);

        var result = await upgradeSvc.ExecuteUpgradeAsync(
            3001,
            3002,
            RoomUpgradeType.OperationalMove,
            "Guest requested quieter room",
            "FrontDesk",
            "DutyManager",
            "room-move-test",
            1);

        Assert.True(result.Success, result.ErrorMessage);
        var stay = await db.CheckIns.FindAsync(3001);
        Assert.Equal(3002, stay!.RoomId);

        db.FoodOrders.Add(new FoodOrder { RoomId = stay.RoomId, RoomName = "3002", GuestName = stay.GuestName, MobileNo = stay.MobileNo, Status = "New" });
        var requestSvc = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()));
        var hk = await requestSvc.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = stay.RoomId,
            RoomName = "3002",
            GuestName = stay.GuestName,
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Fresh towels"
        });
        db.LaundryOrders.Add(new LaundryOrder { CheckInId = stay.Id, RoomId = stay.RoomId, RoomName = "3002", GuestName = stay.GuestName, Status = LaundryOrderStatus.PickupRequested });
        await db.SaveChangesAsync();

        Assert.DoesNotContain(await db.FoodOrders.ToListAsync(), o => o.RoomId == 3001);
        Assert.Equal(3002, hk.RoomId);
        Assert.DoesNotContain(await db.GuestServiceRequests.ToListAsync(), r => r.RoomId == 3001);
        Assert.DoesNotContain(await db.LaundryOrders.ToListAsync(), l => l.RoomId == 3001);
    }
}
