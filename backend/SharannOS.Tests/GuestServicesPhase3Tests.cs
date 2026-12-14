using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Concierge;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Luggage;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Valet;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace SharannOS.Tests;

public class GuestServicesPhase3Tests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
        {
            PropertyId = 1,
            EnableBellDesk = true,
            EnableConcierge = true,
            EnableGuestRequests = true,
            EnableTransportService = true,
            EnableValetParking = true,
            EnableFolioLedger = true
        });
        await db.SaveChangesAsync();

        return (db, connection);
    }

    [Fact]
    public async Task GuestRequest_PreventsFastDuplicate_AndCreatesConciergeChild()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var service = new GuestRequestService(db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, audit);

            var request = new GuestServiceRequest
            {
                CheckInId = 17,
                RoomId = 101,
                RoomName = "101",
                GuestName = "Princess Gayatri Devi",
                Category = GuestRequestCategory.Concierge,
                Department = "Concierge",
                Description = "Arrange heritage walk"
            };

            var first = await service.CreateRequestAsync(request);
            var second = await service.CreateRequestAsync(new GuestServiceRequest
            {
                CheckInId = 17,
                RoomId = 101,
                RoomName = "101",
                GuestName = "Princess Gayatri Devi",
                Category = GuestRequestCategory.Concierge,
                Department = "Concierge",
                Description = "Arrange heritage walk"
            });

            Assert.Equal(first.Id, second.Id);
            Assert.Equal(1, await db.GuestServiceRequests.CountAsync());
            var concierge = await db.ConciergeRequests.SingleAsync();
            Assert.Equal(first.Id, concierge.GuestServiceRequestId);
            Assert.Equal(nameof(ConciergeRequest), first.LinkedEntityType);
            Assert.Equal(concierge.Id, first.LinkedEntityId);
        }
    }

    [Fact]
    public async Task ConciergeCompletion_CompletesLinkedGuestRequest()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var parent = new GuestServiceRequest
            {
                GuestName = "Countess Elena",
                RoomName = "202",
                Category = GuestRequestCategory.Concierge,
                Department = "Concierge",
                Description = "Restaurant reservation",
                DueAt = DateTime.UtcNow.AddMinutes(45)
            };
            db.GuestServiceRequests.Add(parent);
            await db.SaveChangesAsync();

            var service = new ConciergeService(db, NullLogger<ConciergeService>.Instance, audit);
            var child = await service.CreateRequestAsync(new ConciergeRequest
            {
                GuestServiceRequestId = parent.Id,
                GuestName = parent.GuestName,
                RoomName = parent.RoomName,
                Category = "Restaurant",
                Description = "Book terrace dinner"
            });

            var error = await service.CompleteRequestAsync(child.Id, "Terrace table confirmed", "Concierge");

            Assert.Null(error);
            var reloadedParent = await db.GuestServiceRequests.FindAsync(parent.Id);
            Assert.Equal(GuestRequestStatus.Completed, reloadedParent!.Status);
            Assert.Equal("Terrace table confirmed", reloadedParent.ResolutionDetails);
        }
    }

    [Fact]
    public async Task LuggageDelivery_CompletesLinkedGuestRequest()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var parent = new GuestServiceRequest
            {
                GuestName = "Lord Sterling",
                RoomName = "301",
                Category = GuestRequestCategory.Luggage,
                Department = "BellDesk",
                Description = "Deliver bags",
                DueAt = DateTime.UtcNow.AddMinutes(15)
            };
            db.GuestServiceRequests.Add(parent);
            await db.SaveChangesAsync();

            var service = new LuggageService(db, NullLogger<LuggageService>.Instance, audit);
            var luggage = await service.CheckInLuggageAsync(new LuggageRecord
            {
                GuestServiceRequestId = parent.Id,
                GuestName = parent.GuestName,
                RoomName = parent.RoomName,
                BagCount = 2
            }, "BellCaptain");

            await service.MarkInTransitAsync(luggage.Id, "Porter", "BellCaptain");
            await service.MarkDeliveredToRoomAsync(luggage.Id, "Porter", "BellCaptain");

            var reloadedParent = await db.GuestServiceRequests.FindAsync(parent.Id);
            Assert.Equal(GuestRequestStatus.Completed, reloadedParent!.Status);
            Assert.Equal(nameof(LuggageRecord), reloadedParent.LinkedEntityType);
        }
    }

    [Fact]
    public async Task ValetReturnedToGuest_CompletesLinkedGuestRequest_AndMovesToHistory()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var config = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
            var tax = new TaxService();
            var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
            var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
            var service = new ValetParkingService(db, posting, config, NullLogger<ValetParkingService>.Instance, audit);

            var parent = new GuestServiceRequest
            {
                GuestName = "Ambassador Chen",
                RoomName = "404",
                Category = GuestRequestCategory.Valet,
                Department = "Valet",
                Description = "Retrieve vehicle",
                DueAt = DateTime.UtcNow.AddMinutes(15)
            };
            db.GuestServiceRequests.Add(parent);
            await db.SaveChangesAsync();

            var (_, record) = await service.IntakeVehicleAsync(new ValetParkingRecord
            {
                GuestServiceRequestId = parent.Id,
                GuestName = parent.GuestName,
                RoomName = parent.RoomName,
                VehicleNumber = "DL01AB1234"
            }, "Valet");
            Assert.NotNull(record);

            await service.RequestRetrievalAsync(record!.Id, "Guest");
            await service.MarkInTransitAsync(record.Id, "Runner");
            await service.MarkDeliveredToPorchAsync(record.Id, "Runner");
            var error = await service.MarkReturnedToGuestAsync(record.Id, "Runner");

            Assert.Null(error);
            Assert.Empty(await service.GetActiveValetRecordsAsync());
            Assert.Single(await service.GetHistoricalValetRecordsAsync());
            var parentReloaded = await db.GuestServiceRequests.FindAsync(parent.Id);
            Assert.Equal(GuestRequestStatus.Completed, parentReloaded!.Status);
        }
    }

    [Fact]
    public async Task ValetDisabled_RejectsNewIntakeButAllowsExistingVehicleToBeReturned()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var config = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
            var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
            var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
            var service = new ValetParkingService(db, posting, config, NullLogger<ValetParkingService>.Instance, audit);

            var (intakeError, parked) = await service.IntakeVehicleAsync(new ValetParkingRecord
            {
                GuestName = "Existing Guest", VehicleNumber = "DL01SAFE1234"
            });
            Assert.Null(intakeError);
            Assert.NotNull(parked);

            var settings = await config.GetSettingsAsync(1);
            settings.EnableValetParking = false;
            await config.UpdateSettingsAsync(settings);

            var (newIntakeError, rejected) = await service.IntakeVehicleAsync(new ValetParkingRecord
            {
                GuestName = "New Guest", VehicleNumber = "DL01NEW5678"
            });
            Assert.NotNull(newIntakeError);
            Assert.Null(rejected);
            Assert.Equal(1, await db.ValetParkingRecords.CountAsync());

            Assert.Null(await service.RequestRetrievalAsync(parked!.Id));
            Assert.Null(await service.MarkInTransitAsync(parked.Id));
            Assert.Null(await service.MarkDeliveredToPorchAsync(parked.Id));
            Assert.Null(await service.MarkReturnedToGuestAsync(parked.Id));
            Assert.Empty(await service.GetActiveValetRecordsAsync());
            Assert.Equal("ReturnedToGuest", (await db.ValetParkingRecords.SingleAsync()).Status);
        }
    }

    [Fact]
    public async Task Checkout_BlocksWhenValetOrLuggageStillInCustody()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var room = new Room { Name = "501", Floor = 5, Price = 0 };
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var stay = new CheckIn
            {
                GuestName = "Guest Custody",
                RoomId = room.ID,
                CheckInDate = DateTime.UtcNow.Date.AddDays(-1),
                CheckOutDate = DateTime.UtcNow.Date,
                TotalAmount = 0,
                AdvancePaid = 0
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            db.ValetParkingRecords.Add(new ValetParkingRecord
            {
                CheckInId = stay.Id,
                RoomId = room.ID,
                RoomName = room.Name,
                GuestName = stay.GuestName,
                VehicleNumber = "DL01CD9999",
                Status = "Parked"
            });
            await db.SaveChangesAsync();

            var checkout = new CheckOutService(db, new BillingService(db), NullLogger<CheckOutService>.Instance);
            var valetError = await checkout.CheckOutAsync(stay.Id, "FrontDesk");
            Assert.Contains("valet vehicle", valetError);

            db.ValetParkingRecords.RemoveRange(db.ValetParkingRecords);
            db.LuggageRecords.Add(new LuggageRecord
            {
                CheckInId = stay.Id,
                RoomId = room.ID,
                RoomName = room.Name,
                GuestName = stay.GuestName,
                Status = "Stored"
            });
            await db.SaveChangesAsync();

            var luggageError = await checkout.CheckOutAsync(stay.Id, "FrontDesk");
            Assert.Contains("luggage", luggageError);
        }
    }

    [Fact]
    public async Task RoomMove_PropagatesActiveGuestServicesToNewRoom()
    {
        var (db, conn) = await CreateDbAsync();
        await using (conn)
        {
            var current = new Room { Name = "601", Floor = 6, Price = 1000, Status = 1 };
            var target = new Room { Name = "602", Floor = 6, Price = 1000, Status = 1 };
            db.Room.AddRange(current, target);
            await db.SaveChangesAsync();

            db.RoomOperations.Add(new RoomOperation { RoomId = target.ID, CleaningStatus = CleaningStatus.Clean });
            var stay = new CheckIn
            {
                GuestName = "Room Move Guest",
                RoomId = current.ID,
                CheckInDate = DateTime.UtcNow.Date.AddDays(-1),
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
                TotalAmount = 0
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            db.GuestServiceRequests.Add(new GuestServiceRequest { CheckInId = stay.Id, RoomId = current.ID, RoomName = current.Name, GuestName = stay.GuestName, Category = GuestRequestCategory.Concierge, Department = "Concierge", Description = "Open", DueAt = DateTime.UtcNow.AddMinutes(30) });
            db.ConciergeRequests.Add(new ConciergeRequest { StayId = stay.Id, RoomId = current.ID, RoomName = current.Name, GuestName = stay.GuestName, Description = "Open" });
            db.LuggageRecords.Add(new LuggageRecord { CheckInId = stay.Id, RoomId = current.ID, RoomName = current.Name, GuestName = stay.GuestName, Status = "Stored" });
            db.TransportBookings.Add(new TransportBooking { CheckInId = stay.Id, RoomId = current.ID, RoomName = current.Name, GuestName = stay.GuestName, PickupLocation = "Hotel", DropLocation = "Airport", ScheduledDateTime = DateTime.UtcNow.AddHours(2), Status = "Scheduled" });
            db.ValetParkingRecords.Add(new ValetParkingRecord { CheckInId = stay.Id, RoomId = current.ID, RoomName = current.Name, GuestName = stay.GuestName, VehicleNumber = "DL01MOVE", Status = "Parked" });
            await db.SaveChangesAsync();

            var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var availability = new RoomAvailabilityService(db);
            var tax = new TaxService();
            var ledger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
            var service = new RoomUpgradeService(db, availability, ledger, tax, audit, NullLogger<RoomUpgradeService>.Instance);

            var result = await service.ExecuteUpgradeAsync(stay.Id, target.ID, RoomUpgradeType.OperationalMove, "Noise recovery", "DutyManager");

            Assert.True(result.Success, result.ErrorMessage);
            Assert.All(await db.GuestServiceRequests.ToListAsync(), r => Assert.Equal(target.ID, r.RoomId));
            Assert.All(await db.ConciergeRequests.ToListAsync(), r => Assert.Equal(target.ID, r.RoomId));
            Assert.All(await db.LuggageRecords.ToListAsync(), r => Assert.Equal(target.ID, r.RoomId));
            Assert.All(await db.TransportBookings.ToListAsync(), r => Assert.Equal(target.ID, r.RoomId));
            Assert.All(await db.ValetParkingRecords.ToListAsync(), r => Assert.Equal(target.ID, r.RoomId));
        }
    }
}
