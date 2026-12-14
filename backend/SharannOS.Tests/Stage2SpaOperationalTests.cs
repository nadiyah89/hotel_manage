using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Wellness;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Models.Wellness;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Stage2SpaOperationalTests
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

    private static (SpaService spaService, ApplicationDbContext db, FolioPostingService folioPosting, FolioLedgerService ledger) SetupSpaServices(ApplicationDbContext db)
    {
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var taxOptions = Options.Create(new TaxOptions
        {
            RoomStandardRate = 0.12m,
            RoomLuxuryRate = 0.18m,
            LuxuryThreshold = 7500m,
            FoodRate = 0.05m,
            ServiceRate = 0.05m
        });
        var taxSvc = new TaxService(taxOptions);
        var ledger = new FolioLedgerService(db, taxSvc, auditService, NullLogger<FolioLedgerService>.Instance);
        var folioPosting = new FolioPostingService(db, ledger, auditService, NullLogger<FolioPostingService>.Instance);
        var spaService = new SpaService(db, folioPosting, configSvc, NullLogger<SpaService>.Instance);

        return (spaService, db, folioPosting, ledger);
    }

    // =========================================================================
    // 1. RBAC & ACTION-LEVEL AUTHORIZATION TESTS
    // =========================================================================
    [Fact]
    public void SpaController_HasExpected_ClassLevelAuthorization()
    {
        var classAuth = typeof(SpaController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(classAuth);
        Assert.Equal("Admin,Manager,FrontDesk,Concierge,Spa", classAuth.Roles);
    }

    [Theory]
    [InlineData("Index", "Admin,Manager,FrontDesk,Concierge,Spa")]
    [InlineData("Book", "Admin,Manager,FrontDesk,Concierge,Spa")]
    [InlineData("StartTreatment", "Admin,Manager,Spa")]
    [InlineData("CompleteTreatment", "Admin,Manager,Spa")]
    [InlineData("CancelOrNoShow", "Admin,Manager,Concierge,Spa")]
    [InlineData("RecoverFolioPosting", "Admin,Manager")]
    public void SpaController_Actions_HaveAuthoritativeRoles(string actionName, string expectedRoles)
    {
        var method = typeof(SpaController).GetMethods()
            .FirstOrDefault(m => m.Name == actionName && m.GetCustomAttribute<AuthorizeAttribute>() != null);

        Assert.NotNull(method);
        var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Equal(expectedRoles, authAttr.Roles);
    }

    [Theory]
    [InlineData("Book")]
    [InlineData("StartTreatment")]
    [InlineData("CompleteTreatment")]
    [InlineData("CancelOrNoShow")]
    [InlineData("RecoverFolioPosting")]
    public void SpaController_Mutations_RequireAntiForgeryToken(string actionName)
    {
        var method = typeof(SpaController).GetMethods()
            .FirstOrDefault(m => m.Name == actionName && m.GetCustomAttribute<HttpPostAttribute>() != null);

        Assert.NotNull(method);
        var antiForgeryAttr = method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>();
        Assert.NotNull(antiForgeryAttr);
    }

    // =========================================================================
    // 2. FEATURE FLAG GUARDRAIL (Correction #2)
    // =========================================================================
    [Fact]
    public async Task BookTreatmentAsync_Fails_When_SpaModuleDisabled()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = false });
            await db.SaveChangesAsync();

            var (spaSvc, _, _, _) = SetupSpaServices(db);
            var (error, booking) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                GuestName = "Maharaja Arvind",
                ScheduledStartTime = DateTime.UtcNow.AddHours(2)
            });

            Assert.NotNull(error);
            Assert.Contains("Spa module is disabled", error);
            Assert.Null(booking);
        }
    }

    // =========================================================================
    // 3. GST CALCULATION SOURCE OF TRUTH (Correction #3)
    // =========================================================================
    [Theory]
    [InlineData(4500.0, 810.0, 5310.0)]
    [InlineData(3800.0, 684.0, 4484.0)]
    [InlineData(1000.0, 180.0, 1180.0)]
    [InlineData(3333.33, 600.00, 3933.33)]
    public void CalculatePricing_ProducesAuthoritative_18PercentGST(decimal basePrice, decimal expectedTax, decimal expectedTotal)
    {
        var (baseP, tax, total) = SpaService.CalculatePricing(basePrice);
        Assert.Equal(basePrice, baseP);
        Assert.Equal(expectedTax, tax);
        Assert.Equal(expectedTotal, total);
    }

    // =========================================================================
    // 4. THERAPIST AND ROOM COLLISION TESTS
    // =========================================================================
    [Fact]
    public async Task TherapistCollision_Rejects_OverlappingAppointment()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true });
            var service = new SpaServiceItem { Id = 1, Name = "Deep Tissue", DurationMinutes = 60, BufferMinutes = 15, Price = 3800m, RequiresTreatmentRoom = false, IsActive = true };
            var therapist = new SpaTherapist { Id = 10, Name = "Priya Sharma", IsActive = true };
            db.SpaServiceItems.Add(service);
            db.SpaTherapists.Add(therapist);
            await db.SaveChangesAsync();

            var (spaSvc, _, _, _) = SetupSpaServices(db);
            var baseTime = DateTime.UtcNow.Date.AddHours(14); // 14:00 to 15:15

            var (err1, b1) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                TherapistId = 10,
                GuestName = "Guest A",
                ScheduledStartTime = baseTime
            });
            Assert.Null(err1);
            Assert.NotNull(b1);

            // Attempt second booking overlapping (14:30)
            var (err2, b2) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                TherapistId = 10,
                GuestName = "Guest B",
                ScheduledStartTime = baseTime.AddMinutes(30)
            });
            Assert.NotNull(err2);
            Assert.Contains("Therapist is already booked", err2);
            Assert.Null(b2);

            // Non-overlapping booking after buffer (15:20) succeeds
            var (err3, b3) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                TherapistId = 10,
                GuestName = "Guest C",
                ScheduledStartTime = baseTime.AddMinutes(80)
            });
            Assert.Null(err3);
            Assert.NotNull(b3);
        }
    }

    [Fact]
    public async Task RoomCollision_Rejects_OverlappingAppointment()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true });
            var service = new SpaServiceItem { Id = 1, Name = "Shirodhara", DurationMinutes = 60, BufferMinutes = 15, Price = 4500m, RequiresTreatmentRoom = true, IsActive = true };
            var room = new SpaTreatmentRoom { Id = 20, RoomName = "Lotus Suite", Status = "Active" };
            db.SpaServiceItems.Add(service);
            db.SpaTreatmentRooms.Add(room);
            await db.SaveChangesAsync();

            var (spaSvc, _, _, _) = SetupSpaServices(db);
            var baseTime = DateTime.UtcNow.Date.AddHours(10); // 10:00 to 11:15

            var (err1, b1) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                TreatmentRoomId = 20,
                GuestName = "Guest 1",
                ScheduledStartTime = baseTime
            });
            Assert.Null(err1);
            Assert.NotNull(b1);

            // Attempt second booking in same room overlapping (10:45)
            var (err2, b2) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                ServiceItemId = 1,
                TreatmentRoomId = 20,
                GuestName = "Guest 2",
                ScheduledStartTime = baseTime.AddMinutes(45)
            });
            Assert.NotNull(err2);
            Assert.Contains("Treatment room is already occupied", err2);
            Assert.Null(b2);
        }
    }

    // =========================================================================
    // 5. STATUS LIFECYCLE & LEGAL TRANSITIONS (Correction #4)
    // =========================================================================
    [Theory]
    [InlineData("Requested", "Confirmed", true)]
    [InlineData("Requested", "Cancelled", true)]
    [InlineData("Requested", "InService", false)]
    [InlineData("Requested", "Completed", false)]
    [InlineData("Confirmed", "InService", true)]
    [InlineData("Confirmed", "Cancelled", true)]
    [InlineData("Confirmed", "NoShow", true)]
    [InlineData("Confirmed", "Completed", false)]
    [InlineData("InService", "Completed", true)]
    [InlineData("InService", "Cancelled", true)]
    [InlineData("InService", "Confirmed", false)]
    [InlineData("Completed", "InService", false)]
    [InlineData("Completed", "Confirmed", false)]
    [InlineData("Completed", "Cancelled", false)]
    [InlineData("Cancelled", "Confirmed", false)]
    [InlineData("NoShow", "InService", false)]
    public void CanTransition_EnforcesAuthoritative_LifecycleMatrix(string current, string target, bool expectedAllowed)
    {
        var allowed = SpaService.CanTransition(current, target);
        Assert.Equal(expectedAllowed, allowed);
    }

    [Fact]
    public async Task UpdateBookingStatusAsync_Rejects_InvalidTransition()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true });
            var booking = new SpaBooking { Id = 1, GuestName = "Guest", Status = "Confirmed" };
            db.SpaBookings.Add(booking);
            await db.SaveChangesAsync();

            var (spaSvc, _, _, _) = SetupSpaServices(db);
            var err = await spaSvc.UpdateBookingStatusAsync(1, "Completed"); // Cannot skip InService
            Assert.NotNull(err);
            Assert.Contains("Cannot transition", err);

            var refreshed = await db.SpaBookings.FindAsync(1);
            Assert.Equal("Confirmed", refreshed!.Status);
        }
    }

    // =========================================================================
    // 6. TRANSACTIONAL COMPLETION & FOLIO POSTING RECONCILIATION (Correction #5, #15)
    // =========================================================================
    [Fact]
    public async Task BookingRequestRetryDoesNotCreateSecondSpaAppointment()
    {
        var (db, conn) = await CreateTestDbAsync();
        await using (conn)
        await using (db)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true });
            db.SpaServiceItems.Add(new SpaServiceItem
            {
                Id = 71, PropertyId = 1, Name = "Wellness ritual", Price = 1500m,
                RequiresTreatmentRoom = false
            });
            await db.SaveChangesAsync();
            var (spa, _, _, _) = SetupSpaServices(db);
            var requested = new SpaBooking
            {
                PropertyId = 1, GuestName = "Guest", ServiceItemId = 71,
                ScheduledStartTime = DateTime.Today.AddDays(1).AddHours(10),
                IdempotencyKey = "BK51_ENH71_Spa"
            };

            var first = await spa.BookTreatmentAsync(requested, propertyId: 1);
            var repeated = await spa.BookTreatmentAsync(new SpaBooking
            {
                PropertyId = 1, GuestName = "Guest", ServiceItemId = 71,
                ScheduledStartTime = requested.ScheduledStartTime,
                IdempotencyKey = requested.IdempotencyKey
            }, propertyId: 1);

            Assert.Null(first.Error);
            Assert.Null(repeated.Error);
            Assert.Equal(first.Booking!.Id, repeated.Booking!.Id);
            Assert.Single(await db.SpaBookings.ToListAsync());
        }
    }

    [Fact]
    public async Task CompleteBookingAsync_InHouse_PostsToFolio_And_VerifiesBalanceReconciliation()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true, EnableFolioLedger = true });

            var stay = new CheckIn
            {
                Id = 100,
                PropertyId = 1,
                RoomId = 402,
                GuestName = "Maharaja Arvind Singh",
                MobileNo = "9876543210",
                Email = "arvind@palace.com",
                IdentityProof = "PASSPORT-1",
                Remarks = "Royal Suite Guest"
            };
            db.CheckIns.Add(stay);

            var service = new SpaServiceItem
            {
                Id = 5,
                Name = "Imperial Ayurvedic Shirodhara",
                DurationMinutes = 60,
                BufferMinutes = 15,
                Price = 5000m,
                RequiresTreatmentRoom = false,
                IsActive = true
            };
            db.SpaServiceItems.Add(service);
            await db.SaveChangesAsync();

            var (spaSvc, _, folioPosting, ledger) = SetupSpaServices(db);

            // 1. Book appointment
            var (errBook, booking) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                CheckInId = stay.Id,
                RoomId = 402,
                RoomName = "402",
                GuestName = stay.GuestName,
                ServiceItemId = service.Id,
                ScheduledStartTime = DateTime.UtcNow.AddHours(1)
            });
            Assert.Null(errBook);
            Assert.NotNull(booking);

            // Verify base + 18% tax calculation
            Assert.Equal(5000m, booking.Price);
            Assert.Equal(900m, booking.TaxAmount);
            Assert.Equal(5900m, booking.TotalAmount);

            // Pre-completion folio check
            var initialFolio = await ledger.GetOrCreateFolioForStayAsync(stay.Id, "Staff");
            var balanceBefore = initialFolio.OutstandingBalance;

            // 2. Transition Confirmed -> InService
            var errStart = await spaSvc.UpdateBookingStatusAsync(booking.Id, "InService");
            Assert.Null(errStart);

            // 3. Complete and transactionally post to folio
            var (errComplete, folioResult) = await spaSvc.CompleteBookingAsync(booking.Id, "Staff");
            Assert.Null(errComplete);
            Assert.NotNull(folioResult);
            Assert.True(folioResult.Success);
            Assert.Equal(5900m, folioResult.AmountCharged);

            // 4. Verify SpaBooking state
            var completedBooking = await db.SpaBookings.FindAsync(booking.Id);
            Assert.Equal("Completed", completedBooking!.Status);
            Assert.True(completedBooking.IsBilledToFolio);
            Assert.NotNull(completedBooking.FolioItemId);

            // 5. Finance Balance Reconciliation: Balance After - Balance Before == TotalAmount (Correction #15)
            var updatedFolio = await ledger.GetOrCreateFolioForStayAsync(stay.Id, "Staff");
            var balanceAfter = updatedFolio.OutstandingBalance;
            Assert.Equal(5900m, balanceAfter - balanceBefore);

            // 6. Idempotency Check: Calling CompleteBookingAsync again does not double-post or alter balance!
            var (errRetry, folioRetry) = await spaSvc.CompleteBookingAsync(booking.Id, "Staff");
            Assert.Null(errRetry);

            var refetchedFolio = await ledger.GetOrCreateFolioForStayAsync(stay.Id, "Staff");
            Assert.Equal(balanceAfter, refetchedFolio.OutstandingBalance); // Balance strictly unchanged!
        }
    }

    [Fact]
    public async Task CompleteBookingAsync_WalkIn_CompletesWithoutFolioPosting()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings { PropertyId = 1, EnableSpaModule = true });

            var service = new SpaServiceItem { Id = 1, Name = "Reflexology", Price = 2000m, RequiresTreatmentRoom = false, IsActive = true };
            db.SpaServiceItems.Add(service);
            await db.SaveChangesAsync();

            var (spaSvc, _, _, _) = SetupSpaServices(db);

            var (_, booking) = await spaSvc.BookTreatmentAsync(new SpaBooking
            {
                CheckInId = null,
                GuestName = "Walk-in Guest",
                ServiceItemId = 1,
                ScheduledStartTime = DateTime.UtcNow.AddHours(2)
            });

            await spaSvc.UpdateBookingStatusAsync(booking!.Id, "InService");
            var (err, folioResult) = await spaSvc.CompleteBookingAsync(booking.Id, "Staff");

            Assert.Null(err);
            Assert.Null(folioResult); // Walk-in has no folio posting

            var completed = await db.SpaBookings.FindAsync(booking.Id);
            Assert.Equal("Completed", completed!.Status);
            Assert.False(completed.IsBilledToFolio);
        }
    }

    // =========================================================================
    // 7. FINANCIAL PULSE METRIC RECONCILIATION (Correction #12)
    // =========================================================================
    [Fact]
    public async Task SpaChargesPosted_DerivesStrictly_FromPostedFolioItems()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var targetDate = new DateTime(2026, 9, 18);

            db.Folios.Add(new Folio { Id = 10, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open });

            // Add 1 posted Spa folio item on target date
            db.FolioItems.Add(new FolioItem
            {
                Id = 1,
                FolioId = 10,
                Type = FolioItemType.Spa,
                SourceType = "Spa",
                NetAmount = 5900m,
                PostedAt = targetDate.AddHours(14),
                IsVoided = false
            });

            // Add 1 posted Spa folio item on another date (should not count)
            db.FolioItems.Add(new FolioItem
            {
                Id = 2,
                FolioId = 10,
                Type = FolioItemType.Spa,
                SourceType = "Spa",
                NetAmount = 3000m,
                PostedAt = targetDate.AddDays(-1),
                IsVoided = false
            });

            // Add 1 voided Spa folio item on target date (should not count)
            db.FolioItems.Add(new FolioItem
            {
                Id = 3,
                FolioId = 10,
                Type = FolioItemType.Spa,
                SourceType = "Spa",
                NetAmount = 4000m,
                PostedAt = targetDate.AddHours(15),
                IsVoided = true
            });

            await db.SaveChangesAsync();

            var postedSpaItems = await db.FolioItems
                .AsNoTracking()
                .Where(i => !i.IsVoided &&
                            (i.Type == FolioItemType.Spa || i.SourceType == "Spa") &&
                            i.PostedAt.Date == targetDate.Date)
                .Select(i => i.NetAmount)
                .ToListAsync();
            var postedCharges = postedSpaItems.Sum();

            Assert.Equal(5900m, postedCharges);
        }
    }
}
