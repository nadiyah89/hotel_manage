using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Application.Transport;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.FrontDesk;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class BookingHandoffTests
{
    [Theory]
    [InlineData("Confirmed", "Cancelled", "Cancelled")]
    [InlineData("InService", "InService", "ReviewRequired")]
    public async Task CancellingReservationHandlesLinkedSpaAppointment(
        string appointmentStatus, string expectedAppointmentStatus, string expectedHandoffStatus)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var booking = new GuestBooking
        {
            PropertyId = 1, GuestName = "Spa Guest", MobileNo = "9999999999",
            CheckInDate = DateTime.Today.AddDays(2), CheckOutDate = DateTime.Today.AddDays(4),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        var key = $"BK{booking.Id}_ENH3_Spa";
        db.BookingEnhancementSnapshots.Add(new BookingEnhancementSnapshot
        {
            GuestBookingId = booking.Id, Code = "SPA_EXPERIENCE", DisplayName = "Wellness ritual",
            IsGuaranteed = false, OperationalHandoffType = BookingEnhancementHandoffType.Spa,
            HandoffIdempotencyKey = key
        });
        await db.SaveChangesAsync();
        var handoff = new BookingHandoffService(db, new OperationalAttentionService(db));
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);
        var task = Assert.Single(await db.OperationalAttentionItems.ToListAsync());
        task.Status = OperationalAttentionStatus.Resolved;
        db.SpaBookings.Add(new SpaBooking
        {
            PropertyId = booking.PropertyId, GuestName = booking.GuestName,
            IdempotencyKey = key, Status = appointmentStatus
        });
        await db.SaveChangesAsync();

        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));

        Assert.Equal(expectedAppointmentStatus, Assert.Single(await db.SpaBookings.ToListAsync()).Status);
        Assert.Equal(expectedHandoffStatus,
            Assert.Single(await db.BookingEnhancementSnapshots.ToListAsync()).HandoffStatus);
        if (expectedHandoffStatus == "ReviewRequired")
        {
            Assert.Contains(await db.OperationalAttentionItems.ToListAsync(), item =>
                item.PropertyId == booking.PropertyId && item.Department == "Wellness" &&
                item.Status == OperationalAttentionStatus.Open);
        }
    }

    [Fact]
    public async Task LegacySystemValetTemplateGainsHandoffWithoutChangingCustomTemplate()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var standard = new PropertyBookingEnhancement
        {
            PropertyId = 1, Code = "VALET_PARKING",
            DisplayName = "Dedicated Secure Valet & EV Charging Reserve",
            LastModifiedBy = "System", OperationalHandoffType = BookingEnhancementHandoffType.None
        };
        var custom = new PropertyBookingEnhancement
        {
            PropertyId = 2, Code = "VALET_PARKING",
            DisplayName = standard.DisplayName,
            LastModifiedBy = "Manager", OperationalHandoffType = BookingEnhancementHandoffType.None
        };
        db.PropertyBookingEnhancements.AddRange(standard, custom);
        await db.SaveChangesAsync();

        var catalog = new PropertyBookingEnhancementService(db,
            new Dotnetdashboard.Application.Configuration.PropertyConfigurationService(db));
        await catalog.EnsureDefaultsForPropertyAsync(1);
        await catalog.EnsureDefaultsForPropertyAsync(2);

        Assert.Equal(BookingEnhancementHandoffType.Valet, standard.OperationalHandoffType);
        Assert.Equal(BookingEnhancementHandoffType.None, custom.OperationalHandoffType);
    }

    [Fact]
    public async Task ValetReservationReachesPropertyQueueAndClosesOnCancellation()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var booking = new GuestBooking
        {
            PropertyId = 1, GuestName = "Parking Guest", MobileNo = "9999999999",
            CheckInDate = DateTime.Today.AddDays(5), CheckOutDate = DateTime.Today.AddDays(7),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        db.BookingEnhancementSnapshots.Add(new BookingEnhancementSnapshot
        {
            GuestBookingId = booking.Id, Code = "VALET_PARKING", DisplayName = "Valet parking",
            IsGuaranteed = true, OperationalHandoffType = BookingEnhancementHandoffType.Valet,
            HandoffIdempotencyKey = $"BK{booking.Id}_ENH7_Valet"
        });
        await db.SaveChangesAsync();

        var handoff = new BookingHandoffService(db, new OperationalAttentionService(db));
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);

        var task = Assert.Single(await db.OperationalAttentionItems.ToListAsync());
        Assert.Equal(1, task.PropertyId);
        Assert.Equal("Valet", task.Department);
        Assert.Equal(OperationalAttentionStatus.Open, task.Status);
        Assert.Equal("Dispatched", Assert.Single(await db.BookingEnhancementSnapshots.ToListAsync()).HandoffStatus);

        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));
        Assert.Equal(OperationalAttentionStatus.Resolved, task.Status);
        Assert.Equal("Cancelled", Assert.Single(await db.BookingEnhancementSnapshots.ToListAsync()).HandoffStatus);
    }

    [Fact]
    public async Task GuaranteedTransferAppearsOnlyInItsPropertyTransportQueue()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var tenant = new Tenant { TenantCode = "TRANSFER", Name = "Transfer test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var hotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "T1", Name = "Transfer Hotel" };
        var otherHotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "T2", Name = "Other Hotel" };
        db.HotelProperties.AddRange(hotel, otherHotel);
        await db.SaveChangesAsync();
        db.Room.Add(new Dotnetdashboard.Models.Room.Room
        {
            ID = 9901, PropertyId = otherHotel.Id, Name = "Other-101", Status = 1
        });
        await db.SaveChangesAsync();
        var occasions = new SpecialOccasionService(db);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => occasions.RegisterOccasionAsync(
            new SpecialOccasion { RoomId = 9901, GuestName = "Wrong hotel", OccasionType = "Birthday" },
            hotel.Id));

        var booking = new GuestBooking
        {
            PropertyId = hotel.Id, GuestName = "Transfer Guest", MobileNo = "9999999999",
            CheckInDate = DateTime.Today.AddDays(5), CheckOutDate = DateTime.Today.AddDays(7),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        db.BookingEnhancementSnapshots.AddRange(
            new BookingEnhancementSnapshot
            {
                GuestBookingId = booking.Id, Code = "AIRPORT_PICKUP", DisplayName = "Airport pickup",
                IsGuaranteed = true, OperationalHandoffType = BookingEnhancementHandoffType.Transport,
                HandoffIdempotencyKey = $"BK{booking.Id}_ENH1_Transport"
            },
            new BookingEnhancementSnapshot
            {
                GuestBookingId = booking.Id, Code = "SPECIAL_OCCASION", DisplayName = "Celebration setup",
                IsGuaranteed = true, OperationalHandoffType = BookingEnhancementHandoffType.SpecialOccasion,
                HandoffIdempotencyKey = $"BK{booking.Id}_ENH2_SpecialOccasion"
            });
        await db.SaveChangesAsync();

        var handoff = new BookingHandoffService(db, new OperationalAttentionService(db));
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);

        var transport = Assert.Single(await db.TransportBookings.ToListAsync());
        Assert.Equal(hotel.Id, transport.PropertyId);
        var operations = new TransportService(db);
        Assert.Single(await operations.GetUpcomingTransportsAsync(hotel.Id));
        Assert.Empty(await operations.GetUpcomingTransportsAsync(otherHotel.Id));
        Assert.Equal("Transport booking not found.", await operations.AssignDriverAsync(
            transport.Id, "Wrong hotel", "9000000000", "CAR1", propertyId: otherHotel.Id));
        Assert.Null(await operations.AssignDriverAsync(
            transport.Id, "Correct hotel", "9000000000", "CAR2", propertyId: hotel.Id));
        Assert.Equal("Dispatched", transport.Status);
        var occasion = Assert.Single(await occasions.GetUpcomingOccasionsAsync(
            DateTime.Today, DateTime.Today.AddDays(7), hotel.Id));
        Assert.Equal(hotel.Id, occasion.PropertyId);
        Assert.Empty(await occasions.GetUpcomingOccasionsAsync(
            DateTime.Today, DateTime.Today.AddDays(7), otherHotel.Id));
        Assert.Equal("Special occasion not found.",
            await occasions.MarkFulfilledAsync(occasion.Id, propertyId: otherHotel.Id));

        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));
        Assert.Equal("Cancelled", transport.Status);
        Assert.Equal("Cancelled", Assert.Single(await db.SpecialOccasions.ToListAsync()).Status);
        Assert.Equal("Cannot fulfil a Cancelled occasion.",
            await occasions.MarkFulfilledAsync(occasion.Id, propertyId: hotel.Id));
        Assert.Empty(await operations.GetUpcomingTransportsAsync(hotel.Id));
        Assert.All(await db.BookingEnhancementSnapshots.ToListAsync(),
            snapshot => Assert.Equal("Cancelled", snapshot.HandoffStatus));
        Assert.All(await db.OperationalAttentionItems.ToListAsync(),
            item => Assert.Equal(OperationalAttentionStatus.Resolved, item.Status));
        await handoff.ProcessHandoffsForBookingAsync(booking.Id);
        Assert.Single(await db.TransportBookings.ToListAsync());
    }

    [Fact]
    public async Task RequestedTransferCreatesOnePropertyScopedReviewItemWithoutSchedulingTransport()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var tenant = new Tenant { TenantCode = "HANDOFF", Name = "Handoff test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "P1", Name = "Test Hotel" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();

        var arrival = DateTime.Today.AddDays(10);
        var booking = new GuestBooking
        {
            PropertyId = property.Id, GuestName = "Test Guest", MobileNo = "9999999999",
            CheckInDate = arrival, CheckOutDate = arrival.AddDays(2), Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        db.BookingEnhancementSnapshots.AddRange(
            new BookingEnhancementSnapshot
            {
                GuestBookingId = booking.Id, Code = "AIRPORT_PICKUP", DisplayName = "Airport pickup",
                IsGuaranteed = false, OperationalHandoffType = BookingEnhancementHandoffType.Transport,
                HandoffIdempotencyKey = $"BK{booking.Id}_ENH1_Transport"
            },
            new BookingEnhancementSnapshot
            {
                GuestBookingId = booking.Id, Code = "LATE_CHECKOUT", DisplayName = "Late checkout",
                IsGuaranteed = false, OperationalHandoffType = BookingEnhancementHandoffType.FrontDeskAttention,
                HandoffIdempotencyKey = $"BK{booking.Id}_ENH2_FrontDeskAttention"
            });
        await db.SaveChangesAsync();

        var service = new BookingHandoffService(db, new OperationalAttentionService(db));
        await service.ProcessHandoffsForBookingAsync(booking.Id);
        await service.ProcessHandoffsForBookingAsync(booking.Id);
        await new OperationalAttentionService(db).EvaluateAsync(DateTime.UtcNow, property.Id);

        Assert.Empty(await db.TransportBookings.ToListAsync());
        var attention = await db.OperationalAttentionItems.ToListAsync();
        Assert.Equal(2, attention.Count);
        Assert.All(attention, item => Assert.Equal(OperationalAttentionStatus.Open, item.Status));
        var transfer = Assert.Single(attention.Where(i => i.Department == "Transport"));
        Assert.Equal(property.Id, transfer.PropertyId);
        Assert.Equal(arrival.AddDays(-1).AddHours(12), transfer.DueAt);
        Assert.Contains("Confirm flight details", transfer.RecommendedAction);
        var departure = Assert.Single(attention.Where(i => i.Department == "FrontDesk"));
        Assert.Equal(booking.CheckOutDate.Date.AddHours(9), departure.DueAt);
        Assert.All(await db.BookingEnhancementSnapshots.ToListAsync(), s => Assert.Equal("Dispatched", s.HandoffStatus));

        Assert.Null(await new ReservationService(db).CancelAsync(booking.Id, "Guest cancelled"));
        Assert.All(await db.OperationalAttentionItems.ToListAsync(),
            item => Assert.Equal(OperationalAttentionStatus.Resolved, item.Status));
        Assert.All(await db.BookingEnhancementSnapshots.ToListAsync(),
            snapshot => Assert.Equal("Cancelled", snapshot.HandoffStatus));
    }

    [Fact]
    public async Task CancellationLeavesStartedTransferForStaffReview()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var booking = new GuestBooking
        {
            PropertyId = 2, GuestName = "Started Guest", MobileNo = "9999999999",
            CheckInDate = DateTime.Today.AddDays(2), CheckOutDate = DateTime.Today.AddDays(3),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        var key = $"BK{booking.Id}_ENH1_Transport";
        var transport = new TransportBooking
        {
            PropertyId = booking.PropertyId, GuestName = booking.GuestName,
            Status = "InProgress", Notes = $"IdempotencyKey: {key}"
        };
        db.TransportBookings.Add(transport);
        await db.SaveChangesAsync();
        db.BookingEnhancementSnapshots.Add(new BookingEnhancementSnapshot
        {
            GuestBookingId = booking.Id, Code = "AIRPORT_PICKUP", DisplayName = "Airport pickup",
            IsGuaranteed = true, OperationalHandoffType = BookingEnhancementHandoffType.Transport,
            HandoffStatus = "Dispatched", HandoffEntityId = transport.Id.ToString(),
            HandoffIdempotencyKey = key
        });
        await db.SaveChangesAsync();

        var reservations = new ReservationService(db);
        Assert.Null(await reservations.CancelAsync(booking.Id, "Guest cancelled"));
        Assert.Equal("InProgress", transport.Status);
        Assert.Equal("ReviewRequired", Assert.Single(await db.BookingEnhancementSnapshots.ToListAsync()).HandoffStatus);
        var review = Assert.Single(await db.OperationalAttentionItems.ToListAsync());
        Assert.Equal(booking.PropertyId, review.PropertyId);
        Assert.Equal(OperationalAttentionSeverity.High, review.Severity);
        Assert.Equal("Cannot cancel a reservation in 'Cancelled' status.",
            await reservations.CancelAsync(booking.Id, "Again"));
        Assert.Single(await db.OperationalAttentionItems.ToListAsync());
    }

    [Fact]
    public async Task NoShowCancelsPendingEnhancementBeforeItCanDispatch()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var booking = new GuestBooking
        {
            PropertyId = 2, GuestName = "No-show Guest", MobileNo = "9999999999",
            CheckInDate = DateTime.Today, CheckOutDate = DateTime.Today.AddDays(1),
            Status = BookingStatus.Confirmed
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();
        db.BookingEnhancementSnapshots.Add(new BookingEnhancementSnapshot
        {
            GuestBookingId = booking.Id, Code = "AIRPORT_PICKUP", DisplayName = "Airport pickup",
            IsGuaranteed = true, OperationalHandoffType = BookingEnhancementHandoffType.Transport,
            HandoffStatus = "Pending"
        });
        await db.SaveChangesAsync();

        Assert.Null(await new ReservationService(db).NoShowAsync(booking.Id));
        Assert.Equal("Cancelled", Assert.Single(await db.BookingEnhancementSnapshots.ToListAsync()).HandoffStatus);
        await new BookingHandoffService(db, new OperationalAttentionService(db))
            .ProcessHandoffsForBookingAsync(booking.Id);
        Assert.Empty(await db.TransportBookings.ToListAsync());
    }
}
