using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace SharannOS.Tests;

public class ReservationAmendmentTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Connection,
        ReservationService Service, int PropertyId, int CategoryId)> SetupAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var tenant = new Tenant { TenantCode = "AMEND", Name = "Amendment Test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty
        {
            TenantId = tenant.Id, PropertyCode = "AMD", Name = "Amendment Hotel"
        };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var category = new RoomCategory
        {
            PropertyId = property.Id, CategoryName = "Suite",
            ShortCode = "STE", MaxAdults = 3, MaxChildren = 2
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.AddRange(
            new Room { ID = 901, PropertyId = property.Id,
                RoomCategoryId = category.Id, Name = "901", Status = 1, Occupancy = 3 },
            new Room { ID = 902, PropertyId = property.Id,
                RoomCategoryId = category.Id, Name = "902", Status = 1, Occupancy = 3 });
        await db.SaveChangesAsync();
        var service = new ReservationService(db, new RoomAvailabilityService(db),
            audit: new HotelAuditService(db, NullLogger<HotelAuditService>.Instance));
        return (db, connection, service, property.Id, category.Id);
    }

    [Fact]
    public async Task ManualReservation_AmendsDatesRoomAndGuestsWithAudit()
    {
        var (db, connection, service, propertyId, categoryId) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var booking = new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomId = 901, AssignedRoomId = 901, RoomName = "901",
            AssignedRoomName = "901", GuestName = "Original Guest",
            MobileNo = "9000000011", CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Adults = 1, Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var error = await service.AmendAsync(new ReservationAmendment(
            booking.Id, propertyId, "Updated Guest", "9000000011", "updated@example.com",
            DateTime.Today.AddDays(7), DateTime.Today.AddDays(9),
            902, 2, 0, "CP", "Late arrival"), "FrontDeskLead");

        Assert.Null(error);
        Assert.Equal(902, booking.AssignedRoomId);
        Assert.Equal(DateTime.Today.AddDays(9), booking.CheckOutDate);
        Assert.Equal(2, booking.Adults);
        Assert.Equal("CP", booking.BoardPlan);
        Assert.Equal("Updated Guest", booking.GuestName);
        Assert.Single(await db.HotelAuditLogs.Where(log =>
            log.EntityId == booking.Id.ToString() && log.Action == "ReservationAmended").ToListAsync());
    }

    [Fact]
    public async Task SoldOutAmendment_LeavesEveryBookingFieldUntouched()
    {
        var (db, connection, service, propertyId, categoryId) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var arrival = DateTime.Today.AddDays(8);
        var booking = new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomId = 901, AssignedRoomId = 901, RoomName = "901",
            GuestName = "Original Guest", MobileNo = "9000000012",
            CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Adults = 1, Status = BookingStatus.Confirmed
        };
        db.GuestBookings.AddRange(booking, new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomId = 902, AssignedRoomId = 902, RoomName = "902",
            GuestName = "Other Guest", MobileNo = "9000000013",
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(2),
            Adults = 1, Status = BookingStatus.Confirmed
        });
        await db.SaveChangesAsync();

        var error = await service.AmendAsync(new ReservationAmendment(
            booking.Id, propertyId, "Changed Name", "9000000012", "",
            arrival, arrival.AddDays(1), 902, 2, 0, "EP", ""),
            "FrontDeskLead");

        Assert.NotNull(error);
        Assert.Equal("Original Guest", booking.GuestName);
        Assert.Equal(901, booking.RoomId);
        Assert.Equal(DateTime.Today.AddDays(5), booking.CheckInDate);
        Assert.Empty(await db.HotelAuditLogs.ToListAsync());
    }

    [Fact]
    public async Task QuotedReservation_AllowsContactAndSameCategoryRoomButFreezesPriceInputs()
    {
        var (db, connection, service, propertyId, categoryId) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var booking = new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomName = "Suite", GuestName = "Quoted Guest",
            MobileNo = "9000000014", CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Adults = 2, Status = BookingStatus.Confirmed,
            GrandTotal = 5600m, PaymentGuaranteeType = "PayAtHotel"
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        db.InventoryHolds.Add(new InventoryHold
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            GuestBookingId = booking.Id, Status = InventoryHold.Consumed,
            CheckInDate = booking.CheckInDate, CheckOutDate = booking.CheckOutDate,
            QuoteSnapshotJson = "{}"
        });
        await db.SaveChangesAsync();

        var blocked = await service.AmendAsync(new ReservationAmendment(
            booking.Id, propertyId, "Quoted Guest", booking.MobileNo, "",
            booking.CheckInDate.AddDays(1), booking.CheckOutDate.AddDays(1),
            null, 2, 0, "EP", ""), "FrontDeskLead");
        Assert.Contains("new quote", blocked, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(DateTime.Today.AddDays(5), booking.CheckInDate);

        var contact = await service.AmendAsync(new ReservationAmendment(
            booking.Id, propertyId, "Corrected Guest", booking.MobileNo, "",
            booking.CheckInDate, booking.CheckOutDate,
            902, 2, 0, "EP", "Quiet room"), "FrontDeskLead");
        Assert.Null(contact);
        Assert.Equal("Corrected Guest", booking.GuestName);
        Assert.Equal(902, booking.AssignedRoomId);
        Assert.Equal("Suite", booking.RoomName);
        Assert.Equal(5600m, booking.GrandTotal);

        var otherCategory = new RoomCategory
        {
            PropertyId = propertyId, CategoryName = "Villa", ShortCode = "VIL"
        };
        db.RoomCategories.Add(otherCategory);
        await db.SaveChangesAsync();
        db.Room.Add(new Room
        {
            ID = 903, PropertyId = propertyId, RoomCategoryId = otherCategory.Id,
            Name = "903", Status = 1, Occupancy = 3
        });
        await db.SaveChangesAsync();
        Assert.Contains("new quote", await service.AssignRoomAsync(booking.Id, 903),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(902, booking.AssignedRoomId);
    }

    [Fact]
    public async Task UnassignedCategoryAmendment_ChecksInventoryAndPropertyBoundary()
    {
        var (db, connection, service, propertyId, categoryId) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var arrival = DateTime.Today.AddDays(8);
        var booking = new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomName = "Suite", GuestName = "Unassigned Guest",
            MobileNo = "9000000015", CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Status = BookingStatus.Pending
        };
        db.GuestBookings.AddRange(booking,
            new GuestBooking
            {
                PropertyId = propertyId, RoomCategoryId = categoryId,
                GuestName = "Occupant One", MobileNo = "9000000016",
                CheckInDate = arrival, CheckOutDate = arrival.AddDays(1),
                Status = BookingStatus.Confirmed
            },
            new GuestBooking
            {
                PropertyId = propertyId, RoomCategoryId = categoryId,
                GuestName = "Occupant Two", MobileNo = "9000000017",
                CheckInDate = arrival, CheckOutDate = arrival.AddDays(1),
                Status = BookingStatus.Confirmed
            });
        await db.SaveChangesAsync();
        var change = new ReservationAmendment(booking.Id, propertyId,
            booking.GuestName, booking.MobileNo, "",
            arrival, arrival.AddDays(1), null, 1, 0, "EP", "");

        Assert.NotNull(await service.AmendAsync(change with { PropertyId = propertyId + 1 }));
        Assert.NotNull(await service.AmendAsync(change));
        Assert.Equal(DateTime.Today.AddDays(5), booking.CheckInDate);
    }

    [Fact]
    public async Task ContactCorrection_RelinksGuestProfileWithinTenant()
    {
        var (db, connection, service, propertyId, categoryId) = await SetupAsync();
        await using var _ = connection;
        await using var __ = db;
        var tenantId = await db.HotelProperties.Where(p => p.Id == propertyId)
            .Select(p => p.TenantId).SingleAsync();
        var oldProfile = new GuestProfile
        {
            TenantId = tenantId, FullName = "Contact Guest",
            MobileNo = "9000000021", VipTier = GuestVipTier.Standard
        };
        db.GuestProfiles.Add(oldProfile);
        await db.SaveChangesAsync();
        var booking = new GuestBooking
        {
            PropertyId = propertyId, RoomCategoryId = categoryId,
            RoomName = "Suite", GuestName = "Contact Guest",
            MobileNo = oldProfile.MobileNo, GuestProfileId = oldProfile.Id,
            CheckInDate = DateTime.Today.AddDays(5),
            CheckOutDate = DateTime.Today.AddDays(6),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        var error = await service.AmendAsync(new ReservationAmendment(
            booking.Id, propertyId, "Contact Guest", "9000000022", "new@example.com",
            booking.CheckInDate, booking.CheckOutDate,
            null, 1, 0, "EP", ""), "FrontDeskLead");

        Assert.Null(error);
        Assert.NotEqual(oldProfile.Id, booking.GuestProfileId);
        Assert.Equal("9000000021", oldProfile.MobileNo);
        Assert.Equal(tenantId, (await db.GuestProfiles.SingleAsync(p =>
            p.Id == booking.GuestProfileId)).TenantId);
    }
}
