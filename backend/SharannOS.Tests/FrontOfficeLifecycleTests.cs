using System.Security.Claims;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Crm;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class FrontOfficeLifecycleTests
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

    private static void SetupControllerContext(Controller controller, string role = "FrontDesk", string user = "FrontDeskStaff")
    {
        var httpContext = new DefaultHttpContext();
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, user),
            new Claim(ClaimTypes.Role, role)
        };
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());
    }

    private static RoomServiceController CreateRoomServiceController(ApplicationDbContext db)
    {
        var avail = new RoomAvailabilityService(db);
        var checkIn = new CheckInService(db, avail, NullLogger<CheckInService>.Instance);
        var billing = new BillingService(db);
        var checkOut = new CheckOutService(db, billing, NullLogger<CheckOutService>.Instance);
        var crm = new GuestCrmService(db);
        var tax = new TaxService();
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var folioLedger = new FolioLedgerService(db, tax, audit, NullLogger<FolioLedgerService>.Instance);
        var upgrade = new RoomUpgradeService(db, avail, folioLedger, tax, audit, NullLogger<RoomUpgradeService>.Instance);
        var controller = new RoomServiceController(db, avail, checkIn, checkOut, billing, crm, upgrade);
        SetupControllerContext(controller, "FrontDesk");
        return controller;
    }

    [Fact]
    public async Task FrontOffice_EndToEndLifecycle_ReservationToCheckOutAndTurnover()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        // 1. Seed Property & Room
        var category = new RoomCategory
        {
            PropertyId = 1,
            CategoryName = "Grand Royal Palace Suite",
            ShortCode = "GRPS",
            BasePrice = 12500m,
            StandardOccupancy = 2,
            MaxAdults = 3,
            MaxChildren = 1,
            UpgradeRank = 1,
            IsActive = true
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();

        var room = new Room
        {
            ID = 101,
            Name = "101",
            Floor = 1,
            Price = 12500,
            Occupancy = 3,
            Status = 1,
            PropertyId = 1,
            RoomCategoryId = category.Id,
            RoomType = category.CategoryName
        };
        db.Room.Add(room);

        var roomOp = new RoomOperation
        {
            RoomId = 101,
            CleaningStatus = CleaningStatus.Clean
        };
        db.RoomOperations.Add(roomOp);
        await db.SaveChangesAsync();

        // 2. Step 1: Pre-Arrival Reservation
        var booking = new GuestBooking
        {
            GuestName = "Maharaja Yaduveer",
            MobileNo = "+919876543210",
            Email = "yaduveer@palace.com",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            Adults = 2,
            Children = 0,
            BoardPlan = "CP",
            Status = "Confirmed",
            RoomId = null,
            AssignedRoomId = null
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        // 3. Step 2: Room Assignment via GuestBookingsController
        var availService = new RoomAvailabilityService(db);
        var bookingsController = new GuestBookingsController(db, availService);
        SetupControllerContext(bookingsController, "FrontDesk");

        var assignResult = await bookingsController.AssignRoom(booking.Id, 101);
        Assert.IsType<RedirectToActionResult>(assignResult);

        var reloadedBooking = await db.GuestBookings.FindAsync(booking.Id);
        Assert.NotNull(reloadedBooking);
        Assert.Equal(101, reloadedBooking.AssignedRoomId);

        // 4. Step 3: Check-In via CheckInService & RoomServiceController
        var checkInService = new CheckInService(db, availService, NullLogger<CheckInService>.Instance);
        var billingService = new BillingService(db);
        var checkOutService = new CheckOutService(db, billingService, NullLogger<CheckOutService>.Instance);

        var stayModel = new CheckIn
        {
            GuestName = reloadedBooking.GuestName,
            MobileNo = reloadedBooking.MobileNo,
            Email = reloadedBooking.Email,
            RoomId = 101,
            CheckInDate = reloadedBooking.CheckInDate,
            CheckOutDate = reloadedBooking.CheckOutDate,
            Adults = reloadedBooking.Adults,
            Children = reloadedBooking.Children,
            BoardPlan = reloadedBooking.BoardPlan,
            TotalAmount = 25000m,
            AdvancePaid = 25000m // Fully guaranteed
        };

        var checkInError = await checkInService.CheckInAsync(stayModel, "FrontDeskAgent", reloadedBooking.Id);
        Assert.Null(checkInError);

        var stay = await db.CheckIns.FirstOrDefaultAsync(c => c.RoomId == 101);
        Assert.NotNull(stay);
        Assert.Equal("Maharaja Yaduveer", stay.GuestName);

        // Verify linked booking transitioned to "Checked in"
        var checkedInBooking = await db.GuestBookings.FindAsync(reloadedBooking.Id);
        Assert.NotNull(checkedInBooking);
        Assert.Equal("Checked in", checkedInBooking.Status);

        // Verify room operation set to Occupied
        var occupiedOp = await db.RoomOperations.FirstOrDefaultAsync(o => o.RoomId == 101);
        Assert.NotNull(occupiedOp);
        Assert.Equal(CleaningStatus.Occupied, occupiedOp.CleaningStatus);

        // 5. Step 4: Checkout & Room Turnover via CheckOutService
        var checkOutError = await checkOutService.CheckOutAsync(stay.Id, "FrontDeskAgent");
        Assert.Null(checkOutError);

        // Verify StayDeparture recorded
        var departure = await db.StayDepartures.FirstOrDefaultAsync(d => d.CheckInId == stay.Id);
        Assert.NotNull(departure);

        // Verify authoritative turnover: Room -> Dirty, HousekeepingTask created
        var turnoverOp = await db.RoomOperations.FirstOrDefaultAsync(o => o.RoomId == 101);
        Assert.NotNull(turnoverOp);
        Assert.Equal(CleaningStatus.Dirty, turnoverOp.CleaningStatus);

        var hkTask = await db.HousekeepingTasks
            .FirstOrDefaultAsync(t => t.RoomId == 101 && t.TaskType == HousekeepingTaskType.CheckOutCleaning);
        Assert.NotNull(hkTask);
        Assert.Equal(HousekeepingPriority.High, hkTask.Priority);
    }

    [Fact]
    public async Task FrontOffice_CheckOut_BlocksWhenUnsettledFolioBalanceExists()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var billingService = new BillingService(db);
        var checkOutService = new CheckOutService(db, billingService, NullLogger<CheckOutService>.Instance);

        var stay = new CheckIn
        {
            GuestName = "Unsettled Resident",
            MobileNo = "+919876500000",
            RoomId = 202,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today,
            Adults = 1,
            Children = 0,
            TotalAmount = 10000m,
            AdvancePaid = 2000m // Outstanding: ₹8,000
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var error = await checkOutService.CheckOutAsync(stay.Id, "Agent");
        Assert.NotNull(error);
        Assert.Contains("outstanding balance", error, StringComparison.OrdinalIgnoreCase);

        // Ensure departure was NOT recorded
        var departure = await db.StayDepartures.FirstOrDefaultAsync(d => d.CheckInId == stay.Id);
        Assert.Null(departure);
    }

    [Fact]
    public async Task FrontOffice_GuestBookings_QuickView_ReturnsAuthoritativeDataAndCanCheckInState()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var room = new Room
        {
            ID = 301,
            Name = "301",
            Floor = 3,
            Occupancy = 2,
            Price = 22000,
            Status = 1,
            RoomType = "Palace Lake Villa"
        };
        db.Room.Add(room);

        var roomOp = new RoomOperation
        {
            RoomId = 301,
            CleaningStatus = CleaningStatus.Clean
        };
        db.RoomOperations.Add(roomOp);

        var profile = new GuestProfile
        {
            FullName = "Rani Padmavati",
            MobileNo = "+919811122233",
            VipTier = GuestVipTier.VIP
        };
        db.GuestProfiles.Add(profile);

        var booking = new GuestBooking
        {
            GuestName = "Rani Padmavati",
            MobileNo = "+919811122233",
            Email = "padmavati@chittor.com",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(3),
            Adults = 2,
            Children = 0,
            BoardPlan = "MAP",
            Status = BookingStatus.Confirmed,
            AssignedRoomId = 301,
            RoomId = 301,
            SpecialRequest = "Lake-facing balcony with fresh rose bouquet"
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var avail = new RoomAvailabilityService(db);
        var controller = new GuestBookingsController(db, avail);
        SetupControllerContext(controller, "FrontDesk");

        var result = await controller.QuickView(booking.Id);
        var jsonResult = Assert.IsType<JsonResult>(result);
        Assert.NotNull(jsonResult.Value);

        var json = System.Text.Json.JsonSerializer.Serialize(jsonResult.Value);
        Assert.Contains("\"guestName\":\"Rani Padmavati\"", json);
        Assert.Contains("\"status\":\"Confirmed\"", json);
        Assert.Contains("\"vipTier\":\"VIP\"", json);
        Assert.Contains("\"roomCleanliness\":\"Clean\"", json);
        Assert.Contains("\"isRoomReady\":true", json);
        Assert.Contains("\"canCheckIn\":true", json);
    }

    [Fact]
    public async Task FrontOffice_GuestBookings_AssignRoom_EnforcesCapacityAndAvailability()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var smallRoom = new Room
        {
            ID = 105,
            Name = "105",
            Floor = 1,
            Occupancy = 2, // Max 2 guests
            Price = 10000,
            Status = 1,
            RoomType = "Standard Heritage Room"
        };
        var bigRoom = new Room
        {
            ID = 106,
            Name = "106",
            Floor = 1,
            Occupancy = 4, // Max 4 guests
            Price = 18000,
            Status = 1,
            RoomType = "Family Palace Suite"
        };
        db.Room.AddRange(smallRoom, bigRoom);

        var largePartyBooking = new GuestBooking
        {
            GuestName = "Verma Family",
            MobileNo = "+919822233344",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2),
            Adults = 2,
            Children = 2, // Total: 4 guests
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(largePartyBooking);
        await db.SaveChangesAsync();

        var avail = new RoomAvailabilityService(db);
        var controller = new GuestBookingsController(db, avail);
        SetupControllerContext(controller, "FrontDesk");

        // Attempt to assign to small room (capacity 2 < 4 guests) -> must reject
        var rejectResult = await controller.AssignRoom(largePartyBooking.Id, 105);
        Assert.IsType<RedirectToActionResult>(rejectResult);
        Assert.NotNull(controller.TempData["ErrorMessage"]);
        Assert.Contains("maximum occupancy", controller.TempData["ErrorMessage"]!.ToString(), StringComparison.OrdinalIgnoreCase);

        // Assign to family suite (capacity 4 >= 4 guests) -> must succeed
        var successResult = await controller.AssignRoom(largePartyBooking.Id, 106);
        Assert.IsType<RedirectToActionResult>(successResult);
        Assert.NotNull(controller.TempData["SuccessMessage"]);
        Assert.Contains("successfully assigned", controller.TempData["SuccessMessage"]!.ToString(), StringComparison.OrdinalIgnoreCase);

        var reloaded = await db.GuestBookings.FindAsync(largePartyBooking.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(106, reloaded.AssignedRoomId);
        Assert.Equal("106", reloaded.AssignedRoomName);
    }

    [Fact]
    public async Task FrontOffice_GuestBookings_ConfirmAndCancel_TransitionsLifecycleAuthoritatively()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var booking = new GuestBooking
        {
            GuestName = "Vikramaditya Rao",
            MobileNo = "+919833344455",
            CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(7),
            Adults = 1,
            Status = BookingStatus.Pending
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var avail = new RoomAvailabilityService(db);
        var controller = new GuestBookingsController(db, avail);
        SetupControllerContext(controller, "FrontDesk", "FrontOfficeLead");

        // 1. Confirm booking
        var confirmResult = await controller.ConfirmBooking(booking.Id);
        Assert.IsType<RedirectToActionResult>(confirmResult);
        var reloaded = await db.GuestBookings.FindAsync(booking.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(BookingStatus.Confirmed, reloaded.Status);

        // 2. Cancel booking
        var cancelResult = await controller.CancelBooking(booking.Id, "Flight grounded due to inclement weather");
        Assert.IsType<RedirectToActionResult>(cancelResult);
        reloaded = await db.GuestBookings.FindAsync(booking.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(BookingStatus.Cancelled, reloaded.Status);
        Assert.Equal("Flight grounded due to inclement weather", reloaded.CancellationReason);
        Assert.Equal("FrontOfficeLead", reloaded.CancelledBy);
        Assert.NotNull(reloaded.CancelledAt);
    }

    [Fact]
    public async Task FrontOffice_RoomService_CandidateRooms_FiltersByCapacityDatesAndCleanliness()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var room1 = new Room
        {
            ID = 201,
            Name = "201",
            Floor = 2,
            Occupancy = 3,
            Price = 15000,
            Status = 1,
            RoomType = "Luxury Heritage Suite"
        };
        var room2 = new Room
        {
            ID = 202,
            Name = "202",
            Floor = 2,
            Occupancy = 1, // small room
            Price = 8000,
            Status = 1,
            RoomType = "Single Chamber"
        };
        var room3 = new Room
        {
            ID = 203,
            Name = "203",
            Floor = 2,
            Occupancy = 3,
            Price = 18000,
            Status = 1,
            RoomType = "Maintenance Locked Suite"
        };
        db.Room.AddRange(room1, room2, room3);

        var roomOp1 = new RoomOperation { RoomId = 201, CleaningStatus = CleaningStatus.Clean };
        var roomOp2 = new RoomOperation { RoomId = 202, CleaningStatus = CleaningStatus.Dirty };
        var roomOp3 = new RoomOperation { RoomId = 203, CleaningStatus = CleaningStatus.Maintenance };
        db.RoomOperations.AddRange(roomOp1, roomOp2, roomOp3);
        await db.SaveChangesAsync();

        var controller = CreateRoomServiceController(db);

        // Query candidate rooms for party of 2 (201 qualifies with occupancy 3, 202 disqualified with occupancy 1)
        var result = await controller.CandidateRooms(adults: 2, children: 0, checkInDate: DateTime.Today, checkOutDate: DateTime.Today.AddDays(1), categoryId: null);
        var jsonResult = Assert.IsType<JsonResult>(result);
        Assert.NotNull(jsonResult.Value);

        var json = System.Text.Json.JsonSerializer.Serialize(jsonResult.Value);
        Assert.Contains("\"id\":201", json);
        Assert.DoesNotContain("\"id\":202", json);
        Assert.DoesNotContain("\"id\":203", json);
        Assert.Contains("\"isClean\":true", json);
    }

    [Fact]
    public async Task FrontOffice_RoomService_Departures_CorrectlyCalculatesMetricsAndReadiness()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var room = new Room
        {
            ID = 401,
            Name = "401",
            Floor = 4,
            Price = 30000,
            Occupancy = 2,
            Status = 1,
            RoomType = "Presidential Pavilion"
        };
        db.Room.Add(room);

        var roomOp = new RoomOperation
        {
            RoomId = 401,
            CleaningStatus = CleaningStatus.Occupied
        };
        db.RoomOperations.Add(roomOp);

        // Stay scheduled to depart today, fully settled advance
        var stay = new CheckIn
        {
            GuestName = "Ambassador James",
            MobileNo = "+919855566677",
            RoomId = 401,
            CheckInDate = DateTime.Today.AddDays(-2),
            CheckOutDate = DateTime.Today,
            Adults = 2,
            TotalAmount = 60000m,
            AdvancePaid = 60000m // Fully settled
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var controller = CreateRoomServiceController(db);
        var result = await controller.Departures();
        var viewResult = Assert.IsType<ViewResult>(result);
        var items = Assert.IsAssignableFrom<List<DepartureDeskItemViewModel>>(viewResult.Model);

        var item = Assert.Single(items, i => i.StayId == stay.Id);
        Assert.True(item.IsSettled);
        Assert.False(item.HasUnpaidDiningOrders);
        Assert.True(item.IsReadyForCheckout);
        Assert.Equal(0m, item.OutstandingBalance);
    }

    [Fact]
    public async Task FrontOffice_RoomService_ExecuteCheckOut_TransitionsRoomAndCreatesTurnoverTask()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var room = new Room
        {
            ID = 501,
            Name = "501",
            Floor = 5,
            Price = 45000,
            Occupancy = 2,
            Status = 1,
            RoomType = "Royal Terrace Penthouse"
        };
        db.Room.Add(room);

        var roomOp = new RoomOperation
        {
            RoomId = 501,
            CleaningStatus = CleaningStatus.Occupied
        };
        db.RoomOperations.Add(roomOp);

        var stay = new CheckIn
        {
            GuestName = "Lady Genevieve",
            MobileNo = "+919866677788",
            RoomId = 501,
            CheckInDate = DateTime.Today.AddDays(-1),
            CheckOutDate = DateTime.Today,
            Adults = 1,
            TotalAmount = 45000m,
            AdvancePaid = 45000m // Guaranteed settled
        };
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var controller = CreateRoomServiceController(db);
        var result = await controller.ExecuteCheckOut(stay.Id);
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(RoomServiceController.Departures), redirect.ActionName);

        // Verify success message and TempData
        Assert.NotNull(controller.TempData["SuccessMessage"]);
        Assert.Contains("Lady Genevieve", controller.TempData["SuccessMessage"]!.ToString());

        // Verify departure persisted
        var departure = await db.StayDepartures.FirstOrDefaultAsync(d => d.CheckInId == stay.Id);
        Assert.NotNull(departure);

        // Verify room transitioned to Dirty
        var reloadedOp = await db.RoomOperations.FirstOrDefaultAsync(o => o.RoomId == 501);
        Assert.NotNull(reloadedOp);
        Assert.Equal(CleaningStatus.Dirty, reloadedOp.CleaningStatus);

        // Verify turnaround Housekeeping task queued
        var hkTask = await db.HousekeepingTasks
            .FirstOrDefaultAsync(t => t.RoomId == 501 && t.TaskType == HousekeepingTaskType.CheckOutCleaning);
        Assert.NotNull(hkTask);
        Assert.Equal(HousekeepingPriority.High, hkTask.Priority);
    }
    [Fact]
    public async Task StaffStatusEndpoints_CannotRestoreCancelledReservation()
    {
        var (db, connection) = await CreateDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var booking = new GuestBooking
        {
            PropertyId = 1, GuestName = "Lifecycle Guest", MobileNo = "9000000001",
            CheckInDate = DateTime.Today.AddDays(1),
            CheckOutDate = DateTime.Today.AddDays(2),
            Status = BookingStatus.Pending
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        var controller = new GuestBookingsController(db, new RoomAvailabilityService(db));
        SetupControllerContext(controller);

        await controller.CancelBooking(booking.Id, "Guest request");
        await controller.UpdateStatus(booking.Id, BookingStatus.Confirmed);
        await controller.ConfirmBooking(booking.Id);
        await controller.EditBooking(new GuestBooking
        {
            Id = booking.Id, GuestName = booking.GuestName, MobileNo = booking.MobileNo,
            CheckInDate = booking.CheckInDate, CheckOutDate = booking.CheckOutDate,
            Status = BookingStatus.Confirmed
        });

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal("Guest request", booking.CancellationReason);
    }

    [Fact]
    public async Task StaffCreate_CannotPostFakePaidReservation()
    {
        var (db, connection) = await CreateDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var controller = new GuestBookingsController(db);
        SetupControllerContext(controller);

        await controller.CreateBooking(new GuestBooking
        {
            Id = 999, PropertyId = 1, GuestName = "Manual Guest",
            MobileNo = "9000000002", CheckInDate = DateTime.Today.AddDays(1),
            CheckOutDate = DateTime.Today.AddDays(2), Status = BookingStatus.Cancelled,
            PaymentGuaranteeType = "CashfreePayNow", PaymentStatus = "Paid",
            GrandTotal = 99000m
        });

        var booking = await db.GuestBookings.SingleAsync();
        Assert.NotEqual(999, booking.Id);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Equal("PayAtHotel", booking.PaymentGuaranteeType);
        Assert.Equal("Pending", booking.PaymentStatus);
        Assert.Equal(0m, booking.GrandTotal);
        Assert.Equal(ReservationSource.FrontDesk, booking.Source);
    }

    [Fact]
    public async Task StaffCreate_RecordsSelectedSource_AndRejectsPublicSourceForgery()
    {
        var (db, connection) = await CreateDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var controller = new GuestBookingsController(db);
        SetupControllerContext(controller);
        var arrival = DateTime.Today.AddDays(2);

        await controller.CreateBooking(new GuestBooking
        {
            GuestName = "Phone Guest", MobileNo = "9000000098", Source = ReservationSource.Phone,
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1)
        });
        Assert.Equal(ReservationSource.Phone, (await db.GuestBookings.SingleAsync()).Source);

        await controller.CreateBooking(new GuestBooking
        {
            GuestName = "Forged Guest", MobileNo = "9000000099", Source = ReservationSource.DirectWeb,
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(1)
        });
        Assert.Single(await db.GuestBookings.ToListAsync());
        Assert.Contains("valid reservation source", controller.TempData["ErrorMessage"]?.ToString());
    }

    [Fact]
    public async Task StaffEdit_RejectsConflictBeforeChangingReservation()
    {
        var (db, connection) = await CreateDbAsync();
        await using var _ = connection;
        await using var __ = db;
        db.Room.AddRange(
            new Room { ID = 971, PropertyId = 1, Name = "971", Status = 1, Occupancy = 2 },
            new Room { ID = 972, PropertyId = 1, Name = "972", Status = 1, Occupancy = 2 });
        var booking = new GuestBooking
        {
            PropertyId = 1, RoomId = 971, AssignedRoomId = 971, RoomName = "971",
            GuestName = "Original Guest", MobileNo = "9000000091",
            CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.AddRange(booking, new GuestBooking
        {
            PropertyId = 1, RoomId = 972, AssignedRoomId = 972, RoomName = "972",
            GuestName = "Other Guest", MobileNo = "9000000092",
            CheckInDate = DateTime.Today.AddDays(8),
            CheckOutDate = DateTime.Today.AddDays(9),
            Status = BookingStatus.Confirmed
        });
        await db.SaveChangesAsync();
        var controller = new GuestBookingsController(db, new RoomAvailabilityService(db));
        SetupControllerContext(controller);

        await controller.EditBooking(new GuestBooking
        {
            Id = booking.Id, GuestName = "Changed Guest", MobileNo = booking.MobileNo,
            CheckInDate = DateTime.Today.AddDays(8),
            CheckOutDate = DateTime.Today.AddDays(9),
            AssignedRoomId = 972, Status = BookingStatus.Confirmed
        });
        Assert.NotNull(controller.TempData["ErrorMessage"]);
        Assert.Equal("Original Guest", booking.GuestName);
        Assert.Equal(971, booking.AssignedRoomId);

        await controller.EditBooking(new GuestBooking
        {
            Id = booking.Id, GuestName = "Changed Guest", MobileNo = booking.MobileNo,
            CheckInDate = DateTime.Today.AddDays(10),
            CheckOutDate = DateTime.Today.AddDays(11),
            AssignedRoomId = 972, Status = BookingStatus.Confirmed
        });
        Assert.Equal("Changed Guest", booking.GuestName);
        Assert.Equal(972, booking.AssignedRoomId);
        Assert.Equal(DateTime.Today.AddDays(10), booking.CheckInDate);
    }
}
