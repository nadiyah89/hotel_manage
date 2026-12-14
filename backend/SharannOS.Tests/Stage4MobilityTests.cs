using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Transport;
using Dotnetdashboard.Application.Valet;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Mobility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Stage4MobilityTests
{
    private class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestDbScope : IAsyncDisposable
    {
        public ApplicationDbContext Db { get; }
        public SqliteConnection Conn { get; }

        public TestDbScope(ApplicationDbContext db, SqliteConnection conn)
        {
            Db = db;
            Conn = conn;
        }

        public async ValueTask DisposeAsync()
        {
            await Conn.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    private static async Task<TestDbScope> CreateTestDbScopeAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        // Seed default property feature settings
        var settings = new PropertyFeatureSettings
        {
            PropertyId = 1,
            PropertyName = "Sharann Luxury Palace",
            EnableTransportService = true,
            EnableValetParking = false // Disabled by default as per non-negotiables
        };
        db.PropertyFeatureSettings.Add(settings);
        await db.SaveChangesAsync();

        return new TestDbScope(db, connection);
    }

    private static (
        TransportService TransportSvc,
        ValetParkingService ValetSvc,
        FolioLedgerService FolioSvc,
        FolioPostingService PostingSvc,
        PropertyConfigurationService ConfigSvc,
        HotelAuditService AuditSvc
    ) CreateServices(ApplicationDbContext db)
    {
        var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var taxOptions = Options.Create(new TaxOptions
        {
            RoomStandardRate = 0.12m,
            RoomLuxuryRate = 0.18m,
            LuxuryThreshold = 7500m,
            FoodRate = 0.05m,
            ServiceRate = 0.05m
        });
        var taxSvc = new TaxService(taxOptions);
        var folioSvc = new FolioLedgerService(db, taxSvc, auditSvc, NullLogger<FolioLedgerService>.Instance);
        var postingSvc = new FolioPostingService(db, folioSvc, auditSvc, NullLogger<FolioPostingService>.Instance);
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var transportSvc = new TransportService(db, configSvc, auditSvc, folioSvc, NullLogger<TransportService>.Instance);
        var valetSvc = new ValetParkingService(db, postingSvc, configSvc, NullLogger<ValetParkingService>.Instance, auditSvc);

        return (transportSvc, valetSvc, folioSvc, postingSvc, configSvc, auditSvc);
    }

    private static async Task<(CheckIn Stay, Folio Fol)> SeedStayAndFolioAsync(ApplicationDbContext db)
    {
        var room = new Room
        {
            Name = "301",
            Floor = 3,
            RoomType = "Royal Suite",
            BedType = "King",
            Occupancy = 2,
            Price = 12000
        };
        db.Room.Add(room);
        await db.SaveChangesAsync();

        var stay = new CheckIn
        {
            GuestName = "Vikramaditya Roy",
            MobileNo = "+919876543210",
            Email = "vikram@example.com",
            IdentityProof = "Aadhaar: 1234-5678-9012",
            RoomId = room.ID,
            CheckInDate = DateTime.UtcNow.AddDays(-1),
            CheckOutDate = DateTime.UtcNow.AddDays(2),
            Remarks = "VIP guest arriving late",
            TotalAmount = 24000,
            AdvancePaid = 5000,
            Adults = 2
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var folio = new Folio
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = room.Name,
            Status = FolioStatus.Open,
            OpenedAt = DateTime.UtcNow,
            CreatedBy = "System",
            AdvancePaid = 5000
        };
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        return (stay, folio);
    }

    private static TransportController CreateController(
        ApplicationDbContext db,
        TransportService transportSvc,
        ValetParkingService valetSvc,
        PropertyConfigurationService configSvc,
        ClaimsPrincipal user)
    {
        var controller = new TransportController(
            db,
            transportSvc,
            valetSvc,
            configSvc,
            NullLogger<TransportController>.Instance);

        var httpContext = new DefaultHttpContext { User = user };
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());

        return controller;
    }

    private static ClaimsPrincipal CreateUser(string role, string name = "concierge.staff")
    {
        return new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Role, role)
        }, "TestAuth"));
    }

    // -------------------------------------------------------------
    // 1. Transport Lifecycle & Transition Validation
    // -------------------------------------------------------------

    [Fact]
    public async Task Transport_HappyPath_CompletesFullLifecycle()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, _, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        // 1. Schedule
        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "AirportPickup",
            ScheduledDateTime = DateTime.UtcNow.AddHours(2),
            PickupLocation = "BLR Terminal 2",
            DropLocation = "Sharann Royal Suite",
            FlightOrTrainNumber = "AI-504",
            EstimatedAmount = 1500m,
            Notes = "Sedan requested"
        };
        var created = await transportSvc.BookTransportAsync(booking);
        Assert.Equal("Scheduled", created.Status);

        // 2. Dispatch
        var dispatchErr = await transportSvc.AssignDriverAsync(created.Id, "Rajesh Kumar", "+919111122222", "KA-01-MJ-1234");
        Assert.Null(dispatchErr);

        var dispatched = await setup.Db.TransportBookings.FindAsync(created.Id);
        Assert.NotNull(dispatched);
        Assert.Equal("Dispatched", dispatched.Status);
        Assert.Equal("Rajesh Kumar", dispatched.DriverName);
        Assert.Equal("KA-01-MJ-1234", dispatched.VehicleNumber);

        // 3. Start (InProgress)
        var startErr = await transportSvc.StartTransportAsync(created.Id);
        Assert.Null(startErr);

        var started = await setup.Db.TransportBookings.FindAsync(created.Id);
        Assert.NotNull(started);
        Assert.Equal("InProgress", started.Status);

        // 4. Complete
        var completeErr = await transportSvc.CompleteTransportAsync(created.Id);
        Assert.Null(completeErr);

        var completed = await setup.Db.TransportBookings.FindAsync(created.Id);
        Assert.NotNull(completed);
        Assert.Equal("Completed", completed.Status);
        Assert.NotNull(completed.CompletedAt);
    }

    [Fact]
    public async Task Transport_InvalidTransitions_AreRejected()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, _, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "LocalTransfer",
            ScheduledDateTime = DateTime.UtcNow.AddHours(1),
            PickupLocation = "Hotel",
            DropLocation = "UB City",
            EstimatedAmount = 800m
        };
        var created = await transportSvc.BookTransportAsync(booking);

        // Cannot start before dispatch
        var startBeforeDispatch = await transportSvc.StartTransportAsync(created.Id);
        Assert.NotNull(startBeforeDispatch);
        Assert.Contains("before a driver and vehicle are dispatched", startBeforeDispatch);

        // Cannot complete before dispatch
        var completeBeforeDispatch = await transportSvc.CompleteTransportAsync(created.Id);
        Assert.NotNull(completeBeforeDispatch);
        Assert.Contains("before it is dispatched", completeBeforeDispatch);

        // Dispatch
        await transportSvc.AssignDriverAsync(created.Id, "Mahesh", "+919333344444", "KA-05-AA-9999");

        // Cancel
        var cancelErr = await transportSvc.CancelTransportAsync(created.Id, "Guest changed plans", "concierge.test");
        Assert.Null(cancelErr);

        var cancelled = await setup.Db.TransportBookings.FindAsync(created.Id);
        Assert.NotNull(cancelled);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Contains("Guest changed plans", cancelled.Notes);

        // Cannot start a cancelled transport
        var startCancelled = await transportSvc.StartTransportAsync(created.Id);
        Assert.NotNull(startCancelled);
        Assert.Contains("cancelled transport", startCancelled);

        // Cannot complete a cancelled transport
        var completeCancelled = await transportSvc.CompleteTransportAsync(created.Id);
        Assert.NotNull(completeCancelled);
        Assert.Contains("cancelled transport", completeCancelled);
    }

    [Fact]
    public async Task Transport_Cancellation_CannotCancelCompletedTransport()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, _, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "AirportDrop",
            ScheduledDateTime = DateTime.UtcNow.AddHours(1),
            PickupLocation = "Hotel",
            DropLocation = "BLR Airport",
            EstimatedAmount = 1500m
        };
        var created = await transportSvc.BookTransportAsync(booking);

        await transportSvc.AssignDriverAsync(created.Id, "Driver", "+919444455555", "KA-01-1111");
        await transportSvc.StartTransportAsync(created.Id);
        await transportSvc.CompleteTransportAsync(created.Id);

        var cancelErr = await transportSvc.CancelTransportAsync(created.Id, "Late cancellation", "test");
        Assert.NotNull(cancelErr);
        Assert.Contains("Cannot cancel a completed transport", cancelErr);
    }

    // -------------------------------------------------------------
    // 2. Transport Feature Flag Enforcement
    // -------------------------------------------------------------

    [Fact]
    public async Task Transport_DisabledFeatureFlag_RejectsAllOperations()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, _, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        // Disable transport service in settings
        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableTransportService = false;
        await setup.Db.SaveChangesAsync();

        // Scheduling throws
        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            BookingType = "AirportPickup"
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => transportSvc.BookTransportAsync(booking));
    }

    // -------------------------------------------------------------
    // 3. Transport Zero-Migration Folio Billing & Idempotency
    // -------------------------------------------------------------

    [Fact]
    public async Task ValetPrepaidPackageCannotBeChargedAgain()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (_, _, _, posting, _, _) = CreateServices(setup.Db);
        var (stay, folio) = await SeedStayAndFolioAsync(setup.Db);
        var booking = new GuestBooking
        {
            PropertyId = 1, GuestName = stay.GuestName, MobileNo = stay.MobileNo,
            CheckInDate = stay.CheckInDate, CheckOutDate = stay.CheckOutDate,
            Status = "Checked in"
        };
        setup.Db.GuestBookings.Add(booking);
        await setup.Db.SaveChangesAsync();
        folio.BookingId = booking.Id;
        setup.Db.BookingEnhancementSnapshots.Add(new BookingEnhancementSnapshot
        {
            GuestBookingId = booking.Id, PropertyBookingEnhancementId = 91,
            Code = "VALET_PARKING", DisplayName = "Valet reserve", IsGuaranteed = true
        });
        var paidItem = new FolioItem
        {
            FolioId = folio.Id, Type = FolioItemType.Service, Description = "Valet reserve",
            Quantity = 1, UnitPrice = 1000m, NetAmount = 1180m,
            SourceType = "BookingEnhancement", SourceId = $"{booking.Id}:91",
            IdempotencyKey = $"booking-enhancement-{booking.Id}-91"
        };
        setup.Db.FolioItems.Add(paidItem);
        var valet = new ValetParkingRecord
        {
            CheckInId = stay.Id, GuestName = stay.GuestName, VehicleNumber = "KA01AB1234",
            TicketNumber = "VAL-TEST", FeeAmount = 500m
        };
        setup.Db.ValetParkingRecords.Add(valet);
        await setup.Db.SaveChangesAsync();

        var result = await posting.PostValetFeeToFolioAsync(valet.Id);

        Assert.True(result.Success);
        Assert.True(result.AlreadyPosted);
        Assert.Equal(0, result.AmountCharged);
        Assert.Equal(0, valet.FeeAmount);
        Assert.Equal(paidItem.Id, valet.FolioItemId);
        Assert.Single(await setup.Db.FolioItems.ToListAsync());
    }

    [Fact]
    public async Task Transport_FolioBilling_PostsIdempotentlyWithoutSchemaMigration()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, _, _, _, _, _) = CreateServices(setup.Db);
        var (stay, folio) = await SeedStayAndFolioAsync(setup.Db);

        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "AirportDrop",
            ScheduledDateTime = DateTime.UtcNow.AddHours(1),
            PickupLocation = "Sharann Luxury Suite",
            DropLocation = "BLR Airport",
            FlightOrTrainNumber = "6E-201",
            EstimatedAmount = 2000m
        };
        var created = await transportSvc.BookTransportAsync(booking);

        // First billing attempt
        var firstResult = await transportSvc.BillFeeToRoomFolioAsync(created.Id, "finance.agent");
        Assert.True(firstResult.Success);
        Assert.Equal(2000m, firstResult.NetAmount);

        // Verify ledger entry
        var items = await setup.Db.FolioItems.Where(i => i.FolioId == folio.Id).ToListAsync();
        var transportItem = items.FirstOrDefault(i => i.SourceType == "Transport" && i.SourceId == created.Id.ToString());
        Assert.NotNull(transportItem);
        Assert.Equal(FolioItemType.Service, transportItem.Type);
        Assert.Equal("transport-" + created.Id, transportItem.IdempotencyKey);
        Assert.Equal(2000m, transportItem.NetAmount);

        // Second billing attempt (Idempotent replay)
        var secondResult = await transportSvc.BillFeeToRoomFolioAsync(created.Id, "finance.agent");
        Assert.True(secondResult.Success);
        Assert.Equal(firstResult.FolioItemId, secondResult.FolioItemId);

        // Confirm still only 1 transport folio line exists
        var refreshedItems = await setup.Db.FolioItems.Where(i => i.FolioId == folio.Id).ToListAsync();
        Assert.Single(refreshedItems.Where(i => i.SourceType == "Transport" && i.SourceId == created.Id.ToString()));
    }

    // -------------------------------------------------------------
    // 4. Valet Dual-Track Key Custody & Lifecycle
    // -------------------------------------------------------------

    [Fact]
    public async Task Valet_HappyPath_MaintainsDualTrackKeyCustodyAndInTransitState()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (_, valetSvc, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        // Enable valet feature flag
        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableValetParking = true;
        await setup.Db.SaveChangesAsync();

        // 1. Intake: Parked + AtKiosk
        var record = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            MobileNo = stay.MobileNo,
            VehicleNumber = "DL-01-AB-1234",
            VehicleMakeModel = "BMW 7-Series Black",
            ParkingBay = "P1-B12",
            FeeAmount = 500m
        };
        var (intakeErr, created) = await valetSvc.IntakeVehicleAsync(record, "valet.attendant");
        Assert.Null(intakeErr);
        Assert.NotNull(created);
        Assert.Equal("Parked", created.Status);
        Assert.Equal("AtKiosk", created.KeyStatus);
        Assert.StartsWith("VAL-", created.TicketNumber);

        // 2. Request Retrieval: RetrievalRequested + WithDriver (custody transition)
        var reqErr = await valetSvc.RequestRetrievalAsync(created.Id, "frontdesk.agent");
        Assert.Null(reqErr);

        var requested = await setup.Db.ValetParkingRecords.FindAsync(created.Id);
        Assert.NotNull(requested);
        Assert.Equal("RetrievalRequested", requested.Status);
        Assert.Equal("WithDriver", requested.KeyStatus);

        // 3. Mark In Transit: InTransit + WithDriver
        var transitErr = await valetSvc.MarkInTransitAsync(created.Id, "valet.runner");
        Assert.Null(transitErr);

        var inTransit = await setup.Db.ValetParkingRecords.FindAsync(created.Id);
        Assert.NotNull(inTransit);
        Assert.Equal("InTransit", inTransit.Status);
        Assert.Equal("WithDriver", inTransit.KeyStatus);

        // 4. Deliver Vehicle: DeliveredToPorch + Delivered
        var deliverErr = await valetSvc.MarkDeliveredToPorchAsync(created.Id, "valet.runner");
        Assert.Null(deliverErr);

        var delivered = await setup.Db.ValetParkingRecords.FindAsync(created.Id);
        Assert.NotNull(delivered);
        Assert.Equal("DeliveredToPorch", delivered.Status);
        Assert.Equal("Delivered", delivered.KeyStatus);
    }

    [Fact]
    public async Task Valet_DisabledFeatureFlag_RejectsIntake()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (_, valetSvc, _, _, _, _) = CreateServices(setup.Db); // default valet is disabled
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var record = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            VehicleNumber = "MH-02-CD-5678",
            FeeAmount = 500m
        };

        var (err, created) = await valetSvc.IntakeVehicleAsync(record, "valet.test");
        Assert.NotNull(err);
        Assert.Null(created);
        Assert.Contains("disabled", err, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Valet_FolioBilling_IsIdempotent()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (_, valetSvc, _, _, _, _) = CreateServices(setup.Db);
        var (stay, folio) = await SeedStayAndFolioAsync(setup.Db);

        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableValetParking = true;
        await setup.Db.SaveChangesAsync();

        var record = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            MobileNo = stay.MobileNo,
            VehicleNumber = "KA-03-XY-9000",
            VehicleMakeModel = "Audi A8",
            ParkingBay = "P2-A01",
            FeeAmount = 350m
        };
        var (_, created) = await valetSvc.IntakeVehicleAsync(record, "valet.staff");
        Assert.NotNull(created);

        // First billing
        var post1 = await valetSvc.BillFeeToRoomFolioAsync(created.Id, "frontdesk.agent");
        Assert.True(post1.Success);
        Assert.False(post1.AlreadyPosted);

        // Second billing replay
        var post2 = await valetSvc.BillFeeToRoomFolioAsync(created.Id, "frontdesk.agent");
        Assert.True(post2.Success);
        Assert.True(post2.AlreadyPosted);

        var items = await setup.Db.FolioItems.Where(i => i.FolioId == folio.Id).ToListAsync();
        Assert.Single(items.Where(i => i.SourceType == "Valet" && i.SourceId == created.Id.ToString()));
    }

    // -------------------------------------------------------------
    // 5. Audit Logging Verification
    // -------------------------------------------------------------

    [Fact]
    public async Task Transport_And_Valet_Operations_WriteAuthoritativeAuditLogs()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, valetSvc, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableValetParking = true;
        await setup.Db.SaveChangesAsync();

        // Transport operations
        var booking = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "AirportPickup",
            ScheduledDateTime = DateTime.UtcNow.AddHours(3),
            PickupLocation = "Airport",
            DropLocation = "Hotel",
            FlightOrTrainNumber = "AI-101",
            EstimatedAmount = 1200m
        };
        var createdTransport = await transportSvc.BookTransportAsync(booking);
        await transportSvc.AssignDriverAsync(createdTransport.Id, "Sunil", "+919666677777", "KA-01-9999");
        await transportSvc.StartTransportAsync(createdTransport.Id);
        await transportSvc.CompleteTransportAsync(createdTransport.Id);

        // Valet operations
        var valet = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            MobileNo = stay.MobileNo,
            VehicleNumber = "KA-04-AB-1111",
            VehicleMakeModel = "Jaguar XF",
            ParkingBay = "B1-01",
            FeeAmount = 400m
        };
        var (_, createdValet) = await valetSvc.IntakeVehicleAsync(valet, "valet.agent");
        await valetSvc.RequestRetrievalAsync(createdValet!.Id, "concierge.agent");
        await valetSvc.MarkInTransitAsync(createdValet.Id, "valet.runner");
        await valetSvc.MarkDeliveredToPorchAsync(createdValet.Id, "valet.runner");

        // Inspect audit log table
        var auditLogs = await setup.Db.HotelAuditLogs.ToListAsync();

        Assert.Contains(auditLogs, l => l.EntityName == "TransportBooking" && l.Action == "TransportBooked");
        Assert.Contains(auditLogs, l => l.EntityName == "TransportBooking" && l.Action == "TransportDispatched");
        Assert.Contains(auditLogs, l => l.EntityName == "TransportBooking" && l.Action == "TransportStarted");
        Assert.Contains(auditLogs, l => l.EntityName == "TransportBooking" && l.Action == "TransportCompleted");

        Assert.Contains(auditLogs, l => l.EntityName == "ValetParkingRecord" && l.Action == "ValetVehicleIntake");
        Assert.Contains(auditLogs, l => l.EntityName == "ValetParkingRecord" && l.Action == "ValetRetrievalRequested");
        Assert.Contains(auditLogs, l => l.EntityName == "ValetParkingRecord" && l.Action == "ValetVehicleInTransit");
        Assert.Contains(auditLogs, l => l.EntityName == "ValetParkingRecord" && l.Action == "ValetVehicleDelivered");
    }

    // -------------------------------------------------------------
    // 6. RBAC & Security Boundary Tests
    // -------------------------------------------------------------

    [Fact]
    public void TransportController_HasAuthoritativeRbacAttributes()
    {
        var controllerType = typeof(TransportController);
        var classAuthorize = controllerType.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(classAuthorize);
        Assert.Equal("Admin,Manager,FrontDesk,Concierge,Transport,Valet", classAuthorize.Roles);

        // Folio billing actions must NOT allow Concierge
        var billTransportMethod = controllerType.GetMethod(nameof(TransportController.BillTransportToFolio));
        var billValetMethod = controllerType.GetMethod(nameof(TransportController.BillValetToFolio));

        Assert.NotNull(billTransportMethod);
        Assert.NotNull(billValetMethod);

        var transportBillingAuth = billTransportMethod.GetCustomAttribute<AuthorizeAttribute>();
        var valetBillingAuth = billValetMethod.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(transportBillingAuth);
        Assert.Equal("Admin,Manager,FrontDesk", transportBillingAuth.Roles);

        Assert.NotNull(valetBillingAuth);
        Assert.Equal("Admin,Manager,FrontDesk", valetBillingAuth.Roles);
    }

    // -------------------------------------------------------------
    // 7. Privacy Projection Verification
    // -------------------------------------------------------------

    [Fact]
    public async Task MobilityWorkspace_StayLookup_ExcludesSensitiveFinancialAndIdentityData()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, valetSvc, _, _, configSvc, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var controller = CreateController(
            setup.Db, transportSvc, valetSvc, configSvc, CreateUser("Concierge"));

        var jsonResult = await controller.LookupStayDetails(stay.Id) as JsonResult;
        Assert.NotNull(jsonResult);

        var sanitized = jsonResult.Value as SanitizedStayContextViewModel;
        Assert.NotNull(sanitized);

        // Valid operational fields
        Assert.Equal("Vikramaditya Roy", sanitized.GuestName);
        Assert.Equal("301", sanitized.RoomName);
        Assert.Equal("+919876543210", sanitized.ContactNumber);

        // Verify type does NOT contain forbidden sensitive properties via reflection
        var properties = typeof(SanitizedStayContextViewModel).GetProperties().Select(p => p.Name).ToList();

        Assert.DoesNotContain("Aadhaar", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Passport", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("IdentityNumber", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("RoomRate", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("FolioBalance", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("LifetimeSpend", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("CreditCard", properties, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("PaymentDetails", properties, StringComparer.OrdinalIgnoreCase);
    }

    // -------------------------------------------------------------
    // 8. Historical Search Verification
    // -------------------------------------------------------------

    [Fact]
    public async Task Search_HistoricalRecords_FindsByTicketPlateAndGuest()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (transportSvc, valetSvc, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableValetParking = true;
        await setup.Db.SaveChangesAsync();

        var valet = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            MobileNo = stay.MobileNo,
            VehicleNumber = "TN-09-ZX-7788",
            VehicleMakeModel = "Lexus LS500",
            ParkingBay = "Bay-VIP-1",
            FeeAmount = 500m
        };
        var (_, createdValet) = await valetSvc.IntakeVehicleAsync(valet, "valet.agent");
        await valetSvc.RequestRetrievalAsync(createdValet!.Id, "concierge.agent");
        await valetSvc.MarkInTransitAsync(createdValet.Id, "valet.runner");
        await valetSvc.MarkDeliveredToPorchAsync(createdValet.Id, "valet.runner");

        var transport = new TransportBooking
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = "301",
            ContactNumber = stay.MobileNo,
            BookingType = "AirportPickup",
            ScheduledDateTime = DateTime.UtcNow,
            PickupLocation = "Terminal 1",
            DropLocation = "Hotel",
            FlightOrTrainNumber = "BA-118",
            EstimatedAmount = 2500m
        };
        var createdTransport = await transportSvc.BookTransportAsync(transport);
        await transportSvc.AssignDriverAsync(createdTransport.Id, "Anand Swaminathan", "+919777788888", "KA-01-V-8888");
        await transportSvc.StartTransportAsync(createdTransport.Id);
        await transportSvc.CompleteTransportAsync(createdTransport.Id);

        // Search valet by plate
        var valetByPlate = await valetSvc.GetHistoricalValetRecordsAsync("TN-09-ZX");
        Assert.Single(valetByPlate);

        // Search valet by ticket
        var valetByTicket = await valetSvc.GetHistoricalValetRecordsAsync(createdValet!.TicketNumber);
        Assert.Single(valetByTicket);

        // Search transport by driver
        var transportByDriver = await transportSvc.GetHistoricalTransportsAsync("Anand");
        Assert.Single(transportByDriver);

        // Search transport by flight
        var transportByFlight = await transportSvc.GetHistoricalTransportsAsync("BA-118");
        Assert.Single(transportByFlight);
    }

    // -------------------------------------------------------------
    // 9. Command Center Valet Retrieval Count Reconciliation
    // -------------------------------------------------------------

    [Fact]
    public async Task ManagerCommandCenterService_ReconcilesRetrievalRequestedCount()
    {
        await using var setup = await CreateTestDbScopeAsync();
        var (_, valetSvc, _, _, _, _) = CreateServices(setup.Db);
        var (stay, _) = await SeedStayAndFolioAsync(setup.Db);

        var settings = await setup.Db.PropertyFeatureSettings.FirstAsync(p => p.PropertyId == 1);
        settings.EnableValetParking = true;
        await setup.Db.SaveChangesAsync();

        // Create 2 valet records: 1 Parked, 1 RetrievalRequested
        var v1 = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            VehicleNumber = "KA-01-A-1",
            FeeAmount = 0m
        };
        var v2 = new ValetParkingRecord
        {
            CheckInId = stay.Id,
            GuestName = stay.GuestName,
            VehicleNumber = "KA-01-B-2",
            FeeAmount = 0m
        };

        var (_, created1) = await valetSvc.IntakeVehicleAsync(v1, "staff");
        var (_, created2) = await valetSvc.IntakeVehicleAsync(v2, "staff");
        await valetSvc.RequestRetrievalAsync(created2!.Id, "staff");

        var commandCenterSvc = new ManagerCommandCenterService(setup.Db);
        var report = await commandCenterSvc.GetCommandCenterAsync();

        // The report ValetRetrievalRequests must accurately count the RetrievalRequested record
        Assert.Equal(1, report.ValetRetrievalRequests);
    }
}
