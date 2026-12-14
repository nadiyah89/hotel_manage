using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

/// <summary>
/// Phase 1 Automated Test Suite:
/// Verifies authoritative Room Availability, Check-In, Check-Out, Housekeeping State Machine,
/// and Guest Folio Calculation services.
/// </summary>
public class Phase1HotelOperationsTests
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

    private static Room CreateStandardRoom(int id = 101, string name = "Deluxe 101", int price = 5000, int occupancy = 2) =>
        new()
        {
            ID = id,
            Name = name,
            Floor = 1,
            RoomType = "Deluxe",
            BedType = "King Size",
            Price = price,
            Occupancy = occupancy,
            Extension = id,
            Adult = 2,
            Children = 0,
            ExtraAdult = 1000,
            Amenity = "Wi-Fi, AC, Lake view",
            RoomImage1 = "/uploads/rooms/1.jpg",
            RoomImage2 = "/uploads/rooms/2.jpg",
            RoomImage3 = "/uploads/rooms/3.jpg",
            RoomImage4 = "/uploads/rooms/4.jpg",
            Status = 1
        };

    private static CheckIn CreateStandardCheckIn(
        int id = 1,
        int roomId = 101,
        DateTime? checkInDate = null,
        DateTime? checkOutDate = null,
        decimal totalAmount = 10000,
        decimal advancePaid = 0,
        int adults = 1,
        string guestName = "Guest User") =>
        new()
        {
            Id = id,
            RoomId = roomId,
            CheckInDate = checkInDate ?? DateTime.Today,
            CheckOutDate = checkOutDate ?? DateTime.Today.AddDays(1),
            TotalAmount = totalAmount,
            AdvancePaid = advancePaid,
            Adults = adults,
            Children = 0,
            GuestName = guestName,
            MobileNo = "9999999999",
            Email = "guest@palace.local",
            IdentityProof = "PASSPORT-123",
            Remarks = "Standard test stay"
        };

    // ==========================================
    // 1. ROOM AVAILABILITY TESTS
    // ==========================================

    [Fact]
    public async Task RoomAvailability_WhenRoomDoesNotExistOrInactive_ReturnsConflict()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var service = new RoomAvailabilityService(db);
            var result = await service.CheckAsync(999, DateTime.Today, DateTime.Today.AddDays(2));

            Assert.False(result.IsAvailable);
            Assert.Contains("inactive", result.Reason);
        }
    }

    [Fact]
    public async Task RoomAvailability_WhenRoomIsOutOfServiceOrMaintenance_ReturnsConflict()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.OutOfService });
            await db.SaveChangesAsync();

            var service = new RoomAvailabilityService(db);
            var result = await service.CheckAsync(101, DateTime.Today, DateTime.Today.AddDays(2));

            Assert.False(result.IsAvailable);
            Assert.Contains("out of service", result.Reason, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task RoomAvailability_WhenBackToBackSameDayStay_IsAvailable()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            // Guest A stays Sept 10 to Sept 15
            db.CheckIns.Add(CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: new DateTime(2026, 9, 10),
                checkOutDate: new DateTime(2026, 9, 15),
                totalAmount: 25000,
                guestName: "Guest A"));
            await db.SaveChangesAsync();

            var service = new RoomAvailabilityService(db);
            // Guest B requests Sept 15 to Sept 20 (arrival == Guest A departure)
            var result = await service.CheckAsync(101, new DateTime(2026, 9, 15), new DateTime(2026, 9, 20));

            Assert.True(result.IsAvailable);
        }
    }

    [Fact]
    public async Task RoomAvailability_WhenDepartedStayOverlaps_DoesNotBlockRoom()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            var stay = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today.AddDays(-1),
                checkOutDate: DateTime.Today.AddDays(2),
                totalAmount: 10000,
                guestName: "Departed Guest");
            db.CheckIns.Add(stay);
            // Record departure
            db.StayDepartures.Add(new StayDeparture { CheckInId = 1, DepartedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();

            var service = new RoomAvailabilityService(db);
            var result = await service.CheckAsync(101, DateTime.Today, DateTime.Today.AddDays(1));

            Assert.True(result.IsAvailable);
        }
    }

    [Fact]
    public async Task RoomAvailability_WhenActiveBookingOverlaps_ReturnsConflictUnlessExcluded()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            var booking = new GuestBooking
            {
                Id = 10,
                RoomId = 101,
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(3),
                Status = "Confirmed",
                GuestName = "Reserved Guest",
                MobileNo = "8888888888",
                Email = "res@test.local"
            };
            db.GuestBookings.Add(booking);
            await db.SaveChangesAsync();

            var service = new RoomAvailabilityService(db);
            // Should conflict with another request
            var result = await service.CheckAsync(101, DateTime.Today, DateTime.Today.AddDays(2));
            Assert.False(result.IsAvailable);

            // Should be available when excluding this specific booking (e.g. check-in flow)
            var excludedResult = await service.CheckAsync(101, DateTime.Today, DateTime.Today.AddDays(2), excludeBookingId: 10);
            Assert.True(excludedResult.IsAvailable);
        }
    }

    // ==========================================
    // 2. CHECK-IN SERVICE TESTS
    // ==========================================

    [Fact]
    public async Task CheckIn_WhenRoomIsDirtyOrCleaning_FailsCleanlinessCheck()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Dirty });
            await db.SaveChangesAsync();

            var avail = new RoomAvailabilityService(db);
            var checkInService = new CheckInService(db, avail, NullLogger<CheckInService>.Instance);

            var model = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today,
                checkOutDate: DateTime.Today.AddDays(1),
                adults: 1,
                guestName: "John Doe");

            var error = await checkInService.CheckInAsync(model, "Staff");

            Assert.NotNull(error);
            Assert.Contains("must be Clean", error);
            Assert.Equal(0, await db.CheckIns.CountAsync());
        }
    }

    [Theory]
    [InlineData(CleaningStatus.Inspected)]
    [InlineData(CleaningStatus.Uninspected)]
    public async Task CheckIn_BeforeSupervisorApproval_RejectsRoom(string roomStatus)
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            db.Room.Add(CreateStandardRoom(101));
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = roomStatus });
            await db.SaveChangesAsync();

            var service = new CheckInService(db, new RoomAvailabilityService(db), NullLogger<CheckInService>.Instance);
            var stay = CreateStandardCheckIn(1, 101, DateTime.Today, DateTime.Today.AddDays(1), adults: 1, guestName: "Guest");

            var error = await service.CheckInAsync(stay, "FrontDesk");

            Assert.Contains("must be Clean", error);
            Assert.Equal(0, await db.CheckIns.CountAsync());
        }
    }

    [Fact]
    public async Task CheckIn_RejectsHousekeepingChangeHiddenByTrackedRoomState()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using var disposeConnection = conn;
        await using var disposeDb = db;
        db.Room.Add(CreateStandardRoom(101));
        db.RoomOperations.Add(new RoomOperation
        {
            RoomId = 101, CleaningStatus = CleaningStatus.Clean
        });
        await db.SaveChangesAsync();

        await using (var other = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options))
        {
            await other.RoomOperations.Where(o => o.RoomId == 101)
                .ExecuteUpdateAsync(update => update.SetProperty(o => o.CleaningStatus, CleaningStatus.Dirty));
        }

        var service = new CheckInService(db, new RoomAvailabilityService(db),
            NullLogger<CheckInService>.Instance);
        var stay = CreateStandardCheckIn(1, 101, DateTime.Today,
            DateTime.Today.AddDays(1), adults: 1, guestName: "Guest");
        var error = await service.CheckInAsync(stay, "FrontDesk");

        Assert.Contains("no longer ready", error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.CheckIns.ToListAsync());
        Assert.Empty(await db.Folios.ToListAsync());
        Assert.Equal(CleaningStatus.Dirty,
            (await db.RoomOperations.SingleAsync()).CleaningStatus);
    }

    [Fact]
    public async Task CheckIn_WhenRoomIsClean_Succeeds_MarksOccupied_AndUpdatesReservation()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101, price: 10000);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Clean });
            var booking = new GuestBooking
            {
                Id = 55,
                RoomId = 101,
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                Status = "Confirmed",
                GuestName = "Jane Doe",
                MobileNo = "9876543210",
                Email = "jane@example.com"
            };
            db.GuestBookings.Add(booking);
            await db.SaveChangesAsync();

            var avail = new RoomAvailabilityService(db);
            var checkInService = new CheckInService(db, avail, NullLogger<CheckInService>.Instance);

            var model = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today,
                checkOutDate: DateTime.Today.AddDays(2),
                totalAmount: 0, // Request auto-calculation
                adults: 2,
                guestName: "Jane Doe");

            var error = await checkInService.CheckInAsync(model, "FrontDesk", bookingId: 55);

            Assert.Null(error);
            // Room is now Occupied
            var roomOp = await db.RoomOperations.FindAsync(101);
            Assert.Equal(CleaningStatus.Occupied, roomOp!.CleaningStatus);

            // Reservation is now Checked in
            var updatedBooking = await db.GuestBookings.FindAsync(55);
            Assert.Equal("Checked in", updatedBooking!.Status);

            // Stay folio initial calculation: 2 nights * 10000 = 20000 + 18% GST (3600) = 23600
            Assert.Equal(23600m, model.TotalAmount);
        }
    }

    [Fact]
    public async Task CheckIn_WhenGuestCountExceedsOccupancy_Fails()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101, occupancy: 2);
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var avail = new RoomAvailabilityService(db);
            var checkInService = new CheckInService(db, avail, NullLogger<CheckInService>.Instance);

            var model = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today,
                checkOutDate: DateTime.Today.AddDays(1),
                adults: 3, // exceeds max occupancy 2
                guestName: "Crowd");

            var error = await checkInService.CheckInAsync(model, "Staff");
            Assert.Contains("maximum occupancy", error);
        }
    }

    // ==========================================
    // 3. CHECK-OUT SERVICE TESTS
    // ==========================================

    [Fact]
    public async Task CheckOut_WhenBalanceIsOutstanding_BlocksCheckout()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            var stay = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today.AddDays(-2),
                checkOutDate: DateTime.Today,
                totalAmount: 10000,
                advancePaid: 5000, // 5000 outstanding!
                guestName: "Unsettled Guest");
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            var billing = new BillingService(db);
            var checkOutService = new CheckOutService(db, billing, NullLogger<CheckOutService>.Instance);

            var error = await checkOutService.CheckOutAsync(1, "Staff");

            Assert.NotNull(error);
            Assert.Contains("outstanding balance", error, StringComparison.OrdinalIgnoreCase);
            Assert.False(await db.StayDepartures.AnyAsync(d => d.CheckInId == 1));
        }
    }

    [Fact]
    public async Task CheckOut_WhenFullyPaid_Succeeds_MarksDirty_AndUpdatesReservation()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Occupied });

            var booking = new GuestBooking
            {
                Id = 77,
                RoomId = 101,
                Status = "Checked in",
                GuestName = "Paid Guest",
                MobileNo = "9999999999",
                Email = "p@test.local"
            };
            db.GuestBookings.Add(booking);

            var stay = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: DateTime.Today.AddDays(-1),
                checkOutDate: DateTime.Today,
                totalAmount: 5000,
                advancePaid: 2000,
                guestName: "Paid Guest");
            db.CheckIns.Add(stay);

            // Record payment for remaining 3000
            db.StayPayments.Add(new StayPayment
            {
                CheckInId = 1,
                Amount = 3000,
                Method = "UPI terminal",
                Reference = "UPI-12345",
                RecordedBy = "Staff"
            });
            await db.SaveChangesAsync();

            var billing = new BillingService(db);
            var checkOutService = new CheckOutService(db, billing, NullLogger<CheckOutService>.Instance);

            var error = await checkOutService.CheckOutAsync(1, "FrontDeskAgent");

            Assert.Null(error);

            // Departure recorded
            Assert.True(await db.StayDepartures.AnyAsync(d => d.CheckInId == 1));

            // Room housekeeping transitioned to Dirty
            var roomOp = await db.RoomOperations.FindAsync(101);
            Assert.Equal(CleaningStatus.Dirty, roomOp!.CleaningStatus);

            // Linked reservation transitioned to Checked out
            var updatedBooking = await db.GuestBookings.FindAsync(77);
            Assert.Equal("Checked out", updatedBooking!.Status);
        }
    }

    // ==========================================
    // 4. ROOM CLEANING STATUS SERVICE TESTS
    // ==========================================

    [Fact]
    public async Task Housekeeping_TransitionsThroughExpectedLifecycle()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Dirty });
            await db.SaveChangesAsync();

            var service = new RoomCleaningStatusService(db, NullLogger<RoomCleaningStatusService>.Instance);

            // 1. Dirty -> Clean directly is NOT allowed (must clean and inspect)
            var invalidErr = await service.TransitionStatusAsync(101, CleaningStatus.Clean, "Staff");
            Assert.NotNull(invalidErr);
            Assert.Contains("Invalid transition", invalidErr);

            // 2. Dirty -> Cleaning
            var err1 = await service.TransitionStatusAsync(101, CleaningStatus.Cleaning, "Housekeeper");
            Assert.Null(err1);
            Assert.Equal(CleaningStatus.Cleaning, await service.GetStatusAsync(101));

            // 3. Cleaning -> Inspected
            var err2 = await service.TransitionStatusAsync(101, CleaningStatus.Inspected, "Supervisor");
            Assert.Null(err2);
            Assert.Equal(CleaningStatus.Inspected, await service.GetStatusAsync(101));

            // 4. Inspected -> Clean
            var err3 = await service.TransitionStatusAsync(101, CleaningStatus.Clean, "Manager");
            Assert.Null(err3);
            Assert.Equal(CleaningStatus.Clean, await service.GetStatusAsync(101));

            // 5. Clean -> Maintenance
            var err4 = await service.TransitionStatusAsync(101, CleaningStatus.Maintenance, "Engineer", "Fixing AC");
            Assert.Null(err4);
            Assert.Equal(CleaningStatus.Maintenance, await service.GetStatusAsync(101));

            // 6. Maintenance -> Dirty (after repair, room must be cleaned)
            var err5 = await service.TransitionStatusAsync(101, CleaningStatus.Dirty, "Engineer", "Repairs complete");
            Assert.Null(err5);
            Assert.Equal(CleaningStatus.Dirty, await service.GetStatusAsync(101));
        }
    }

    // ==========================================
    // 5. FOLIO AND BILLING SERVICE TESTS
    // ==========================================

    [Fact]
    public async Task FolioCalculation_ComputesAllLineItemsAndSettlementCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            var room = CreateStandardRoom(101, price: 6000);
            db.Room.Add(room);

            var stay = CreateStandardCheckIn(
                id: 1,
                roomId: 101,
                checkInDate: new DateTime(2026, 9, 1),
                checkOutDate: new DateTime(2026, 9, 4), // 3 nights
                totalAmount: 18000,
                advancePaid: 5000,
                adults: 3, // 1 extra adult
                guestName: "Lord Byron");
            db.CheckIns.Add(stay);

            // Add room food orders
            var foodOrder = new FoodOrder
            {
                Id = 1,
                RoomId = 101,
                CreatedAt = new DateTime(2026, 9, 2),
                TotalAmount = 1500,
                Status = "Delivered",
                PaymentStatus = "Unpaid",
                GuestName = "Lord Byron",
                MobileNo = "9999999999"
            };
            db.FoodOrders.Add(foodOrder);

            // Add stay payment
            db.StayPayments.Add(new StayPayment
            {
                CheckInId = 1,
                Amount = 10000,
                Method = "Card terminal",
                Reference = "AUTH-99912",
                RecordedBy = "Cashier"
            });

            await db.SaveChangesAsync();

            var billing = new BillingService(db);
            var folio = await billing.FolioAsync(1);

            Assert.NotNull(folio);
            Assert.Equal(3, folio.Nights);
            Assert.Equal(18000m, folio.RoomCharge);
            // Extra adult: 1 adult * 1000 * 3 nights = 3000
            Assert.Equal(3000m, folio.ExtraGuestCharges);
            Assert.Equal(1500m, folio.FoodCharges);
            Assert.Equal(22500m, folio.SubTotal); // 18000 + 3000 + 1500
            // Advance: 5000, Payments: 10000 => Total paid = 15000
            Assert.Equal(15000m, folio.TotalPaid);
            // Outstanding: 22500 - 15000 = 7500
            Assert.Equal(7500m, folio.OutstandingBalance);
            Assert.False(folio.IsSettled);
        }
    }
}
