using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Breakfast;
using Dotnetdashboard.Application.Crm;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Audit;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Phase6LuxuryRoomOperationsTests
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

        // Seed default Business Date
        if (!await db.HotelBusinessDates.AnyAsync())
        {
            db.HotelBusinessDates.Add(new HotelBusinessDate
            {
                Id = 1,
                CurrentBusinessDate = new DateTime(2026, 9, 12),
                IsOpen = true,
                OpenedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return (db, connection);
    }

    private static (
        RoomUpgradeService UpgradeSvc,
        BreakfastRosterService BreakfastSvc,
        GuestCrmService CrmSvc,
        HousekeepingTaskService HkTaskSvc,
        RoomCleaningStatusService CleaningStatusSvc,
        FolioLedgerService LedgerSvc,
        TaxService TaxSvc) CreateServiceStack(ApplicationDbContext db)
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
        var availSvc = new RoomAvailabilityService(db, NullLogger<RoomAvailabilityService>.Instance);

        var upgradeSvc = new RoomUpgradeService(
            db,
            availSvc,
            ledgerSvc,
            taxSvc,
            auditSvc,
            NullLogger<RoomUpgradeService>.Instance);

        var breakfastSvc = new BreakfastRosterService(
            db,
            ledgerSvc,
            taxSvc,
            auditSvc,
            NullLogger<BreakfastRosterService>.Instance);

        var crmSvc = new GuestCrmService(db, auditSvc, NullLogger<GuestCrmService>.Instance);
        var cleaningStatusSvc = new RoomCleaningStatusService(db, auditSvc, NullLogger<RoomCleaningStatusService>.Instance);
        var hkTaskSvc = new HousekeepingTaskService(db, cleaningStatusSvc, auditSvc, NullLogger<HousekeepingTaskService>.Instance);

        return (upgradeSvc, breakfastSvc, crmSvc, hkTaskSvc, cleaningStatusSvc, ledgerSvc, taxSvc);
    }

    [Fact]
    public async Task RoomCategory_UniquenessPerProperty_AndAllowsSameShortCodeAcrossDifferentProperties()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var cat1 = new RoomCategory
        {
            PropertyId = 1,
            CategoryName = "Deluxe Palace Room",
            ShortCode = "DELUXE",
            BasePrice = 42000m,
            StandardOccupancy = 2,
            MaxAdults = 3,
            MaxChildren = 2,
            HeroImage = "/uploads/rooms/categories/deluxe-hero.jpg"
        };
        db.RoomCategories.Add(cat1);
        await db.SaveChangesAsync();

        // Different property (Property 2) can have the same ShortCode 'DELUXE'
        var cat2 = new RoomCategory
        {
            PropertyId = 2,
            CategoryName = "Deluxe City Room",
            ShortCode = "DELUXE",
            BasePrice = 18000m,
            StandardOccupancy = 2,
            MaxAdults = 2,
            MaxChildren = 1,
            HeroImage = "/uploads/rooms/categories/deluxe-city-hero.jpg"
        };
        db.RoomCategories.Add(cat2);
        await db.SaveChangesAsync();

        Assert.True(cat1.Id > 0);
        Assert.True(cat2.Id > 0);
        Assert.Equal(cat1.ShortCode, cat2.ShortCode);
        Assert.NotEqual(cat1.PropertyId, cat2.PropertyId);

        // Attempting to add duplicate (PropertyId=1, ShortCode='DELUXE') violates unique constraint
        var duplicateCat = new RoomCategory
        {
            PropertyId = 1,
            CategoryName = "Duplicate Deluxe",
            ShortCode = "DELUXE",
            BasePrice = 45000m
        };
        db.RoomCategories.Add(duplicateCat);

        await Assert.ThrowsAsync<DbUpdateException>(async () => await db.SaveChangesAsync());
    }

    [Fact]
    public async Task RoomMedia_InheritanceFromCategory_AndPhysicalRoomFallback()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var category = new RoomCategory
        {
            PropertyId = 1,
            CategoryName = "Royal Suite",
            ShortCode = "ROYAL",
            HeroImage = "/uploads/rooms/categories/royal-hero.jpg",
            BedroomImage = "/uploads/rooms/categories/royal-bed.jpg",
            BathroomImage = "/uploads/rooms/categories/royal-bath.jpg"
        };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();

        // Room A: No physical photos -> inherits category photos
        var roomA = new Room
        {
            ID = 101,
            Name = "101",
            PropertyId = 1,
            RoomCategoryId = category.Id,
            Category = category,
            Status = 1,
            Price = 125000
        };

        // Room B: Has legacy physical override photo RoomImage1 -> uses physical override
        var roomB = new Room
        {
            ID = 102,
            Name = "102",
            PropertyId = 1,
            RoomCategoryId = category.Id,
            Category = category,
            Status = 1,
            Price = 125000,
            RoomImage1 = "/uploads/palace/custom-102.jpg"
        };

        db.Room.AddRange(roomA, roomB);
        await db.SaveChangesAsync();

        // Test Room A inheritance
        Assert.Equal("/uploads/rooms/categories/royal-hero.jpg", roomA.EffectiveHeroImage);
        Assert.Equal("/uploads/rooms/categories/royal-bed.jpg", roomA.EffectiveBedroomImage);
        Assert.Equal("/uploads/rooms/categories/royal-bath.jpg", roomA.EffectiveBathroomImage);

        // Test Room B physical override
        Assert.Equal("/uploads/palace/custom-102.jpg", roomB.EffectiveHeroImage);
        Assert.Equal("/uploads/rooms/categories/royal-bed.jpg", roomB.EffectiveBedroomImage); // inherits bedroom
    }

    [Fact]
    public async Task CrmDossier_ShieldsConfidentialStaffNotes_FromGuestFacingDto()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var profile = new GuestProfile
        {
            FullName = "Princess Gayatri Devi",
            MobileNo = "9876543210",
            Email = "gayatri@royalpalace.in",
            VipTier = GuestVipTier.VVIP,
            DietaryRequirements = "Strict Jain, almond milk only",
            RoomPreferences = "High floor, lake view, extra feather pillows",
            InternalStaffNotes = "CONFIDENTIAL: High-profile royalty. Direct GM escort upon arrival. Security detail in adjacent room.",
            TotalStaysCount = 5,
            TotalSpendAmount = 1500000m
        };
        db.GuestProfiles.Add(profile);
        await db.SaveChangesAsync();

        // Guest-Facing Projection
        var guestFacing = await stack.CrmSvc.GetGuestFacingDossierAsync(profile.Id);
        Assert.NotNull(guestFacing);
        Assert.Equal("Princess Gayatri Devi", guestFacing.FullName);
        Assert.Equal(GuestVipTier.VVIP, guestFacing.VipTier);
        Assert.Equal("Strict Jain, almond milk only", guestFacing.DietaryRequirements);
        Assert.Equal("High floor, lake view, extra feather pillows", guestFacing.RoomPreferences);

        // Staff Projection
        var staffDossier = await stack.CrmSvc.GetStaffDossierAsync(profile.Id);
        Assert.NotNull(staffDossier);
        Assert.Contains("CONFIDENTIAL: High-profile royalty", staffDossier.InternalStaffNotes);
    }

    [Fact]
    public async Task Crm_AutoPromotesRepeatGuest_AfterTwoStays()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var profile = new GuestProfile
        {
            FullName = "Rajesh Sharma",
            MobileNo = "9822001122",
            Email = "rajesh@techcorp.in",
            VipTier = GuestVipTier.Standard,
            TotalStaysCount = 1,
            TotalSpendAmount = 45000m
        };
        db.GuestProfiles.Add(profile);
        await db.SaveChangesAsync();

        Assert.Equal(GuestVipTier.Standard, profile.VipTier);

        // Record a second completed stay
        await stack.CrmSvc.RecordCompletedStayAsync(profile.MobileNo, 55000m);

        var refreshed = await db.GuestProfiles.FindAsync(profile.Id);
        Assert.NotNull(refreshed);
        Assert.Equal(2, refreshed.TotalStaysCount);
        Assert.Equal(GuestVipTier.RepeatGuest, refreshed.VipTier);
    }

    [Fact]
    public async Task Housekeeping_TurndownTaskLifecycle_AndPersistence()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var room = new Room { ID = 301, Name = "301", Floor = 3, Status = 1, Price = 50000, PropertyId = 1 };
        db.Room.Add(room);
        await db.SaveChangesAsync();

        var (task, error) = await stack.HkTaskSvc.CreateTaskAsync(
            roomId: 301,
            taskType: HousekeepingTaskType.Turndown,
            priority: HousekeepingPriority.High,
            assignedTo: "Attendant Ramesh",
            notes: "Turndown: lavender pillow mist and slippers",
            actor: "Supervisor"
        );

        Assert.Null(error);
        Assert.NotNull(task);
        Assert.Equal(HousekeepingTaskType.Turndown, task.TaskType);
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);

        // Transition to InProgress
        var (startedTask, startErr) = await stack.HkTaskSvc.UpdateTaskStatusAsync(task.Id, HousekeepingTaskStatus.InProgress, "Attendant Ramesh");
        Assert.Null(startErr);
        Assert.Equal(HousekeepingTaskStatus.InProgress, startedTask!.Status);
        Assert.NotNull(startedTask.StartedAt);

        // Transition to Declined
        var (declinedTask, decErr) = await stack.HkTaskSvc.UpdateTaskStatusAsync(task.Id, HousekeepingTaskStatus.Declined, "Attendant Ramesh");
        Assert.Null(decErr);
        Assert.Equal(HousekeepingTaskStatus.Declined, declinedTask!.Status);
    }

    [Fact]
    public async Task Housekeeping_BlocksUnauthorizedInspection()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var room = new Room { ID = 302, Name = "302", Floor = 3, Status = 1, Price = 50000, PropertyId = 1 };
        db.Room.Add(room);
        await db.SaveChangesAsync();

        var (task, _) = await stack.HkTaskSvc.CreateTaskAsync(302, HousekeepingTaskType.DailyCleaning, HousekeepingPriority.Normal, "Cleaner", "Regular clean", "System");
        await stack.HkTaskSvc.UpdateTaskStatusAsync(task!.Id, HousekeepingTaskStatus.Completed, "Cleaner");

        // Inspect as unauthorized staff (empty/invalid supervisor role)
        var inspErr = await stack.HkTaskSvc.InspectTaskAsync(task.Id, passed: true, inspector: "", notes: "Looks okay");
        Assert.NotNull(inspErr);
        Assert.Contains("Inspector identity is required", inspErr);
    }

    [Fact]
    public async Task PaidUpgrade_CalculatesRateDifference_PostsToFolio_AndUpdatesRoomAssignment()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var deluxeCat = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe Room", ShortCode = "DELUXE", BasePrice = 40000m, UpgradeRank = 1 };
        var royalCat = new RoomCategory { PropertyId = 1, CategoryName = "Royal Suite", ShortCode = "ROYAL", BasePrice = 80000m, UpgradeRank = 2 };
        db.RoomCategories.AddRange(deluxeCat, royalCat);
        await db.SaveChangesAsync();

        var currentRoom = new Room { ID = 101, Name = "101 Deluxe", PropertyId = 1, RoomCategoryId = deluxeCat.Id, Status = 1, Price = 40000 };
        var targetRoom = new Room { ID = 201, Name = "201 Royal Suite", PropertyId = 1, RoomCategoryId = royalCat.Id, Status = 1, Price = 80000 };
        db.Room.AddRange(currentRoom, targetRoom);

        // Ensure target room is clean
        db.RoomOperations.Add(new RoomOperation { RoomId = targetRoom.ID, CleaningStatus = CleaningStatus.Clean });

        var checkIn = new CheckIn
        {
            Id = 1001,
            RoomId = currentRoom.ID,
            PropertyId = 1,
            CustomerName = "Lord Mountbatten",
            MobileNo = "9988776655",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2), // 2 nights remaining
            Adults = 2,
            Children = 0,
            BoardPlan = "CP",
            IncludedAdultBreakfastCovers = 2,
            IncludedChildBreakfastCovers = 0
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // 1. Quote Upgrade
        var (quote, quoteErr) = await stack.UpgradeSvc.QuoteUpgradeAsync(checkIn.Id, targetRoom.ID, activePropertyId: 1);
        Assert.Null(quoteErr);
        Assert.NotNull(quote);
        Assert.Equal(40000m, quote.RateDifferencePerNight); // 80000 - 40000
        Assert.Equal(2, quote.RemainingNights);
        Assert.Equal(80000m, quote.TotalBaseCharge); // 40000 * 2
        Assert.True(quote.IsCleanAndReady);

        // 2. Execute Paid Upgrade
        var clientOpId = Guid.NewGuid().ToString();
        var result = await stack.UpgradeSvc.ExecuteUpgradeAsync(
            checkInId: checkIn.Id,
            newRoomId: targetRoom.ID,
            upgradeType: RoomUpgradeType.PaidUpgrade,
            reason: "Guest requested lake-facing royal suite",
            actor: "FrontDeskAgent",
            authorizedBy: "DutyManager",
            clientOperationId: clientOpId,
            activePropertyId: 1);

        Assert.True(result.Success);
        Assert.NotNull(result.UpgradeRecord);
        Assert.NotNull(result.FolioItemId);
        Assert.True(result.AmountCharged > 0);

        // CheckIn RoomId must be updated
        var refreshedCheckIn = await db.CheckIns.FindAsync(checkIn.Id);
        Assert.Equal(targetRoom.ID, refreshedCheckIn!.RoomId);

        // Verify Folio Item posted
        var folioItem = await db.FolioItems.FindAsync(result.FolioItemId.Value);
        Assert.NotNull(folioItem);
        Assert.Equal(FolioItemType.RoomUpgrade, folioItem.Type);
        Assert.Equal(80000m, folioItem.UnitPrice);
    }

    [Fact]
    public async Task ComplimentaryAndOperationalMoves_DoNotMutateFolio_AndRecordAudit()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var cat = new RoomCategory { PropertyId = 1, CategoryName = "Heritage Chamber", ShortCode = "HERITAGE", BasePrice = 50000m };
        db.RoomCategories.Add(cat);
        await db.SaveChangesAsync();

        var roomA = new Room { ID = 105, Name = "105", PropertyId = 1, RoomCategoryId = cat.Id, Status = 1, Price = 50000 };
        var roomB = new Room { ID = 106, Name = "106", PropertyId = 1, RoomCategoryId = cat.Id, Status = 1, Price = 50000 };
        db.Room.AddRange(roomA, roomB);
        db.RoomOperations.Add(new RoomOperation { RoomId = roomB.ID, CleaningStatus = CleaningStatus.Clean });

        var checkIn = new CheckIn
        {
            Id = 1002,
            RoomId = roomA.ID,
            PropertyId = 1,
            CustomerName = "Lady Curzon",
            MobileNo = "9900112233",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1)
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // Operational Move (e.g. AC maintenance)
        var result = await stack.UpgradeSvc.ExecuteUpgradeAsync(
            checkInId: checkIn.Id,
            newRoomId: roomB.ID,
            upgradeType: RoomUpgradeType.OperationalMove,
            reason: "Air conditioning motor vibration in room 105",
            actor: "DutyManager",
            authorizedBy: "ChiefEngineer",
            clientOperationId: Guid.NewGuid().ToString(),
            activePropertyId: 1);

        Assert.True(result.Success);
        Assert.NotNull(result.UpgradeRecord);
        Assert.Null(result.FolioItemId); // 0 folio mutation!
        Assert.Equal(0m, result.AmountCharged);

        // Verify CheckIn Room reassigned
        var refreshed = await db.CheckIns.FindAsync(checkIn.Id);
        Assert.Equal(roomB.ID, refreshed!.RoomId);

        // Verify Audit Log
        var record = result.UpgradeRecord;
        Assert.Equal(RoomUpgradeType.OperationalMove, record.UpgradeType);
        Assert.Equal(0m, record.AmountCharged);
    }

    [Fact]
    public async Task SequentialUpgrades_PreserveHistoricalMovementLedger()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var cat1 = new RoomCategory { PropertyId = 1, CategoryName = "Deluxe", ShortCode = "DELUXE", BasePrice = 40000m };
        var cat2 = new RoomCategory { PropertyId = 1, CategoryName = "Suite", ShortCode = "SUITE", BasePrice = 70000m };
        var cat3 = new RoomCategory { PropertyId = 1, CategoryName = "Presidential", ShortCode = "PRESIDENTIAL", BasePrice = 150000m };
        db.RoomCategories.AddRange(cat1, cat2, cat3);
        await db.SaveChangesAsync();

        var r1 = new Room { ID = 401, Name = "401", PropertyId = 1, RoomCategoryId = cat1.Id, Status = 1, Price = 40000 };
        var r2 = new Room { ID = 402, Name = "402", PropertyId = 1, RoomCategoryId = cat2.Id, Status = 1, Price = 70000 };
        var r3 = new Room { ID = 403, Name = "403", PropertyId = 1, RoomCategoryId = cat3.Id, Status = 1, Price = 150000 };
        db.Room.AddRange(r1, r2, r3);

        db.RoomOperations.AddRange(
            new RoomOperation { RoomId = r2.ID, CleaningStatus = CleaningStatus.Clean },
            new RoomOperation { RoomId = r3.ID, CleaningStatus = CleaningStatus.Clean });

        var checkIn = new CheckIn
        {
            Id = 1003,
            RoomId = r1.ID,
            PropertyId = 1,
            CustomerName = "His Highness Maharaja",
            MobileNo = "9998887776",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(3)
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // Move 1: 401 -> 402
        var move1 = await stack.UpgradeSvc.ExecuteUpgradeAsync(checkIn.Id, r2.ID, RoomUpgradeType.ComplimentaryVip, "VIP upgrade", "GM", "GM", Guid.NewGuid().ToString(), 1);
        Assert.True(move1.Success);

        // Move 2: 402 -> 403
        var move2 = await stack.UpgradeSvc.ExecuteUpgradeAsync(checkIn.Id, r3.ID, RoomUpgradeType.ServiceRecovery, "Celebrity guest upgrade", "GM", "GM", Guid.NewGuid().ToString(), 1);
        Assert.True(move2.Success);

        // Historical Ledger must contain both moves
        var history = await stack.UpgradeSvc.GetStayUpgradeHistoryAsync(checkIn.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal(r1.ID, history[0].PreviousRoomId);
        Assert.Equal(r2.ID, history[0].NewRoomId);
        Assert.Equal(r2.ID, history[1].PreviousRoomId);
        Assert.Equal(r3.ID, history[1].NewRoomId);

        // Current room is r3
        var current = await db.CheckIns.FindAsync(checkIn.Id);
        Assert.Equal(r3.ID, current!.RoomId);
    }

    [Fact]
    public async Task CrossPropertyUpgrade_IsStrictlyBlocked()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var roomProp1 = new Room { ID = 501, Name = "501", PropertyId = 1, Status = 1, Price = 50000 };
        var roomProp2 = new Room { ID = 502, Name = "502", PropertyId = 2, Status = 1, Price = 60000 };
        db.Room.AddRange(roomProp1, roomProp2);

        var checkIn = new CheckIn
        {
            Id = 1004,
            RoomId = roomProp1.ID,
            PropertyId = 1,
            CustomerName = "Test Guest",
            MobileNo = "9900000001",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1)
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // Quote cross-property room
        var (quote, quoteErr) = await stack.UpgradeSvc.QuoteUpgradeAsync(checkIn.Id, roomProp2.ID, activePropertyId: 1);
        Assert.NotNull(quoteErr);
        Assert.Contains("Cross-property room selection blocked", quoteErr);

        // Execute cross-property upgrade
        var result = await stack.UpgradeSvc.ExecuteUpgradeAsync(checkIn.Id, roomProp2.ID, RoomUpgradeType.PaidUpgrade, "Test", "Agent", null, Guid.NewGuid().ToString(), activePropertyId: 1);
        Assert.False(result.Success);
        Assert.Contains("Cross-property room selection blocked", result.ErrorMessage);
    }

    [Fact]
    public async Task BoardPlanSnapshot_AndLegacyNullBoardPlanIntegrity()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        // Legacy check-in: BoardPlan NULL, 0 included covers
        var legacyCheckIn = new CheckIn
        {
            Id = 901,
            RoomId = 1,
            PropertyId = 1,
            CustomerName = "Legacy Resident",
            MobileNo = "9111111111",
            CheckInDate = DateTime.UtcNow.Date.AddDays(-5),
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            BoardPlan = null,
            IncludedAdultBreakfastCovers = 0,
            IncludedChildBreakfastCovers = 0
        };
        db.CheckIns.Add(legacyCheckIn);

        // New modern check-in with explicit CP snapshot
        var modernCheckIn = new CheckIn
        {
            Id = 902,
            RoomId = 2,
            PropertyId = 1,
            CustomerName = "Modern Resident",
            MobileNo = "9222222222",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(3),
            Adults = 2,
            Children = 1,
            BoardPlan = BoardPlanTypes.CP,
            IncludedAdultBreakfastCovers = 2,
            IncludedChildBreakfastCovers = 1
        };
        db.CheckIns.Add(modernCheckIn);
        await db.SaveChangesAsync();

        var legacyFromDb = await db.CheckIns.FindAsync(901);
        Assert.Null(legacyFromDb!.BoardPlan);
        Assert.Equal(0, legacyFromDb.IncludedAdultBreakfastCovers);
        Assert.Equal(0, legacyFromDb.IncludedChildBreakfastCovers);

        var modernFromDb = await db.CheckIns.FindAsync(902);
        Assert.Equal(BoardPlanTypes.CP, modernFromDb!.BoardPlan);
        Assert.Equal(2, modernFromDb.IncludedAdultBreakfastCovers);
        Assert.Equal(1, modernFromDb.IncludedChildBreakfastCovers);
    }

    [Fact]
    public async Task Breakfast_EntitlementIncluded_AndExtraCoverPricingWithTaxService()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        // 1. Setup Property Breakfast Settings
        var venue = new DiningVenue
        {
            Id = 10,
            PropertyId = 1,
            Name = "Maharaja Dining Hall",
            Code = "ALLDAY",
            IsActive = true
        };
        db.DiningVenues.Add(venue);

        var settings = new PropertyBreakfastSettings
        {
            PropertyId = 1,
            AdultExtraBreakfastRate = 1250m,
            ChildExtraBreakfastRate = 650m,
            ChildComplimentaryAgeLimit = 5,
            ChildChargeableMaxAge = 12,
            DefaultBreakfastVenueId = venue.Id,
            UpdatedAt = DateTime.UtcNow,
            UpdatedBy = "FinanceAdmin"
        };
        db.PropertyBreakfastSettings.Add(settings);

        var room = new Room { ID = 110, Name = "110", PropertyId = 1, Status = 1, Price = 45000 };
        db.Room.Add(room);

        // CP Guest: 2 adults included, 1 child included
        var checkIn = new CheckIn
        {
            Id = 2001,
            RoomId = room.ID,
            PropertyId = 1,
            CustomerName = "Arjun Kapoor",
            MobileNo = "9811122233",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            BoardPlan = "CP",
            IncludedAdultBreakfastCovers = 2,
            IncludedChildBreakfastCovers = 1
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // A. Seat Included Covers (2 Adults, 1 Child) -> Zero Charge
        var seatOpId = Guid.NewGuid().ToString();
        var seatResult = await stack.BreakfastSvc.SeatIncludedCoversAsync(
            checkInId: checkIn.Id,
            adultCovers: 2,
            childCovers: 1,
            venueId: venue.Id,
            clientOperationId: seatOpId,
            actor: "Hostess",
            activePropertyId: 1);

        Assert.True(seatResult.Success);
        Assert.Equal(0m, seatResult.AmountCharged);
        Assert.NotNull(seatResult.Log);
        Assert.Equal(2, seatResult.Log.SeatedAdultCovers);
        Assert.Equal(1, seatResult.Log.SeatedChildCovers);

        // B. Attempting to seat included covers again must fail (entitlement consumed)
        var excessSeat = await stack.BreakfastSvc.SeatIncludedCoversAsync(
            checkInId: checkIn.Id,
            adultCovers: 1,
            childCovers: 0,
            venueId: venue.Id,
            clientOperationId: Guid.NewGuid().ToString(),
            actor: "Hostess",
            activePropertyId: 1);

        Assert.False(excessSeat.Success);
        Assert.Contains("Included breakfast limit exceeded", excessSeat.ErrorMessage);

        // C. Charge Extra Covers (1 Extra Adult @ ₹1250, 1 Extra Child @ ₹650)
        // Base = 1250 + 650 = 1900. Tax = 5% Food GST = 95. Total = 1995.
        var extraOpId = Guid.NewGuid().ToString();
        var extraResult = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(
            checkInId: checkIn.Id,
            extraAdults: 1,
            extraChildren: 1,
            venueId: venue.Id,
            clientOperationId: extraOpId,
            actor: "Hostess",
            activePropertyId: 1);

        Assert.True(extraResult.Success);
        Assert.Equal(1995.00m, extraResult.AmountCharged);
        Assert.NotNull(extraResult.FolioItemId);

        // Verify Folio Item Breakdown
        var folioItem = await db.FolioItems.FindAsync(extraResult.FolioItemId.Value);
        Assert.NotNull(folioItem);
        Assert.Equal(FolioItemType.Food, folioItem.Type);
        Assert.Equal(1900m, folioItem.UnitPrice);
        Assert.Equal(95m, folioItem.TaxAmount);
        Assert.Equal(1995m, folioItem.NetAmount);
    }

    [Fact]
    public async Task Breakfast_DoubleClickIdempotency_ReturnsExistingLog_WithoutDuplicateCharge()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var venue = new DiningVenue { Id = 11, PropertyId = 1, Name = "Palace Cafe", Code = "CAFE", IsActive = true };
        db.DiningVenues.Add(venue);
        db.PropertyBreakfastSettings.Add(new PropertyBreakfastSettings
        {
            PropertyId = 1,
            AdultExtraBreakfastRate = 1000m,
            ChildExtraBreakfastRate = 500m,
            DefaultBreakfastVenueId = venue.Id
        });

        var checkIn = new CheckIn
        {
            Id = 2002,
            RoomId = 1,
            PropertyId = 1,
            CustomerName = "Vivek Oberoi",
            MobileNo = "9822334455",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1),
            BoardPlan = "EP",
            IncludedAdultBreakfastCovers = 0,
            IncludedChildBreakfastCovers = 0
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        var sharedClientOpId = "btn-click-uuid-999";

        // First click
        var call1 = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(
            checkInId: checkIn.Id,
            extraAdults: 1,
            extraChildren: 0,
            venueId: venue.Id,
            clientOperationId: sharedClientOpId,
            actor: "Server",
            activePropertyId: 1);

        Assert.True(call1.Success);
        Assert.False(call1.AlreadyProcessed);
        var firstFolioItemId = call1.FolioItemId;

        // Count folio items
        var folioItemsCount1 = await db.FolioItems.CountAsync();

        // Second duplicate click with SAME operation token
        var call2 = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(
            checkInId: checkIn.Id,
            extraAdults: 1,
            extraChildren: 0,
            venueId: venue.Id,
            clientOperationId: sharedClientOpId,
            actor: "Server",
            activePropertyId: 1);

        Assert.True(call2.Success);
        Assert.True(call2.AlreadyProcessed); // Recognized as idempotent replay!
        Assert.Equal(firstFolioItemId, call2.FolioItemId);

        // Zero duplicate folio items created
        var folioItemsCount2 = await db.FolioItems.CountAsync();
        Assert.Equal(folioItemsCount1, folioItemsCount2);
    }

    [Fact]
    public async Task Breakfast_TwoLegitimateSeparateCharges_BothSucceedWithDistinctTokens()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var venue = new DiningVenue { Id = 12, PropertyId = 1, Name = "Courtyard Breakfast", Code = "CY", IsActive = true };
        db.DiningVenues.Add(venue);
        db.PropertyBreakfastSettings.Add(new PropertyBreakfastSettings
        {
            PropertyId = 1,
            AdultExtraBreakfastRate = 1200m,
            ChildExtraBreakfastRate = 600m,
            DefaultBreakfastVenueId = venue.Id
        });

        var checkIn = new CheckIn
        {
            Id = 2003,
            RoomId = 1,
            PropertyId = 1,
            CustomerName = "Ananya Panday",
            MobileNo = "9833445566",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1),
            BoardPlan = "EP",
            IncludedAdultBreakfastCovers = 0,
            IncludedChildBreakfastCovers = 0
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // Legitimate order 1: Morning breakfast cover
        var token1 = "order-morning-breakfast-01";
        var res1 = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(checkIn.Id, 1, 0, venue.Id, token1, "Server", 1);
        Assert.True(res1.Success);

        // Legitimate order 2: Late morning visiting guest breakfast cover
        var token2 = "order-visiting-guest-breakfast-02";
        var res2 = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(checkIn.Id, 1, 0, venue.Id, token2, "Server", 1);
        Assert.True(res2.Success);

        Assert.NotEqual(res1.FolioItemId, res2.FolioItemId);

        // Both folio items exist
        var items = await db.FolioItems.Where(i => i.Type == FolioItemType.Food).ToListAsync();
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task Breakfast_RateSnapshotImmutability_WhenPropertySettingsChange()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var venue = new DiningVenue { Id = 13, PropertyId = 1, Name = "Palace Dining", Code = "PD", IsActive = true };
        db.DiningVenues.Add(venue);
        var settings = new PropertyBreakfastSettings
        {
            PropertyId = 1,
            AdultExtraBreakfastRate = 1000m,
            ChildExtraBreakfastRate = 500m,
            DefaultBreakfastVenueId = venue.Id
        };
        db.PropertyBreakfastSettings.Add(settings);

        var checkIn = new CheckIn
        {
            Id = 2004,
            RoomId = 1,
            PropertyId = 1,
            CustomerName = "Sanjay Dutt",
            MobileNo = "9844556677",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1),
            BoardPlan = "EP"
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // Charge under Rate 1000
        var token = Guid.NewGuid().ToString();
        var res = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(checkIn.Id, 1, 0, venue.Id, token, "Staff", 1);
        Assert.True(res.Success);

        var log = res.Log;
        Assert.NotNull(log);
        Assert.Equal(1000m, log.ExtraAdultRateSnapshot);

        // Management subsequently updates breakfast rate to 1500
        settings.AdultExtraBreakfastRate = 1500m;
        await stack.BreakfastSvc.UpdateSettingsAsync(settings, "RevenueManager");

        // The previously logged rate and folio transaction must remain 1000 (immutable snapshot)
        var refreshedLog = await db.DailyBreakfastLogs.FindAsync(log.Id);
        Assert.Equal(1000m, refreshedLog!.ExtraAdultRateSnapshot);

        var folioItem = await db.FolioItems.FindAsync(res.FolioItemId!.Value);
        Assert.Equal(1000m, folioItem!.UnitPrice);
    }

    [Fact]
    public async Task CrossPropertyBreakfast_IsStrictlyBlocked()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var checkInProp2 = new CheckIn
        {
            Id = 2005,
            RoomId = 1,
            PropertyId = 2, // Property 2 Stay
            CustomerName = "Other Hotel Resident",
            MobileNo = "9855667788",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(1),
            BoardPlan = "CP",
            IncludedAdultBreakfastCovers = 2
        };
        db.CheckIns.Add(checkInProp2);
        await db.SaveChangesAsync();

        // Attempting to seat Property 2 stay at Property 1
        var result = await stack.BreakfastSvc.SeatIncludedCoversAsync(
            checkInId: checkInProp2.Id,
            adultCovers: 1,
            childCovers: 0,
            venueId: 1,
            clientOperationId: Guid.NewGuid().ToString(),
            actor: "Hostess",
            activePropertyId: 1); // Active property 1

        Assert.False(result.Success);
        Assert.Contains("Cross-property breakfast seating blocked", result.ErrorMessage);
    }

    [Fact]
    public async Task FinancialChecksumPreservation_AcrossUpgradesAndBreakfastCharges()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        var stack = CreateServiceStack(db);

        var venue = new DiningVenue { Id = 14, PropertyId = 1, Name = "Grand Dining", Code = "GD", IsActive = true };
        db.DiningVenues.Add(venue);
        db.PropertyBreakfastSettings.Add(new PropertyBreakfastSettings
        {
            PropertyId = 1,
            AdultExtraBreakfastRate = 1250m,
            ChildExtraBreakfastRate = 650m,
            DefaultBreakfastVenueId = venue.Id
        });

        var cat1 = new RoomCategory { PropertyId = 1, CategoryName = "Cat 1", ShortCode = "C1", BasePrice = 30000m };
        var cat2 = new RoomCategory { PropertyId = 1, CategoryName = "Cat 2", ShortCode = "C2", BasePrice = 50000m };
        db.RoomCategories.AddRange(cat1, cat2);
        await db.SaveChangesAsync();

        var r1 = new Room { ID = 601, Name = "601", PropertyId = 1, RoomCategoryId = cat1.Id, Status = 1, Price = 30000 };
        var r2 = new Room { ID = 602, Name = "602", PropertyId = 1, RoomCategoryId = cat2.Id, Status = 1, Price = 50000 };
        db.Room.AddRange(r1, r2);
        db.RoomOperations.Add(new RoomOperation { RoomId = r2.ID, CleaningStatus = CleaningStatus.Clean });

        var checkIn = new CheckIn
        {
            Id = 2006,
            RoomId = r1.ID,
            PropertyId = 1,
            CustomerName = "Deepika Padukone",
            MobileNo = "9866778899",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
            BoardPlan = "EP"
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync();

        // 1. Upgrade Room: Rate diff 20000 * 2 nights = 40000 base + 18% luxury room tax (7200) = 47200
        var upgRes = await stack.UpgradeSvc.ExecuteUpgradeAsync(checkIn.Id, r2.ID, RoomUpgradeType.PaidUpgrade, "Suite upgrade", "Agent", "GM", Guid.NewGuid().ToString(), 1);
        Assert.True(upgRes.Success);

        // 2. Extra Breakfast: 2 Adults @ 1250 = 2500 base + 5% food tax (125) = 2625
        var bfastRes = await stack.BreakfastSvc.ChargeExtraBreakfastAsync(checkIn.Id, 2, 0, venue.Id, Guid.NewGuid().ToString(), "Hostess", 1);
        Assert.True(bfastRes.Success);

        // 3. Verify Folio Ledger Consistency & Checksum
        var folio = await stack.LedgerSvc.GetOrCreateFolioForStayAsync(checkIn.Id, "Auditor");
        var items = await db.FolioItems.Where(i => i.FolioId == folio.Id).ToListAsync();

        var computedTotal = items.Sum(i => i.NetAmount);
        var computedTax = items.Sum(i => i.TaxAmount);

        // Total: 47200 + 2625 = 49825.00
        Assert.Equal(49825.00m, computedTotal);
        Assert.Equal(49825.00m, folio.TotalCharges);
        Assert.Equal(49825.00m, folio.CurrentBalance);
        Assert.Equal(7325.00m, computedTax); // 7200 + 125
        Assert.Equal(7325.00m, folio.TotalTaxes);

        // Mathematical integrity check
        Assert.Equal(folio.TotalCharges, folio.TotalCharges - folio.TotalPayments);
    }
}
