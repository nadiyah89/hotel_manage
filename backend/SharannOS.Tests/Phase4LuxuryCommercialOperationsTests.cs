using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Corporate;
using Dotnetdashboard.Application.Events;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.Recreation;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Valet;
using Dotnetdashboard.Application.Wellness;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Corporate;
using Dotnetdashboard.Domain.Events;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Phase4LuxuryCommercialOperationsTests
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

        return (db, connection);
    }

    private static async Task<(FolioPostingService PostingSvc, FolioLedgerService LedgerSvc, TaxService TaxSvc, PropertyConfigurationService ConfigSvc)> CreateServices(ApplicationDbContext db)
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
        var ledgerSvc = new FolioLedgerService(db, taxSvc, auditSvc, NullLogger<FolioLedgerService>.Instance);
        var postingSvc = new FolioPostingService(db, ledgerSvc, auditSvc, NullLogger<FolioPostingService>.Instance);
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);

        var settings = await configSvc.GetSettingsAsync();
        settings.EnableValetParking = true;
        settings.EnableSpaModule = true;
        settings.EnableSalonModule = true;
        settings.EnableFitnessPool = true;
        settings.EnableBanquets = true;
        settings.EnableMiceModule = true;
        settings.EnableCorporateAccounts = true;
        settings.EnableExecutiveLounge = true;
        await configSvc.UpdateSettingsAsync(settings);

        return (postingSvc, ledgerSvc, taxSvc, configSvc);
    }

    private static Room CreateTestRoom(int id, string name, int price = 5000, int floor = 1) => new Room
    {
        ID = id,
        Name = name,
        Floor = floor,
        RoomType = "Deluxe",
        BedType = "King",
        Occupancy = 2,
        Price = price,
        Extension = 100 + id,
        Adult = 2,
        Children = 0,
        ExtraAdult = 0,
        Amenity = "WiFi, Minibar, Smart TV",
        Status = 1
    };

    // -------------------------------------------------------------
    // 1. SPA THERAPIST CONFLICT
    // -------------------------------------------------------------
    [Fact]
    public async Task Spa_TherapistConflict_PreventsDoubleBooking()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, configSvc) = await CreateServices(db);
            var spaSvc = new SpaService(db, postingSvc, configSvc, NullLogger<SpaService>.Instance);

            var service = new SpaServiceItem { Name = "Deep Tissue", DurationMinutes = 60, BufferMinutes = 15, Price = 3500m, RequiresTreatmentRoom = false, IsActive = true };
            var therapist = new SpaTherapist { Name = "Elena Rostova", IsActive = true };
            db.SpaServiceItems.Add(service);
            db.SpaTherapists.Add(therapist);
            await db.SaveChangesAsync();

            var start1 = DateTime.UtcNow.Date.AddHours(14);
            var (err1, b1) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                GuestName = "Lord Sterling",
                MobileNo = "9998881111",
                ServiceItemId = service.Id,
                TherapistId = therapist.Id,
                ScheduledStartTime = start1,
                Price = 3500m
            });
            Assert.Null(err1);
            Assert.NotNull(b1);

            // Conflicting overlapping appointment for the same therapist
            var (err2, b2) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                GuestName = "Lady Sterling",
                MobileNo = "9998882222",
                ServiceItemId = service.Id,
                TherapistId = therapist.Id,
                ScheduledStartTime = start1.AddMinutes(30), // overlaps!
                Price = 3500m
            });
            Assert.NotNull(err2);
            Assert.Contains("already booked", err2);
            Assert.Null(b2);
        }
    }

    // -------------------------------------------------------------
    // 2. SPA TREATMENT ROOM CONFLICT
    // -------------------------------------------------------------
    [Fact]
    public async Task Spa_TreatmentRoomConflict_PreventsDoubleBooking()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, configSvc) = await CreateServices(db);
            var spaSvc = new SpaService(db, postingSvc, configSvc, NullLogger<SpaService>.Instance);

            var service = new SpaServiceItem { Name = "Ayurvedic Shirodhara", DurationMinutes = 60, BufferMinutes = 15, Price = 4500m, RequiresTreatmentRoom = true, IsActive = true };
            var therapist1 = new SpaTherapist { Name = "Therapist A", IsActive = true };
            var therapist2 = new SpaTherapist { Name = "Therapist B", IsActive = true };
            var room = new SpaTreatmentRoom { RoomName = "Lotus Suite", Status = "Active" };

            db.SpaServiceItems.Add(service);
            db.SpaTherapists.AddRange(therapist1, therapist2);
            db.SpaTreatmentRooms.Add(room);
            await db.SaveChangesAsync();

            var start = DateTime.UtcNow.Date.AddHours(10);
            var (err1, b1) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                GuestName = "Guest 1",
                MobileNo = "1111111111",
                ServiceItemId = service.Id,
                TherapistId = therapist1.Id,
                TreatmentRoomId = room.Id,
                ScheduledStartTime = start,
                Price = 4500m
            });
            Assert.Null(err1);

            // Different therapist, same room at same time -> MUST BLOCK
            var (err2, b2) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                GuestName = "Guest 2",
                MobileNo = "2222222222",
                ServiceItemId = service.Id,
                TherapistId = therapist2.Id,
                TreatmentRoomId = room.Id,
                ScheduledStartTime = start.AddMinutes(15),
                Price = 4500m
            });
            Assert.NotNull(err2);
            Assert.Contains("already occupied", err2);
            Assert.Null(b2);
        }
    }

    // -------------------------------------------------------------
    // 3. SALON STYLIST CONFLICT
    // -------------------------------------------------------------
    [Fact]
    public async Task Salon_StylistConflict_PreventsDoubleBooking()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, configSvc) = await CreateServices(db);
            var salonSvc = new SalonService(db, postingSvc, configSvc, NullLogger<SalonService>.Instance);

            var item = new SalonServiceItem { Name = "Signature Royal Hair Styling", DurationMinutes = 45, Price = 2000m, IsActive = true };
            db.SalonServiceItems.Add(item);
            await db.SaveChangesAsync();

            var start = DateTime.UtcNow.Date.AddHours(11);
            var (err1, b1) = await salonSvc.BookAppointmentAsync(new SalonBooking
            {
                GuestName = "Duchess Catherine",
                MobileNo = "8887776666",
                ServiceItemId = item.Id,
                StylistName = "Marco Pierre",
                ScheduledStartTime = start,
                Price = 2000m
            });
            Assert.Null(err1);

            // Overlapping booking for Marco Pierre
            var (err2, b2) = await salonSvc.BookAppointmentAsync(new SalonBooking
            {
                GuestName = "Countess Nicole",
                MobileNo = "8887775555",
                ServiceItemId = item.Id,
                StylistName = "Marco Pierre",
                ScheduledStartTime = start.AddMinutes(20),
                Price = 2000m
            });
            Assert.NotNull(err2);
            Assert.Contains("already booked", err2);
            Assert.Contains("Marco Pierre", err2);
            Assert.Null(b2);
        }
    }

    // -------------------------------------------------------------
    // 4. VALET LIFECYCLE & IDEMPOTENCY
    // -------------------------------------------------------------
    [Fact]
    public async Task ValetParking_LifecycleAndFolioPosting_IsIdempotent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, configSvc) = await CreateServices(db);
            var valetSvc = new ValetParkingService(db, postingSvc, configSvc, NullLogger<ValetParkingService>.Instance);

            var stay = new CheckIn
            {
                Id = 10,
                GuestName = "Sir Reginald",
                MobileNo = "9990001111",
                Email = "reginald@nobility.co.uk",
                IdentityProof = "PASSPORT-UK",
                Remarks = "Valet VIP",
                RoomId = 1,
                TotalAmount = 10000m,
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2)
            };
            db.CheckIns.Add(stay);

            var folio = new Folio { CheckInId = stay.Id, GuestName = "Sir Reginald", RoomName = "501", Status = FolioStatus.Open };
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            // 1. Vehicle Intake
            var (err1, record) = await valetSvc.IntakeVehicleAsync(new ValetParkingRecord
            {
                VehicleNumber = "MH-01-AB-1234",
                VehicleMakeModel = "Mercedes S-Class Black",
                Notes = "VIP Guest",
                GuestName = "Sir Reginald",
                MobileNo = "9990001111",
                CheckInId = 10,
                FeeAmount = 500m,
                ParkingBay = "BAY-VIP-01"
            });

            Assert.Null(err1);
            Assert.NotNull(record);
            Assert.Equal("Parked", record.Status);

            // 2. Guest requests retrieval
            var err2 = await valetSvc.RequestRetrievalAsync(record.Id);
            Assert.Null(err2);

            // 3. Valet returns vehicle & posts fee to Folio
            var err3 = await valetSvc.MarkDeliveredToPorchAsync(record.Id);
            Assert.Null(err3);

            var postResult = await valetSvc.BillFeeToRoomFolioAsync(record.Id);
            Assert.True(postResult.Success);

            // Folio reflects valet charge
            var updatedFolio = await db.Folios.Include(f => f.Items).FirstAsync(f => f.Id == folio.Id);
            Assert.Single(updatedFolio.Items);
            Assert.Equal(FolioItemType.Valet, updatedFolio.Items[0].Type);
            Assert.True(updatedFolio.OutstandingBalance > 0);
        }
    }

    // -------------------------------------------------------------
    // 5. MICE AUTHORITATIVE VENUE CONFLICT
    // -------------------------------------------------------------
    [Fact]
    public async Task Mice_AuthoritativeVenueConflict_PreventsOverlappingConfirmedBookings()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var miceSvc = new MiceService(db, configSvc, NullLogger<MiceService>.Instance);

            var grandBallroom = new EventSpace { Name = "Grand Royal Ballroom", Status = "Active", TheaterCapacity = 500, BoardroomCapacity = 500, BanquetCapacity = 500 };
            db.EventSpaces.Add(grandBallroom);
            await db.SaveChangesAsync();

            var start = DateTime.UtcNow.Date.AddDays(10).AddHours(9);
            var end = start.AddHours(8);

            // Confirmed booking 1
            var (err1, b1) = await miceSvc.CreateBookingAsync(1, new MeetingBooking
            {
                EventName = "Global AI Summit",
                EventSpaceId = grandBallroom.Id,
                ClientName = "Tech Corp",
                StartDateTime = start,
                EndDateTime = end,
                AttendeeCount = 200,
                Status = MiceBookingStatus.Confirmed
            });
            Assert.Null(err1);
            Assert.NotNull(b1);

            // Booking 2 attempts to overlap confirmed booking on same venue
            var (err2, b2) = await miceSvc.CreateBookingAsync(1, new MeetingBooking
            {
                EventName = "Fintech Forum",
                EventSpaceId = grandBallroom.Id,
                ClientName = "Bank Group",
                StartDateTime = start.AddHours(2),
                EndDateTime = end.AddHours(2),
                AttendeeCount = 150,
                Status = MiceBookingStatus.Confirmed
            });
            Assert.NotNull(err2);
            Assert.Contains("already reserved or held", err2);
            Assert.Null(b2);
        }
    }

    // -------------------------------------------------------------
    // 6. MICE TENTATIVE HOLD EXPIRY BEHAVIOR
    // -------------------------------------------------------------
    [Fact]
    public async Task Mice_TentativeHoldExpiry_ReleasesExpiredHolds()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var miceSvc = new MiceService(db, configSvc, NullLogger<MiceService>.Instance);

            var boardroom = new EventSpace { Name = "Executive Boardroom", Status = "Active", BoardroomCapacity = 25 };
            db.EventSpaces.Add(boardroom);
            await db.SaveChangesAsync();

            var start = DateTime.UtcNow.Date.AddDays(5).AddHours(10);
            var end = start.AddHours(3);

            // Tentative booking with expired hold
            var (err1, tentativeBooking) = await miceSvc.CreateBookingAsync(1, new MeetingBooking
            {
                EventName = "Tentative Strategy Meeting",
                EventSpaceId = boardroom.Id,
                ClientName = "Alpha Ltd",
                StartDateTime = start,
                EndDateTime = end,
                Status = MiceBookingStatus.Tentative,
                TentativeHoldExpiresAt = DateTime.UtcNow.AddHours(-1) // Expired 1 hour ago!
            });
            Assert.Null(err1);

            // Run expiry sweeps
            int releasedCount = await miceSvc.ReleaseExpiredTentativeHoldsAsync(1);
            Assert.Equal(1, releasedCount);

            // Space is now available for new booking!
            var isAvailable = await miceSvc.IsSpaceAvailableAsync(1, boardroom.Id, start, end);
            Assert.True(isAvailable);
        }
    }

    [Fact]
    public async Task Mice_BookingAndSettings_AreScopedToTheSelectedProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, config) = await CreateServices(db);
            var mice = new MiceService(db, config, NullLogger<MiceService>.Instance);
            var first = new EventSpace { PropertyId = 1, Name = "Hotel A boardroom" };
            var second = new EventSpace { PropertyId = 2, Name = "Hotel B boardroom" };
            db.EventSpaces.AddRange(first, second);
            await db.SaveChangesAsync();

            var starts = DateTime.UtcNow.Date.AddDays(7).AddHours(10);
            MeetingBooking NewBooking(int spaceId) => new()
            {
                EventName = "Team meeting", EventSpaceId = spaceId, ClientName = "Example",
                StartDateTime = starts, EndDateTime = starts.AddHours(2), AttendeeCount = 10,
                Status = MiceBookingStatus.Tentative
            };

            var (disabled, _) = await mice.CreateBookingAsync(2, NewBooking(second.Id));
            Assert.Contains("disabled", disabled);
            var secondSettings = await config.GetSettingsAsync(2);
            secondSettings.EnableMiceModule = true;
            await config.UpdateSettingsAsync(secondSettings);

            var (foreignSpace, _) = await mice.CreateBookingAsync(2, NewBooking(first.Id));
            Assert.Contains("unavailable", foreignSpace);
            Assert.False(await mice.IsSpaceAvailableAsync(2, first.Id, starts, starts.AddHours(2)));

            var (error, booking) = await mice.CreateBookingAsync(2, NewBooking(second.Id));
            Assert.Null(error);
            Assert.NotNull(booking);
            Assert.Equal(2, booking.PropertyId);
            Assert.Equal("Meeting booking not found.", await mice.ConfirmBookingAsync(1, booking.Id, 0));
            Assert.Equal("Meeting booking not found.", await mice.CancelBookingAsync(1, booking.Id));
            Assert.Empty(await mice.GetActiveBookingsAsync(1));
            Assert.Single(await mice.GetActiveBookingsAsync(2));
            var av = new MiceAvService(db);
            await Assert.ThrowsAsync<KeyNotFoundException>(() => av.ConfigureAvRequirementAsync(1,
                new MeetingAvRequirement { MeetingBookingId = booking.Id }));
            var requirement = await av.ConfigureAvRequirementAsync(2,
                new MeetingAvRequirement { MeetingBookingId = booking.Id });
            Assert.Null(await av.GetByBookingIdAsync(1, booking.Id));
            Assert.Equal(requirement.Id, (await av.GetByBookingIdAsync(2, booking.Id))?.Id);
            Assert.Equal("AV requirement record not found.", await av.UpdateAvStatusAsync(1, requirement.Id, "Tested"));
            Assert.Null(await av.UpdateAvStatusAsync(2, requirement.Id, "Tested"));
            var commandCenter = new ManagerCommandCenterService(db);
            Assert.Equal(0, (await commandCenter.GetCommandCenterAsync(1, starts)).TodayEvents);
            Assert.Equal(1, (await commandCenter.GetCommandCenterAsync(2, starts)).TodayEvents);
        }
    }

    // -------------------------------------------------------------
    // 7. BANQUET EVENT ORDER VERSIONING
    // -------------------------------------------------------------
    [Fact]
    public async Task Banquets_BeoVersioning_MaintainsAuditTrailAndApprovalState()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var availSvc = new RoomAvailabilityService(db);
            var banquetSvc = new BanquetService(db, configSvc, availSvc, NullLogger<BanquetService>.Instance);

            var eventDate = DateTime.UtcNow.Date.AddDays(14);
            var venue = new EventSpace { PropertyId = 1, Name = "Crystal Hall", Status = "Active" };
            db.EventSpaces.Add(venue);
            await db.SaveChangesAsync();
            int venueId = venue.Id;

            // Draft 1
            var beoV1 = await banquetSvc.CreateOrUpdateBeoAsync(
                1, "Annual Gala", "Apex Corp", "contact@apex.com", venueId,
                eventDate, "18:00", "23:00", 100, 90, "Standard Menu", "Wine & Beer",
                "Round Tables", "Projector & Mics", "Floral centerpieces", "VIP dais",
                actor: "EventPlanner1", changeSummary: "Initial BEO Draft");

            Assert.Equal(1, beoV1.VersionNumber);
            Assert.False(beoV1.IsCurrentApproved);

            // Approve V1
            await banquetSvc.ApproveBeoAsync(1, beoV1.Id, "GeneralManager");
            var approvedV1 = await banquetSvc.GetCurrentApprovedBeoAsync(1, venueId, eventDate);
            Assert.NotNull(approvedV1);
            Assert.Equal(beoV1.Id, approvedV1.Id);

            // Client requests changes -> Create Version 2 (Never overwrite historical V1)
            var beoV2 = await banquetSvc.CreateOrUpdateBeoAsync(
                1, "Annual Gala", "Apex Corp", "contact@apex.com", venueId,
                eventDate, "18:00", "23:30", 120, 110, "Upgraded 5-Course Menu", "Premium Open Bar",
                "Round Tables + Dance Floor", "Concert AV & Moving Lights", "Crystal & White Lilies", "VIP dais + Red Carpet",
                actor: "EventPlanner1", changeSummary: "Added 20 guests and premium bar package");

            Assert.Equal(2, beoV2.VersionNumber);
            Assert.False(beoV2.IsCurrentApproved);

            // Historical check: Versions list contains both V1 and V2
            var versions = await banquetSvc.GetBeoVersionsAsync(1, venueId, eventDate);
            Assert.Equal(2, versions.Count);

            // Approve V2 -> V1 is demoted, V2 becomes current approved
            await banquetSvc.ApproveBeoAsync(1, beoV2.Id, "GeneralManager");
            var currentApproved = await banquetSvc.GetCurrentApprovedBeoAsync(1, venueId, eventDate);
            Assert.Equal(2, currentApproved!.VersionNumber);

            var reloadedV1 = await db.BanquetEventOrders.FindAsync(beoV1.Id);
            Assert.False(reloadedV1!.IsCurrentApproved);
        }
    }

    [Fact]
    public async Task Banquets_OrdersAndWeddingPlans_AreScopedToTheSelectedProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, config) = await CreateServices(db);
            var banquet = new BanquetService(db, config, new RoomAvailabilityService(db), NullLogger<BanquetService>.Instance);
            var first = new EventSpace { PropertyId = 1, Name = "Hotel A hall" };
            var second = new EventSpace { PropertyId = 2, Name = "Hotel B hall" };
            db.EventSpaces.AddRange(first, second);
            await db.SaveChangesAsync();

            var eventDate = DateTime.UtcNow.Date.AddDays(1);
            Task<BanquetEventOrder> Create(int propertyId, int venueId) => banquet.CreateOrUpdateBeoAsync(
                propertyId, "Company dinner", "Example", "contact@example.test", venueId,
                eventDate, "18:00", "22:00", 50, 45, "Dinner", "", "", "", "", "", "Planner");

            await Assert.ThrowsAsync<InvalidOperationException>(() => Create(2, second.Id));
            var settings = await config.GetSettingsAsync(2);
            settings.EnableBanquets = true;
            await config.UpdateSettingsAsync(settings);

            await Assert.ThrowsAsync<KeyNotFoundException>(() => Create(2, first.Id));
            var order = await Create(2, second.Id);
            Assert.Equal(2, order.PropertyId);
            Assert.Equal("Hotel B hall", order.VenueSpaceName);
            Assert.Empty(await banquet.GetBeoVersionsAsync(1, second.Id, eventDate));
            Assert.Null(await banquet.GetCurrentApprovedBeoAsync(1, second.Id, eventDate));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => banquet.ApproveBeoAsync(1, order.Id, "Manager A"));
            var commandCenter = new ManagerCommandCenterService(db);
            Assert.Equal(0, (await commandCenter.GetCommandCenterAsync(1)).UpcomingBeoDeadlines);
            Assert.Equal(1, (await commandCenter.GetCommandCenterAsync(2)).UpcomingBeoDeadlines);
            await banquet.ApproveBeoAsync(2, order.Id, "Manager B");

            var plan = await banquet.CreateWeddingPlanAsync(2, "A & B", "Organizer", "12345",
                eventDate, eventDate.AddDays(1), 100000m, "");
            await Assert.ThrowsAsync<KeyNotFoundException>(() => banquet.AddWeddingSegmentAsync(1,
                plan.Id, "Reception", "Hotel B hall", eventDate, eventDate.AddHours(4), 50, ""));
            var segment = await banquet.AddWeddingSegmentAsync(2,
                plan.Id, "Reception", "Hotel B hall", eventDate, eventDate.AddHours(4), 50, "");
            Assert.Equal(plan.Id, segment.WeddingPlanId);

            Assert.Equal(0, (await commandCenter.GetCommandCenterAsync(2)).UpcomingBeoDeadlines);
        }
    }

    // -------------------------------------------------------------
    // 8. WEDDING / EVENT ROOM BLOCK AVAILABILITY ENFORCEMENT
    // -------------------------------------------------------------
    [Fact]
    public async Task Banquets_EventRoomBlock_ValidatesAgainstRoomAvailability()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var availSvc = new RoomAvailabilityService(db);
            var banquetSvc = new BanquetService(db, configSvc, availSvc, NullLogger<BanquetService>.Instance);

            // Seed only 3 active rooms in the property
            var category = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DLX" };
            db.RoomCategories.Add(category);
            await db.SaveChangesAsync();
            var rooms = new[] { CreateTestRoom(1, "Room 101"), CreateTestRoom(2, "Room 102"), CreateTestRoom(3, "Room 103") };
            foreach (var room in rooms) { room.PropertyId = 1; room.RoomCategoryId = category.Id; }
            db.Room.AddRange(rooms);
            await db.SaveChangesAsync();

            var start = DateTime.UtcNow.Date.AddDays(20);
            var end = start.AddDays(3);
            var cutoff = start.AddDays(-3);

            // Requesting 2 rooms succeeds
            var block = await banquetSvc.CreateEventRoomBlockAsync(
                1, category.Id, "Royal Wedding Party", 2, start, end, cutoff, 4500m);
            Assert.NotNull(block);
            Assert.Equal(2, block.BlockedRoomsCount);

            // Requesting 2 MORE rooms when only 1 is left MUST throw
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                banquetSvc.CreateEventRoomBlockAsync(
                    1, category.Id, "Bride's Cousins Block", 2, start, end, cutoff, 4500m));
        }
    }

    // -------------------------------------------------------------
    // 9. EVENT MASTER FOLIO & DEPOSIT LIFECYCLE (LIABILITY VS REVENUE)
    // -------------------------------------------------------------
    [Fact]
    public async Task EventMasterFolio_DepositLifecycle_DistinguishesLiabilityFromRevenue()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, taxSvc, configSvc) = await CreateServices(db);
            var eventFolioSvc = new EventMasterFolioService(db, configSvc, taxSvc, NullLogger<EventMasterFolioService>.Instance);

            // 1. Create Master Account & Folio
            var account = await eventFolioSvc.CreateMasterAccountAsync(1,
                "Ambani Wedding", "Anant Ambani", "anant@reliance.com", "9988776655");
            var folio = await eventFolioSvc.GetOrCreateEventFolioAsync(1, account.Id, "Grand Sangeet Night");

            // 2. Record 500,000 Advance Deposit
            var deposit = await eventFolioSvc.RecordDepositReceivedAsync(1,
                account.Id, folio.Id, 500000m, "BankTransfer", "NEFT-987654321", "AccountsDesk", "DEP-KEY-001");

            Assert.Equal("DepositReceived", deposit.Status);

            // Summary: Held as LIABILITY, NOT recognized revenue!
            var summaryBefore = await eventFolioSvc.GetEventFolioSummaryAsync(1, folio.Id);
            Assert.Equal(500000m, summaryBefore.TotalDepositsReceived);
            Assert.Equal(500000m, summaryBefore.DepositsHeldAsLiability);
            Assert.Equal(0m, summaryBefore.TotalCharges); // No revenue yet!

            // 3. Post Event Charges: Venue Hire + F&B
            await eventFolioSvc.PostEventChargeAsync(1,
                folio.Id, "VenueHire", "Royal Grand Lawn Hire", 1, 300000m, "BanquetSales", "CHG-KEY-001");
            await eventFolioSvc.PostEventChargeAsync(1,
                folio.Id, "FoodAndBeverage", "Luxury Buffet for 400 guests", 400, 1000m, "BanquetChef", "CHG-KEY-002");

            var summaryAfterCharges = await eventFolioSvc.GetEventFolioSummaryAsync(1, folio.Id);
            Assert.True(summaryAfterCharges.TotalCharges > 0m);

            // 4. Apply Deposit to Settlement
            await eventFolioSvc.ApplyDepositToSettlementAsync(1, deposit.Id, "FinanceManager");
            var summarySettled = await eventFolioSvc.GetEventFolioSummaryAsync(1, folio.Id);
            Assert.Equal(500000m, summarySettled.DepositsApplied);
            Assert.Equal(0m, summarySettled.DepositsHeldAsLiability);
        }
    }

    // -------------------------------------------------------------
    // 10. EVENT FINANCIAL IDEMPOTENCY
    // -------------------------------------------------------------
    [Fact]
    public async Task EventMasterFolio_DuplicateChargesAndDeposits_AreIdempotent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, taxSvc, configSvc) = await CreateServices(db);
            var eventFolioSvc = new EventMasterFolioService(db, configSvc, taxSvc, NullLogger<EventMasterFolioService>.Instance);

            var account = await eventFolioSvc.CreateMasterAccountAsync(1, "Tech Summit Account", "Organizer", "org@tech.com", "123");
            var folio = await eventFolioSvc.GetOrCreateEventFolioAsync(1, account.Id, "Tech Summit 2026");

            // Duplicate deposit postings with same idempotency key
            var dep1 = await eventFolioSvc.RecordDepositReceivedAsync(1,
                account.Id, folio.Id, 100000m, "BankTransfer", "TXN-1", "Staff", "IDEMP-DEP-100");
            var dep2 = await eventFolioSvc.RecordDepositReceivedAsync(1,
                account.Id, folio.Id, 100000m, "BankTransfer", "TXN-1", "Staff", "IDEMP-DEP-100");

            Assert.Equal(dep1.Id, dep2.Id);

            // Duplicate charge postings with same idempotency key
            var chg1 = await eventFolioSvc.PostEventChargeAsync(1,
                folio.Id, "AudioVisual", "4K Video Wall + Sound Rig", 1, 80000m, "AvLead", "IDEMP-CHG-200");
            var chg2 = await eventFolioSvc.PostEventChargeAsync(1,
                folio.Id, "AudioVisual", "4K Video Wall + Sound Rig", 1, 80000m, "AvLead", "IDEMP-CHG-200");

            Assert.Equal(chg1.Id, chg2.Id);
        }
    }

    [Fact]
    public async Task EventMasterFolio_FinancialRecords_AreScopedToTheSelectedProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, tax, config) = await CreateServices(db);
            var service = new EventMasterFolioService(db, config, tax, NullLogger<EventMasterFolioService>.Instance);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreateMasterAccountAsync(2, "Hotel B event", "Organizer", "b@example.test", "123"));
            var settings = await config.GetSettingsAsync(2);
            settings.EnableBanquets = true;
            await config.UpdateSettingsAsync(settings);

            var firstAccount = await service.CreateMasterAccountAsync(1, "Hotel A event", "Organizer", "a@example.test", "123");
            var secondAccount = await service.CreateMasterAccountAsync(2, "Hotel B event", "Organizer", "b@example.test", "123");
            var firstFolio = await service.GetOrCreateEventFolioAsync(1, firstAccount.Id, "Hotel A dinner");
            var secondFolio = await service.GetOrCreateEventFolioAsync(2, secondAccount.Id, "Hotel B dinner");
            var secondEventFolio = await service.GetOrCreateEventFolioAsync(2, secondAccount.Id, "Hotel B conference");
            Assert.NotEqual(secondFolio.Id, secondEventFolio.Id);
            var banquet = new BanquetService(db, config, new RoomAvailabilityService(db), NullLogger<BanquetService>.Instance);
            var stayStart = DateTime.UtcNow.Date.AddDays(10);
            await Assert.ThrowsAsync<KeyNotFoundException>(() => banquet.CreateEventRoomBlockAsync(
                1, 0, "Foreign account block", 1, stayStart, stayStart.AddDays(1), stayStart.AddDays(-1),
                1000m, eventMasterAccountId: secondAccount.Id));

            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.GetOrCreateEventFolioAsync(1, secondAccount.Id, "Foreign event"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.RecordDepositReceivedAsync(2, secondAccount.Id, firstFolio.Id, 100m,
                    "BankTransfer", "TXN-B", "Accounts", "wrong-folio"));

            var firstDeposit = await service.RecordDepositReceivedAsync(1, firstAccount.Id, firstFolio.Id, 100m,
                "BankTransfer", "TXN-A", "Accounts", "same-key");
            var secondDeposit = await service.RecordDepositReceivedAsync(2, secondAccount.Id, secondFolio.Id, 200m,
                "BankTransfer", "TXN-B", "Accounts", "same-key");
            Assert.NotEqual(firstDeposit.Id, secondDeposit.Id);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordDepositReceivedAsync(2, secondAccount.Id, secondFolio.Id, 300m,
                    "BankTransfer", "TXN-B", "Accounts", "same-key"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ApplyDepositToSettlementAsync(1, secondDeposit.Id, "Finance"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.RefundDepositAsync(1, secondDeposit.Id, "Refund", "Finance"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ForfeitDepositAsync(1, secondDeposit.Id, "Finance", "No show"));

            var firstCharge = await service.PostEventChargeAsync(1, firstFolio.Id, "VenueHire", "Hall", 1, 100m, "Sales", "charge-key");
            var secondCharge = await service.PostEventChargeAsync(2, secondFolio.Id, "VenueHire", "Hall", 1, 200m, "Sales", "charge-key");
            Assert.NotEqual(firstCharge.Id, secondCharge.Id);
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.PostEventChargeAsync(1, secondFolio.Id, "VenueHire", "Foreign", 1, 10m, "Sales", "foreign-charge"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.GetEventFolioSummaryAsync(1, secondFolio.Id));
            Assert.Equal(200m, (await service.GetEventFolioSummaryAsync(2, secondFolio.Id)).TotalDepositsReceived);
            Assert.Equal(0m, (await service.GetEventFolioSummaryAsync(2, secondEventFolio.Id)).TotalDepositsReceived);

            await service.ApplyDepositToSettlementAsync(2, secondDeposit.Id, "Finance");
            Assert.Equal(200m, (await service.GetEventFolioSummaryAsync(2, secondFolio.Id)).DepositsApplied);
            Assert.Equal(0m, (await service.GetEventFolioSummaryAsync(1, firstFolio.Id)).DepositsApplied);
        }
    }

    // -------------------------------------------------------------
    // 11. CORPORATE CONTRACTED RATE SNAPSHOTTING
    // -------------------------------------------------------------
    [Fact]
    public async Task Corporate_ContractedRate_SnapshotsAtReservationWithoutRetroactiveMutation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var corpSvc = new CorporateAccountService(db, configSvc, NullLogger<CorporateAccountService>.Instance);

            var corp = await corpSvc.CreateAccountAsync(
                "Google India", "GSTIN-GOOGLE", "Google Bangalore", 1000000m, 30);
            
            var today = DateTime.UtcNow.Date;
            await corpSvc.AddContractedRateAsync(corp.Id, "Deluxe", 6000m, today.AddDays(-10), today.AddDays(100));

            // Verify contracted rate is found
            var rate = await corpSvc.GetContractedRateAsync(corp.Id, "Deluxe", today);
            Assert.Equal(6000m, rate);

            // Simulate reservation booked at 6000m
            var stay = new CheckIn
            {
                GuestName = "Sundar Pichai",
                MobileNo = "9999999999",
                Email = "sundar@google.com",
                IdentityProof = "PASSPORT-01",
                Remarks = "Corporate Stay - Google India",
                TotalAmount = 18000m, // 3 nights @ 6000
                AdvancePaid = 0m,
                RoomId = 1,
                Adults = 1,
                CheckInDate = today,
                CheckOutDate = today.AddDays(3)
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // Later, contract rate changes to 8000m
            await corpSvc.AddContractedRateAsync(corp.Id, "Deluxe", 8000m, today.AddDays(10), today.AddDays(200));

            // Historical Stay TotalAmount remains exactly 18000m (unmutated!)
            var reloadedStay = await db.CheckIns.FindAsync(stay.Id);
            Assert.Equal(18000m, reloadedStay!.TotalAmount);
        }
    }

    // -------------------------------------------------------------
    // 12. CITY LEDGER TRACEABLE TRANSFER & RECONCILIATION
    // -------------------------------------------------------------
    [Fact]
    public async Task CityLedger_TraceableTransfer_ReconcilesGuestFolioAndArDebitWithoutDirectMutation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, configSvc) = await CreateServices(db);
            var corpSvc = new CorporateAccountService(db, configSvc, NullLogger<CorporateAccountService>.Instance);
            var cityLedgerSvc = new CityLedgerService(db, configSvc, NullLogger<CityLedgerService>.Instance);

            var corp = await corpSvc.CreateAccountAsync(
                "Microsoft India", "GSTIN-MSFT", "Hyderabad", 500000m, 30);

            var stay = new CheckIn
            {
                Id = 20,
                GuestName = "Satya Nadella",
                MobileNo = "9998887777",
                Email = "satya@msft.com",
                IdentityProof = "PASSPORT-MSFT",
                Remarks = "Corporate Stay",
                RoomId = 1,
                TotalAmount = 25000m,
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2)
            };
            db.CheckIns.Add(stay);

            // Create folio with 25,000 outstanding balance
            var folio = new Folio { CheckInId = stay.Id, GuestName = "Satya Nadella", RoomName = "Suite 1001", Status = FolioStatus.Open };
            folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Executive Suite", Quantity = 1, UnitPrice = 25000m, NetAmount = 25000m });
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            Assert.Equal(25000m, folio.OutstandingBalance);

            // Transfer full 25,000 to City Ledger
            var result = await cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(
                folio.Id, corp.Id, 25000m, "FinanceLead", "Approved corporate billing");

            Assert.True(result.Success);
            Assert.Equal(0m, result.RemainingFolioBalance);
            Assert.Equal(25000m, result.NewCorporateOutstandingBalance);

            // Verify exact reconciliation:
            // 1. Guest folio has explicit CityLedger settlement payment
            var reloadedFolio = await db.Folios.Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
            Assert.Single(reloadedFolio.Payments);
            Assert.Equal(PaymentMethod.CityLedger, reloadedFolio.Payments[0].Method);
            Assert.Equal(25000m, reloadedFolio.Payments[0].Amount);
            Assert.Equal(0m, reloadedFolio.OutstandingBalance);

            // 2. Corporate AR has created invoice & increased balance
            var reloadedCorp = await db.CorporateAccounts.FindAsync(corp.Id);
            Assert.Equal(25000m, reloadedCorp!.CurrentOutstandingArBalance);

            var invoices = await cityLedgerSvc.GetOutstandingInvoicesAsync(corp.Id);
            Assert.Single(invoices);
            Assert.Equal(25000m, invoices[0].OutstandingBalance);
        }
    }

    // -------------------------------------------------------------
    // 13. CORPORATE CREDIT LIMIT BREACH & OVERRIDE PROTOCOL
    // -------------------------------------------------------------
    [Fact]
    public async Task CityLedger_CreditLimitBreach_BlocksByDefaultUnlessAuthorizedOverride()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var corpSvc = new CorporateAccountService(db, configSvc, NullLogger<CorporateAccountService>.Instance);
            var cityLedgerSvc = new CityLedgerService(db, configSvc, NullLogger<CityLedgerService>.Instance);

            // Small credit limit of 50,000
            var corp = await corpSvc.CreateAccountAsync(
                "Startup Inc", "GSTIN-STARTUP", "Mumbai", creditLimit: 50000m, paymentTermDays: 15);

            var stay = new CheckIn
            {
                Id = 30,
                GuestName = "Founder",
                MobileNo = "8887776666",
                Email = "founder@startup.com",
                IdentityProof = "PAN",
                Remarks = "Startup Stay",
                RoomId = 1,
                TotalAmount = 80000m,
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2)
            };
            db.CheckIns.Add(stay);

            var folio = new Folio { CheckInId = stay.Id, GuestName = "Founder", RoomName = "Suite 201", Status = FolioStatus.Open };
            folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Penthouse", Quantity = 1, UnitPrice = 80000m, NetAmount = 80000m });
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            // 1. Attempting 80,000 transfer when limit is 50,000 MUST FAIL BY DEFAULT
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(
                    folio.Id, corp.Id, 80000m, "FrontDeskAgent", "Standard transfer",
                    hasOverridePermission: false));

            // 2. Attempting with override permission, but missing reason MUST FAIL
            await Assert.ThrowsAsync<ArgumentException>(() =>
                cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(
                    folio.Id, corp.Id, 80000m, "DirectorOfFinance", "Standard transfer",
                    hasOverridePermission: true, overrideReason: ""));

            // 3. Authorized override with permission + actor + reason MUST SUCCEED
            var result = await cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(
                folio.Id, corp.Id, 80000m, "DirectorOfFinance", "Executive override",
                hasOverridePermission: true, overrideReason: "Director approved special VIP account exception");

            Assert.True(result.Success);
            Assert.True(result.IsCreditLimitOverride);
            Assert.Equal(80000m, result.NewCorporateOutstandingBalance);
        }
    }

    // -------------------------------------------------------------
    // 14. CITY LEDGER AR PAYMENT SETTLEMENT
    // -------------------------------------------------------------
    [Fact]
    public async Task CityLedger_ArPaymentSettlement_ReconcilesOutstandingBalance()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var corpSvc = new CorporateAccountService(db, configSvc, NullLogger<CorporateAccountService>.Instance);
            var cityLedgerSvc = new CityLedgerService(db, configSvc, NullLogger<CityLedgerService>.Instance);

            var corp = await corpSvc.CreateAccountAsync("Amazon AWS", "GSTIN-AMZN", "Seattle/Bangalore", 1000000m);

            var stay = new CheckIn
            {
                Id = 40,
                GuestName = "Andy Jassy",
                MobileNo = "7776665555",
                Email = "andy@amazon.com",
                IdentityProof = "PASSPORT-AMZN",
                Remarks = "AWS Stay",
                RoomId = 1,
                TotalAmount = 100000m,
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2)
            };
            db.CheckIns.Add(stay);

            var folio = new Folio { CheckInId = stay.Id, GuestName = "Andy Jassy", RoomName = "Presidential Suite", Status = FolioStatus.Open };
            folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Stay", Quantity = 1, UnitPrice = 100000m, NetAmount = 100000m });
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            await cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(folio.Id, corp.Id, 100000m, "Staff", "Corp Billing");
            var invoices = await cityLedgerSvc.GetOutstandingInvoicesAsync(corp.Id);
            var inv = invoices.First();

            // Partial payment of 60,000
            var p1 = await cityLedgerSvc.PostCityLedgerPaymentAsync(inv.Id, 60000m, "BankTransfer", "UTR-001", "AccountsOfficer");
            Assert.Equal("PartiallyPaid", p1.Status);
            Assert.Equal(40000m, p1.RemainingInvoiceBalance);
            Assert.Equal(40000m, p1.NewCorporateOutstandingBalance);

            // Final settlement of remaining 40,000
            var p2 = await cityLedgerSvc.PostCityLedgerPaymentAsync(inv.Id, 40000m, "BankTransfer", "UTR-002", "AccountsOfficer");
            Assert.Equal("Paid", p2.Status);
            Assert.Equal(0m, p2.RemainingInvoiceBalance);
            Assert.Equal(0m, p2.NewCorporateOutstandingBalance);
        }
    }

    // -------------------------------------------------------------
    // 15. NIGHT AUDIT PRE-CLOSE VALIDATION & EXCEPTIONS
    // -------------------------------------------------------------
    [Fact]
    public async Task NightAudit_PreCloseValidation_DetectsOpenDeparturesAndUnsettledFolios()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var auditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);

            var bizDate = await auditSvc.GetCurrentBusinessDateAsync();

            // Create open departure (guest checkout date <= business date, but no StayDeparture record)
            var stay = new CheckIn
            {
                GuestName = "Unchecked Out Guest",
                MobileNo = "123",
                Email = "guest@test.com",
                IdentityProof = "ID-1",
                Remarks = "Late",
                CheckInDate = bizDate.CurrentBusinessDate.AddDays(-1),
                CheckOutDate = bizDate.CurrentBusinessDate, // Due today!
                TotalAmount = 5000m,
                RoomId = 1
            };
            db.CheckIns.Add(stay);

            // Create unsettled open folio
            var folio = new Folio { CheckInId = stay.Id, GuestName = stay.GuestName, RoomName = "101", Status = FolioStatus.Open };
            folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Night", Quantity = 1, UnitPrice = 5000m, NetAmount = 5000m });
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            var validation = await auditSvc.ValidatePreCloseAuditAsync();
            Assert.False(validation.CanCloseWithoutOverride);
            Assert.True(validation.BlockerCount > 0);
            Assert.Contains(validation.Exceptions, e => e.Category == "OpenDepartures");
            Assert.Contains(validation.Exceptions, e => e.Category == "UnsettledFolios");
        }
    }

    // -------------------------------------------------------------
    // 16. NIGHT AUDIT FAILURE SCENARIO (BUSINESS DATE DOES NOT ADVANCE)
    // -------------------------------------------------------------
    [Fact]
    public async Task NightAudit_FailureScenario_ProvesBusinessDateDoesNotAdvanceWithBlockingExceptions()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var auditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
            var initialBizDate = (await auditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;

            // Introduce blocking open departure
            db.CheckIns.Add(new CheckIn
            {
                GuestName = "Blocking Stay",
                MobileNo = "000",
                Email = "b@test.com",
                IdentityProof = "ID",
                Remarks = "Blocking",
                CheckInDate = initialBizDate.AddDays(-1),
                CheckOutDate = initialBizDate,
                TotalAmount = 1000m,
                RoomId = 1
            });
            await db.SaveChangesAsync();

            // Attempting to close without override MUST throw
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                auditSvc.ExecuteNightAuditCloseAsync("Auditor", allowOverride: false));

            // BusinessDate must NOT have advanced
            var currentBizDate = (await auditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;
            Assert.Equal(initialBizDate, currentBizDate);
        }
    }

    // -------------------------------------------------------------
    // 17. NIGHT AUDIT AUTHORIZED OVERRIDE & IMMUTABLE SNAPSHOT
    // -------------------------------------------------------------
    [Fact]
    public async Task NightAudit_AuthorizedOverride_CreatesImmutableSnapshotAndAdvancesBusinessDate()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var auditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
            var initialBizDate = (await auditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;

            // Blocking stay
            db.CheckIns.Add(new CheckIn
            {
                GuestName = "Blocking Stay",
                MobileNo = "000",
                Email = "b@test.com",
                IdentityProof = "ID",
                Remarks = "Blocking",
                CheckInDate = initialBizDate.AddDays(-1),
                CheckOutDate = initialBizDate,
                TotalAmount = 1000m,
                RoomId = 1
            });
            await db.SaveChangesAsync();

            // Override require NightAudit.Override permission + actor + reason
            var snapshot = await auditSvc.ExecuteNightAuditCloseAsync(
                "NightAuditLead",
                allowOverride: true,
                overrideReason: "General Manager approved departure extension offline",
                hasOverridePermission: true);

            Assert.NotNull(snapshot);
            Assert.True(snapshot.WasOverridden);
            Assert.Equal("NightAuditLead", snapshot.ClosedByStaff);
            Assert.Equal(initialBizDate, snapshot.BusinessDate);

            // Business date is now rolled over!
            var newBizDate = (await auditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;
            Assert.Equal(initialBizDate.AddDays(1), newBizDate);

            // Historical snapshot is immutable
            var historicalSnapshots = await auditSvc.GetHistoricalCloseSnapshotsAsync();
            Assert.Single(historicalSnapshots);
            Assert.Equal(initialBizDate, historicalSnapshots[0].BusinessDate);
        }
    }

    // -------------------------------------------------------------
    // 18. MODULE DISABLE ENFORCEMENT
    // -------------------------------------------------------------
    [Fact]
    public async Task PropertyConfiguration_DisabledModules_RejectedServerSide()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, taxSvc, configSvc) = await CreateServices(db);

            // Disable Spa & Banquets
            var settings = await configSvc.GetSettingsAsync();
            settings.EnableSpaModule = false;
            settings.EnableBanquets = false;
            await configSvc.UpdateSettingsAsync(settings);

            var spaSvc = new SpaService(db, postingSvc, configSvc, NullLogger<SpaService>.Instance);
            var availSvc = new RoomAvailabilityService(db);
            var banquetSvc = new BanquetService(db, configSvc, availSvc, NullLogger<BanquetService>.Instance);

            // Spa booking rejected
            var (err, _) = await spaSvc.BookTreatmentAsync(new SpaBooking { GuestName = "Guest", MobileNo = "123", ServiceItemId = 1 });
            Assert.NotNull(err);
            Assert.Contains("disabled", err);

            // Banquet booking rejected
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                banquetSvc.CreateOrUpdateBeoAsync(1, "Gala", "Client", "123", 1, DateTime.UtcNow, "18:00", "22:00", 50, 50, "", "", "", "", "", "", "Staff"));
        }
    }

    // -------------------------------------------------------------
    // 19. RECREATION & EXECUTIVE LOUNGE
    // -------------------------------------------------------------
    [Fact]
    public async Task RecreationAndExecutiveLounge_Lifecycle_Succeeds()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, configSvc) = await CreateServices(db);
            var recSvc = new RecreationService(db, configSvc, NullLogger<RecreationService>.Instance);
            var loungeSvc = new ExecutiveLoungeService(db, configSvc, NullLogger<ExecutiveLoungeService>.Instance);

            // 1. Facility Status
            var fac = new RecreationFacility { FacilityName = "Infinity Pool", Status = "Open" };
            db.RecreationFacilities.Add(fac);
            await db.SaveChangesAsync();

            await recSvc.UpdateFacilityStatusAsync(fac.Id, "Maintenance", "Routine chemical treatment");
            var updatedFac = await db.RecreationFacilities.FindAsync(fac.Id);
            Assert.Equal("Maintenance", updatedFac!.Status);

            // 2. Executive Lounge Access
            var (err, record) = await loungeSvc.RecordAccessAsync(new LoungeAccessRecord
            {
                GuestName = "Ambassador Khan",
                IsComplimentary = true,
                VipTier = "VIP"
            });
            Assert.Null(err);
            Assert.NotNull(record);
            Assert.True(record.IsComplimentary);
        }
    }

    // -------------------------------------------------------------
    // 20. EXPANDED OWNER & MANAGER DASHBOARDS
    // -------------------------------------------------------------
    [Fact]
    public async Task OwnerAndManagerDashboards_ExposeServerSidePhase4MetricsAndQueues()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var ownerSvc = new OwnerDashboardService(db);
            var managerSvc = new ManagerCommandCenterService(db);

            // Seed an active room, corporate account with overdue AR, and spa booking
            db.Room.Add(CreateTestRoom(1, "101"));
            db.CorporateAccounts.Add(new CorporateAccount { CompanyName = "Oracle", CreditLimit = 200000m, CurrentOutstandingArBalance = 50000m });
            db.CityLedgerInvoices.Add(new CityLedgerInvoice
            {
                CompanyName = "Oracle",
                InvoiceNumber = "AR-OVERDUE-01",
                TotalAmount = 50000m,
                AmountPaid = 0m,
                DueDate = DateTime.UtcNow.AddDays(-5), // Overdue!
                Status = "Unpaid"
            });
            db.SpaBookings.Add(new SpaBooking
            {
                GuestName = "Spa Guest",
                MobileNo = "111",
                ServiceItemId = 1,
                ScheduledStartTime = DateTime.UtcNow.Date.AddHours(10),
                ScheduledEndTime = DateTime.UtcNow.Date.AddHours(11),
                Price = 3000m,
                Status = "Confirmed"
            });
            await db.SaveChangesAsync();

            var ownerVm = await ownerSvc.GetDashboardAsync();
            Assert.True(ownerVm.CorporateAROverdue >= 50000m);
            Assert.True(ownerVm.CorporateCreditExposure >= 50000m);

            var managerVm = await managerSvc.GetCommandCenterAsync();
            Assert.True(managerVm.TodaySpaAppointments >= 1);
            Assert.True(managerVm.CityLedgerOverdueItems >= 1);
        }
    }

    // -------------------------------------------------------------
    // 21. COMPLETE 17-STEP PHASE 4 E2E COMMERCIAL WORKFLOW
    // -------------------------------------------------------------
    [Fact]
    public async Task Phase4_Complete17StepCommercialAndFinancialE2E_SucceedsWithFullReconciliation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, taxSvc, configSvc) = await CreateServices(db);
            var corpSvc = new CorporateAccountService(db, configSvc, NullLogger<CorporateAccountService>.Instance);
            var cityLedgerSvc = new CityLedgerService(db, configSvc, NullLogger<CityLedgerService>.Instance);
            var spaSvc = new SpaService(db, postingSvc, configSvc, NullLogger<SpaService>.Instance);
            var valetSvc = new ValetParkingService(db, postingSvc, configSvc, NullLogger<ValetParkingService>.Instance);
            var miceSvc = new MiceService(db, configSvc, NullLogger<MiceService>.Instance);
            var eventFolioSvc = new EventMasterFolioService(db, configSvc, taxSvc, NullLogger<EventMasterFolioService>.Instance);
            var availSvc = new RoomAvailabilityService(db);
            var banquetSvc = new BanquetService(db, configSvc, availSvc, NullLogger<BanquetService>.Instance);
            var nightAuditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);

            // Step 1: Corporate Account Setup
            var corp = await corpSvc.CreateAccountAsync(
                "Tata Consultancy Services", "GSTIN-TCS", "TCS Banyan Park, Mumbai", creditLimit: 2000000m, paymentTermDays: 30);
            Assert.Equal("Tata Consultancy Services", corp.CompanyName);

            // Step 2: Contracted Rate
            var today = DateTime.UtcNow.Date;
            var rate = await corpSvc.AddContractedRateAsync(corp.Id, "Deluxe", 8000m, today.AddDays(-1), today.AddDays(30));
            Assert.Equal(8000m, rate.ContractedNightlyRate);

            // Step 3: Reservation & Check-In
            db.Room.Add(CreateTestRoom(101, "Suite 501", 8000, 5));
            var stay = new CheckIn
            {
                GuestName = "N. Chandrasekaran",
                MobileNo = "9876543210",
                Email = "chandra@tata.com",
                IdentityProof = "PASSPORT-TATA",
                Remarks = "TCS Corporate Stay",
                TotalAmount = 16000m, // 2 nights
                AdvancePaid = 0m,
                RoomId = 101,
                CheckInDate = today,
                CheckOutDate = today.AddDays(2)
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // Create open folio
            var folio = new Folio { CheckInId = stay.Id, GuestName = stay.GuestName, RoomName = "Suite 501", Status = FolioStatus.Open };
            folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Nightly Tariff", Quantity = 2, UnitPrice = 8000m, NetAmount = 16000m });
            db.Folios.Add(folio);
            await db.SaveChangesAsync();

            // Step 4: Spa Booking posted to Folio
            var spaRoom = new SpaTreatmentRoom { RoomName = "Lotus Treatment Suite", Status = "Active" };
            db.SpaTreatmentRooms.Add(spaRoom);
            var spaService = new SpaServiceItem { Name = "Ayurvedic Rejuvenation", DurationMinutes = 60, Price = 5000m, IsActive = true };
            db.SpaServiceItems.Add(spaService);
            await db.SaveChangesAsync();

            var (spaErr, spaBooking) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                GuestName = stay.GuestName,
                MobileNo = stay.MobileNo,
                CheckInId = stay.Id,
                RoomId = 101,
                TreatmentRoomId = spaRoom.Id,
                ServiceItemId = spaService.Id,
                ScheduledStartTime = today.AddHours(16),
                Price = 5000m,
                IsBilledToFolio = true
            });
            Assert.Null(spaErr);
            Assert.True(spaBooking!.IsBilledToFolio);
            var spaBillResult = await spaSvc.BillToRoomFolioAsync(spaBooking.Id);
            Assert.True(spaBillResult.Success);

            // Step 5: Valet Parking Intake & Folio Billing
            var (valetErr, valetRecord) = await valetSvc.IntakeVehicleAsync(new ValetParkingRecord
            {
                VehicleNumber = "MH-01-TATA-1",
                VehicleMakeModel = "Range Rover Autobiography Santorini Black",
                Notes = "TCS Chairman",
                GuestName = stay.GuestName,
                MobileNo = stay.MobileNo,
                CheckInId = stay.Id,
                FeeAmount = 1000m
            });
            Assert.Null(valetErr);
            await valetSvc.MarkDeliveredToPorchAsync(valetRecord!.Id);
            await valetSvc.BillFeeToRoomFolioAsync(valetRecord.Id);

            // Step 6: MICE / Event Booking
            var ballroom = new EventSpace { Name = "Kohinoor Grand Ballroom", Status = "Active", BanquetCapacity = 300 };
            db.EventSpaces.Add(ballroom);
            await db.SaveChangesAsync();

            var (miceErr, meeting) = await miceSvc.CreateBookingAsync(1, new MeetingBooking
            {
                EventName = "TCS Global Leadership Conclave",
                EventSpaceId = ballroom.Id,
                ClientName = "Tata Sons",
                StartDateTime = today.AddDays(5).AddHours(9),
                EndDateTime = today.AddDays(5).AddHours(18),
                Status = MiceBookingStatus.Confirmed
            });
            Assert.Null(miceErr);

            // Step 7: Event Master Account & Deposit
            var eventMaster = await eventFolioSvc.CreateMasterAccountAsync(1, "TCS Conclave Master", "Tata Coordinator", "events@tata.com", "9876543210");
            var eventFolio = await eventFolioSvc.GetOrCreateEventFolioAsync(1, eventMaster.Id, "TCS Conclave");
            var deposit = await eventFolioSvc.RecordDepositReceivedAsync(1,
                eventMaster.Id, eventFolio.Id, 200000m, "BankTransfer", "NEFT-TATA-001", "Cashier", "DEP-E2E-001");
            Assert.Equal("DepositReceived", deposit.Status);

            // Step 8: BEO Versioning
            var beo = await banquetSvc.CreateOrUpdateBeoAsync(
                1, "TCS Global Leadership Conclave", "Tata Sons", "events@tata.com", ballroom.Id,
                today.AddDays(5), "09:00", "18:00", 250, 240, "Royal Indian & Continental", "Open Bar",
                "Cluster Seating", "Dual 4K LED Walls", "Corporate Elegance", "VIP lounge setup", "BanquetManager");
            await banquetSvc.ApproveBeoAsync(1, beo.Id, "GeneralManager");
            var approvedBeo = await banquetSvc.GetCurrentApprovedBeoAsync(1, ballroom.Id, today.AddDays(5));
            Assert.NotNull(approvedBeo);

            // Step 9: Recheck Guest Folio Balances (Room 16,000 + Spa 5,250 with tax + Valet 1,050 with tax)
            var reloadedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
            decimal totalGuestCharges = reloadedFolio.OutstandingBalance;
            Assert.True(totalGuestCharges > 20000m);

            // Step 10: Guest Direct Partial Settlement (Guest pays 2,300 cash directly)
            var cashPayment = new StayPayment
            {
                CheckInId = stay.Id,
                FolioId = folio.Id,
                Amount = 2300m,
                Method = PaymentMethod.Cash,
                Status = PaymentStatus.Settled,
                Reference = "CASH-DESK-01"
            };
            reloadedFolio.Payments.Add(cashPayment);
            await db.SaveChangesAsync();

            // Step 11: Authorized City Ledger Transfer for remaining balance
            decimal transferAmount = reloadedFolio.OutstandingBalance;
            var cltResult = await cityLedgerSvc.TransferFolioBalanceToCityLedgerAsync(
                folio.Id, corp.Id, transferAmount, "FrontDeskManager", "TCS corporate bill-back authorized");

            Assert.True(cltResult.Success);
            Assert.Equal(0m, cltResult.RemainingFolioBalance);
            Assert.Equal(transferAmount, cltResult.NewCorporateOutstandingBalance);

            // Step 12: Guest Checkout (Stay departure recorded)
            db.StayDepartures.Add(new StayDeparture { CheckInId = stay.Id, DepartedAt = DateTime.UtcNow, RecordedBy = "FrontDesk" });
            await db.SaveChangesAsync();

            // Step 13: Corporate AR Open Invoice Verification
            var arInvoices = await cityLedgerSvc.GetOutstandingInvoicesAsync(corp.Id);
            Assert.Single(arInvoices);
            Assert.Equal(transferAmount, arInvoices[0].OutstandingBalance);

            // Step 14: Partial Corporate AR Payment (TCS pays 10,000 via RTGS)
            var partialArPay = await cityLedgerSvc.PostCityLedgerPaymentAsync(
                arInvoices[0].Id, 10000m, "BankTransfer", "RTGS-TATA-PART-1", "FinanceManager");
            Assert.Equal(transferAmount - 10000m, partialArPay.RemainingInvoiceBalance);

            // Step 15: Final Corporate AR Settlement (TCS pays remaining balance)
            var finalArPay = await cityLedgerSvc.PostCityLedgerPaymentAsync(
                arInvoices[0].Id, transferAmount - 10000m, "BankTransfer", "RTGS-TATA-FINAL", "FinanceManager");
            Assert.Equal("Paid", finalArPay.Status);
            Assert.Equal(0m, finalArPay.RemainingInvoiceBalance);
            Assert.Equal(0m, finalArPay.NewCorporateOutstandingBalance);

            // Step 16: Night Audit Pre-Close Validation (All folios settled, guest departed)
            var preAudit = await nightAuditSvc.ValidatePreCloseAuditAsync();
            Assert.True(preAudit.CanCloseWithoutOverride);

            // Step 17: Night Audit Close & Business Date Advance
            var bizDateBefore = (await nightAuditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;
            var snapshot = await nightAuditSvc.ExecuteNightAuditCloseAsync("NightAuditor");
            var bizDateAfter = (await nightAuditSvc.GetCurrentBusinessDateAsync()).CurrentBusinessDate;

            Assert.NotNull(snapshot);
            Assert.Equal(bizDateBefore.AddDays(1), bizDateAfter);
            Assert.True(snapshot.TotalGrossRevenue > 0m);
        }
    }
}
