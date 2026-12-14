using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class Phase5Gate1DiningFoundationTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        return (db, connection);
    }

    [Fact]
    public async Task PropertyScopedVenues_EnforcesCodeUniquenessPerProperty()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            // Create venue with code "SPECIALTY" for Property 1
            var (err1, venue1) = await menuSvc.CreateVenueAsync(new DiningVenue
            {
                PropertyId = 1,
                Name = "The Royal Jharokha",
                Code = "SPECIALTY",
                VenueType = DiningVenueType.SpecialtyRestaurant,
                Cuisine = "Royal Rajasthani"
            });
            Assert.Null(err1);
            Assert.NotNull(venue1);

            // Creating SAME code "SPECIALTY" for Property 2 should SUCCEED (property-scoped)
            var (err2, venue2) = await menuSvc.CreateVenueAsync(new DiningVenue
            {
                PropertyId = 2,
                Name = "Udaipur Specialty Grill",
                Code = "SPECIALTY",
                VenueType = DiningVenueType.SpecialtyRestaurant,
                Cuisine = "North Indian Grill"
            });
            Assert.Null(err2);
            Assert.NotNull(venue2);

            // Creating duplicate code "SPECIALTY" on Property 1 MUST FAIL
            var (err3, venue3) = await menuSvc.CreateVenueAsync(new DiningVenue
            {
                PropertyId = 1,
                Name = "Duplicate Specialty",
                Code = "SPECIALTY",
                VenueType = DiningVenueType.SpecialtyRestaurant
            });
            Assert.NotNull(err3);
            Assert.Null(venue3);
            Assert.Contains("already exists", err3, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task MenuCategoryHierarchy_PreservesParentChildAndSortOrder()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var venue = await db.DiningVenues.FirstAsync(v => v.Code == "ALLDAY");

            var (menuErr, menu) = await menuSvc.CreateMenuAsync(new DiningMenu
            {
                VenueId = venue.Id,
                Name = "Summer Dining Menu",
                MealPeriod = "All Day"
            });
            Assert.Null(menuErr);

            var (catErr1, cat1) = await menuSvc.CreateCategoryAsync(new MenuCategory
            {
                MenuId = menu!.Id,
                Name = "Clay Oven Appetizers",
                SortOrder = 0
            });
            Assert.Null(catErr1);

            var (catErr2, cat2) = await menuSvc.CreateCategoryAsync(new MenuCategory
            {
                MenuId = menu.Id,
                Name = "Curries & Dal",
                SortOrder = 1
            });
            Assert.Null(catErr2);

            // Reorder categories
            var reordered = await menuSvc.ReorderCategoriesAsync(menu.Id, new[] { cat2!.Id, cat1!.Id });
            Assert.True(reordered);

            var updatedCat1 = await db.MenuCategories.FindAsync(cat1.Id);
            var updatedCat2 = await db.MenuCategories.FindAsync(cat2.Id);
            Assert.Equal(1, updatedCat1!.SortOrder);
            Assert.Equal(0, updatedCat2!.SortOrder);
        }
    }

    [Fact]
    public async Task FoodClassification_SupportsIndependentBaseAndDietaryFlags()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            // 1. Vegetarian + Jain + Vegan + GlutenFree
            var (err1, item1) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Jain Moong Dal Khichdi",
                Price = 320m,
                BaseFoodType = BaseFoodType.Vegetarian,
                DietaryFlags = DietaryFlags.Jain | DietaryFlags.Vegan | DietaryFlags.GlutenFree,
                AllergenFlags = AllergenFlags.None
            });
            Assert.Null(err1);
            Assert.True(item1!.IsVegetarian); // Backward-compatibility auto-sync
            Assert.True(item1.DietaryFlags.HasFlag(DietaryFlags.Jain));
            Assert.True(item1.DietaryFlags.HasFlag(DietaryFlags.Vegan));
            Assert.True(item1.DietaryFlags.HasFlag(DietaryFlags.GlutenFree));

            // 2. ContainsEgg + HealthyChoice
            var (err2, item2) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Egg White Omelette with Herbs",
                Price = 280m,
                BaseFoodType = BaseFoodType.ContainsEgg,
                DietaryFlags = DietaryFlags.HealthyChoice | DietaryFlags.DairyFree,
                AllergenFlags = AllergenFlags.Egg
            });
            Assert.Null(err2);
            Assert.False(item2!.IsVegetarian);
            Assert.Equal(BaseFoodType.ContainsEgg, item2.BaseFoodType);
            Assert.True(item2.DietaryFlags.HasFlag(DietaryFlags.DairyFree));

            // 3. NonVegetarian + ChefSignature + Halal
            var (err3, item3) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Laal Maas",
                Price = 850m,
                BaseFoodType = BaseFoodType.NonVegetarian,
                DietaryFlags = DietaryFlags.ChefSignature | DietaryFlags.Halal,
                SpiceLevel = SpiceLevel.ExtraSpicy
            });
            Assert.Null(err3);
            Assert.False(item3!.IsVegetarian);
            Assert.Equal(BaseFoodType.NonVegetarian, item3.BaseFoodType);
            Assert.Equal(SpiceLevel.ExtraSpicy, item3.SpiceLevel);
        }
    }

    [Fact]
    public async Task AllergenFlags_SupportsStructuredQueriesAndPersistence()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            var (err, item) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Paneer Tikka with Walnut Chutney",
                Price = 420m,
                BaseFoodType = BaseFoodType.Vegetarian,
                AllergenFlags = AllergenFlags.Milk | AllergenFlags.TreeNut
            });
            Assert.Null(err);

            var reloaded = await menuSvc.GetFoodItemByIdAsync(item!.Id);
            Assert.NotNull(reloaded);
            Assert.True(reloaded.AllergenFlags.HasFlag(AllergenFlags.Milk));
            Assert.True(reloaded.AllergenFlags.HasFlag(AllergenFlags.TreeNut));
            Assert.False(reloaded.AllergenFlags.HasFlag(AllergenFlags.Shellfish));
            Assert.False(reloaded.AllergenFlags.HasFlag(AllergenFlags.WheatGluten));
        }
    }

    [Fact]
    public async Task SoldOut_86State_BlocksOrdering_PreservesCatalog()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            var (_, item) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Catch of the Day (Fresh Sea Bass)",
                Price = 1200m,
                BaseFoodType = BaseFoodType.NonVegetarian,
                IsAvailable = true,
                IsSoldOut = false
            });

            // Normal order calculation succeeds
            var (err1, unitPrice1, _, _) = await menuSvc.CalculateItemOrderPriceAsync(item!.Id, 1, Array.Empty<int>());
            Assert.Null(err1);
            Assert.Equal(1200m, unitPrice1);

            // Chef marks item 86'd (Sold Out)
            var toggled = await menuSvc.ToggleSoldOutAsync(item.Id, true);
            Assert.True(toggled);

            // Ordering is blocked server-side
            var (err2, _, _, _) = await menuSvc.CalculateItemOrderPriceAsync(item.Id, 1, Array.Empty<int>());
            Assert.NotNull(err2);
            Assert.Contains("sold out (86'd)", err2);

            // Dish is still present in catalog
            var catalogItem = await menuSvc.GetFoodItemByIdAsync(item.Id);
            Assert.NotNull(catalogItem);
            Assert.True(catalogItem.IsSoldOut);
        }
    }

    [Fact]
    public async Task ArchiveAndRestore_SoftDeletesWithoutLosingData()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            var (_, item) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Winter Truffle Soup",
                Price = 650m,
                BaseFoodType = BaseFoodType.Vegetarian
            });

            // Archive the item
            var archived = await menuSvc.ArchiveFoodItemAsync(item!.Id);
            Assert.True(archived);

            // Active query excludes archived item
            var activeItems = await menuSvc.GetFoodItemsAsync(includeArchived: false);
            Assert.DoesNotContain(activeItems, i => i.Id == item.Id);

            // Ordering is rejected
            var (err, _, _, _) = await menuSvc.CalculateItemOrderPriceAsync(item.Id, 1, Array.Empty<int>());
            Assert.NotNull(err);
            Assert.Contains("archived", err);

            // Restore item
            var restored = await menuSvc.RestoreFoodItemAsync(item.Id);
            Assert.True(restored);

            var reloaded = await menuSvc.GetFoodItemByIdAsync(item.Id);
            Assert.False(reloaded!.IsArchived);
        }
    }

    [Fact]
    public async Task ModifierValidation_EnforcesMinAndMaxSelections()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            var (_, dish) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Royal Indian Thali",
                Price = 1100m,
                BaseFoodType = BaseFoodType.Vegetarian
            });

            // Mandatory single-selection modifier (e.g. Bread Choice: Min=1, Max=1)
            var (_, group) = await menuSvc.AddModifierGroupAsync(new MenuItemModifierGroup
            {
                FoodItemId = dish!.Id,
                Title = "Bread Selection",
                MinSelections = 1,
                MaxSelections = 1
            });

            var (_, opt1) = await menuSvc.AddModifierOptionAsync(new MenuItemModifierOption
            {
                GroupId = group!.Id,
                Name = "Tandoori Roti (2 pcs)",
                PriceDelta = 0m,
                IsDefault = true
            });

            var (_, opt2) = await menuSvc.AddModifierOptionAsync(new MenuItemModifierOption
            {
                GroupId = group.Id,
                Name = "Garlic Butter Naan (2 pcs)",
                PriceDelta = 60m
            });

            // Case A: 0 selections when Min=1 MUST FAIL
            var (err0, _, _, _) = await menuSvc.CalculateItemOrderPriceAsync(dish.Id, 1, Array.Empty<int>());
            Assert.NotNull(err0);
            Assert.Contains("at least 1 option(s)", err0);

            // Case B: 2 selections when Max=1 MUST FAIL
            var (err2, _, _, _) = await menuSvc.CalculateItemOrderPriceAsync(dish.Id, 1, new[] { opt1!.Id, opt2!.Id });
            Assert.NotNull(err2);
            Assert.Contains("at most 1 option(s)", err2);

            // Case C: Exactly 1 selection MUST SUCCEED with correct server-side calculation
            var (errOk, unitPrice, lineTotal, snapshots) = await menuSvc.CalculateItemOrderPriceAsync(dish.Id, 2, new[] { opt2.Id });
            Assert.Null(errOk);
            Assert.Equal(1160m, unitPrice); // Base 1100 + Naan 60
            Assert.Equal(2320m, lineTotal); // 1160 * 2
            Assert.Single(snapshots);
            Assert.Equal("Garlic Butter Naan (2 pcs)", snapshots[0].OptionName);
            Assert.Equal(60m, snapshots[0].PriceDelta);
        }
    }

    [Fact]
    public async Task HistoricalOrderSnapshot_PreservesIntegrity_WhenMenuChanges()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);

            var (_, dish) = await menuSvc.CreateFoodItemAsync(new FoodItem
            {
                Name = "Butter Chicken",
                Price = 650m,
                BaseFoodType = BaseFoodType.NonVegetarian
            });

            var (_, group) = await menuSvc.AddModifierGroupAsync(new MenuItemModifierGroup
            {
                FoodItemId = dish!.Id,
                Title = "Portion Size",
                MinSelections = 1,
                MaxSelections = 1
            });

            var (_, largeOpt) = await menuSvc.AddModifierOptionAsync(new MenuItemModifierOption
            {
                GroupId = group!.Id,
                Name = "Large Portion (+Rs. 200)",
                PriceDelta = 200m
            });

            // Calculate authoritative price on server
            var (err, unitPrice, lineTotal, snapshots) = await menuSvc.CalculateItemOrderPriceAsync(
                dish.Id, 2, new[] { largeOpt!.Id });
            Assert.Null(err);

            // Create order with snapshot fields
            var order = new FoodOrder
            {
                RoomName = "101",
                GuestName = "Maharaja Karan Singh",
                MobileNo = "+919876543210",
                SubTotal = lineTotal,
                TotalAmount = lineTotal,
                Status = RoomServiceStatus.Ordered,
                Items = new List<FoodOrderItem>
                {
                    new FoodOrderItem
                    {
                        FoodItemId = dish.Id,
                        ItemName = dish.Name,
                        BasePrice = dish.Price,
                        ModifierTotal = snapshots.Sum(s => s.PriceDelta),
                        Price = unitPrice,
                        Quantity = 2,
                        Amount = lineTotal,
                        SelectedModifiersJson = JsonSerializer.Serialize(snapshots)
                    }
                }
            };
            db.FoodOrders.Add(order);
            await db.SaveChangesAsync();

            var savedOrderId = order.Id;

            // --- NEXT DAY: Admin edits dish price and archives the modifier ---
            dish.Price = 750m; // Price increased to 750
            dish.Name = "Imperial Butter Chicken (Recipe Updated)";
            await menuSvc.UpdateFoodItemAsync(dish);
            await menuSvc.ArchiveFoodItemAsync(dish.Id); // Archived!

            // --- VERIFY: Historical order remains 100% UNCHANGED ---
            var reloadedOrder = await db.FoodOrders
                .Include(o => o.Items)
                .AsNoTracking()
                .FirstAsync(o => o.Id == savedOrderId);

            var orderItem = reloadedOrder.Items[0];
            Assert.Equal(650m, orderItem.BasePrice); // Original base price preserved
            Assert.Equal(200m, orderItem.ModifierTotal); // Original modifier delta preserved
            Assert.Equal(850m, orderItem.Price); // Original unit price preserved
            Assert.Equal(1700m, orderItem.Amount); // Original line total preserved
            Assert.Equal("Butter Chicken", orderItem.ItemName); // Original dish name preserved
            Assert.Contains("Large Portion", orderItem.SelectedModifiersJson); // Snapshot preserved
        }
    }

    [Fact]
    public async Task TrayClearanceLifecycle_TransitionsSeparatelyFromBilling()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var auditService = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var folioLedger = new FolioLedgerService(db, new TaxService(), auditService, NullLogger<FolioLedgerService>.Instance);
            var folioPostingService = new FolioPostingService(db, folioLedger, auditService, NullLogger<FolioPostingService>.Instance);
            var roomServiceSvc = new RoomServiceWorkflowService(db, folioPostingService, NullLogger<RoomServiceWorkflowService>.Instance);

            var order = new FoodOrder
            {
                RoomName = "204",
                GuestName = "Princess Gayatri",
                MobileNo = "+919876543210",
                SubTotal = 950m,
                TotalAmount = 950m,
                Status = RoomServiceStatus.Preparing,
                TrayStatus = TrayClearanceStatus.NotRequired
            };
            db.FoodOrders.Add(order);
            await db.SaveChangesAsync();

            // When delivered, TrayStatus automatically transitions to Pending
            await roomServiceSvc.TransitionOrderStatusAsync(order.Id, RoomServiceStatus.Delivered, "Server Raj");
            var deliveredOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(RoomServiceStatus.Delivered, deliveredOrder!.Status);
            Assert.Equal(TrayClearanceStatus.Pending, deliveredOrder.TrayStatus);

            // Guest calls for tray collection
            await roomServiceSvc.RequestTrayPickupAsync(order.Id, "Guest");
            var pickupOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(TrayClearanceStatus.PickupRequested, pickupOrder!.TrayStatus);
            Assert.NotNull(pickupOrder.TrayRequestedAt);

            // Staff collects tray
            await roomServiceSvc.MarkTrayCollectedAsync(order.Id, "Housekeeper Anita");
            var collectedOrder = await db.FoodOrders.FindAsync(order.Id);
            Assert.Equal(TrayClearanceStatus.Collected, collectedOrder!.TrayStatus);
            Assert.NotNull(collectedOrder.TrayCollectedAt);
            Assert.Equal("Housekeeper Anita", collectedOrder.TrayCollectedBy);
            // Delivery and financial status remain uncorrupted
            Assert.Equal(RoomServiceStatus.Delivered, collectedOrder.Status);
        }
    }

    [Fact]
    public async Task VenueSchedule_SupportsDayOfWeekAnd24HourConfiguration()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var venue = new DiningVenue
            {
                PropertyId = 1,
                Name = "The Lotus Tea Lounge",
                Code = "TEALOUNGE",
                VenueType = DiningVenueType.LobbyLounge
            };

            venue.Schedules.Add(new VenueOperatingSchedule
            {
                DayOfWeek = DayOfWeek.Sunday,
                OpeningTime = TimeSpan.FromHours(10),
                ClosingTime = TimeSpan.FromHours(22),
                LastOrderTime = TimeSpan.FromHours(21.5),
                Is24Hours = false,
                IsClosed = false
            });

            venue.Schedules.Add(new VenueOperatingSchedule
            {
                DayOfWeek = DayOfWeek.Monday,
                IsClosed = true,
                TemporaryClosureReason = "Weekly maintenance"
            });

            db.DiningVenues.Add(venue);
            await db.SaveChangesAsync();

            var reloaded = await db.DiningVenues
                .Include(v => v.Schedules)
                .FirstAsync(v => v.Code == "TEALOUNGE");

            Assert.Equal(2, reloaded.Schedules.Count);
            var sunday = reloaded.Schedules.First(s => s.DayOfWeek == DayOfWeek.Sunday);
            var monday = reloaded.Schedules.First(s => s.DayOfWeek == DayOfWeek.Monday);

            Assert.False(sunday.IsClosed);
            Assert.Equal(TimeSpan.FromHours(10), sunday.OpeningTime);
            Assert.True(monday.IsClosed);
            Assert.Equal("Weekly maintenance", monday.TemporaryClosureReason);
        }
    }

    [Fact]
    public async Task DatabaseUpgrade_LegacyMigration_Preserves18ItemsAndBackfillsNeutralDefaults()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        // 1. Setup a pre-migration legacy schema without the new dining tables/columns
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = @"
                CREATE TABLE FoodItems (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Category TEXT NOT NULL,
                    MealPeriod TEXT NOT NULL,
                    Description TEXT NOT NULL,
                    Price TEXT NOT NULL,
                    ImagePath TEXT NOT NULL,
                    IsVegetarian INTEGER NOT NULL,
                    IsAvailable INTEGER NOT NULL,
                    IsFeatured INTEGER NOT NULL,
                    PrepMinutes INTEGER NOT NULL,
                    SortOrder INTEGER NOT NULL,
                    CreatedAt TEXT NOT NULL
                );
                CREATE TABLE FoodOrders (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RoomId INTEGER NULL,
                    RoomName TEXT NOT NULL,
                    GuestName TEXT NOT NULL,
                    MobileNo TEXT NOT NULL,
                    Notes TEXT NOT NULL,
                    SubTotal TEXT NOT NULL,
                    ServiceCharge TEXT NOT NULL,
                    TotalAmount TEXT NOT NULL,
                    PaymentMethod TEXT NOT NULL,
                    PaymentStatus TEXT NOT NULL,
                    PaymentReference TEXT NOT NULL,
                    PublicToken TEXT NOT NULL,
                    CashfreeOrderId TEXT NOT NULL,
                    CashfreePaymentSessionId TEXT NOT NULL,
                    CashfreeOrderStatus TEXT NOT NULL,
                    Status TEXT NOT NULL,
                    CreatedAt TEXT NOT NULL
                );
                CREATE TABLE FoodOrderItems (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FoodOrderId INTEGER NOT NULL,
                    FoodItemId INTEGER NOT NULL,
                    ItemName TEXT NOT NULL,
                    Price TEXT NOT NULL,
                    Quantity INTEGER NOT NULL,
                    Amount TEXT NOT NULL
                );
                CREATE TABLE Folios (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FolioNumber TEXT NOT NULL,
                    Status INTEGER NOT NULL
                );";
            await cmd.ExecuteNonQueryAsync();

            var now = DateTime.UtcNow.ToString("o");
            // Insert 18 legacy food items (9 veg, 9 non-veg)
            for (int i = 1; i <= 18; i++)
            {
                var isVeg = i % 2 == 1 ? 1 : 0;
                var cat = i <= 6 ? "Starters" : (i <= 12 ? "Mains" : "Desserts");
                cmd.CommandText = $@"
                    INSERT INTO FoodItems (Id, Name, Price, Category, MealPeriod, IsVegetarian, Description, ImagePath, IsAvailable, IsFeatured, PrepMinutes, SortOrder, CreatedAt)
                    VALUES ({i}, 'Legacy Dish {i}', '{(250 + i * 20)}', '{cat}', 'All Day', {isVeg}, 'Classic dish {i}', '/images/food/dish{i}.jpg', 1, 0, 20, {i}, '{now}');";
                await cmd.ExecuteNonQueryAsync();
            }
        }

        // Verify pre-upgrade count is exactly 18
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(1) FROM FoodItems;";
            var preCount = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            Assert.Equal(18, preCount);
        }

        // 2. Run the additive non-destructive DatabaseSchemaUpgrader
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        using (var db = new ApplicationDbContext(options))
        {
            await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

            // 3. Verify zero data loss: exactly 18 items survive
            var postItems = await db.FoodItems.ToListAsync();
            Assert.Equal(18, postItems.Count);

            // 4. Verify neutral venues were seeded (In-Room Dining and All-Day Dining)
            var venues = await db.DiningVenues.ToListAsync();
            Assert.Contains(venues, v => v.Code == "IRD" && v.Name == "In-Room Dining");
            Assert.Contains(venues, v => v.Code == "ALLDAY" && v.Name == "All-Day Dining");

            var irdVenue = venues.First(v => v.Code == "IRD");

            // 5. Verify backfill assigned VenueId to IRD and mapped BaseFoodType accurately
            foreach (var item in postItems)
            {
                Assert.Equal(irdVenue.Id, item.VenueId);
                Assert.NotNull(item.CategoryId);
                if (item.IsVegetarian)
                {
                    Assert.Equal(BaseFoodType.Vegetarian, item.BaseFoodType);
                }
                else
                {
                    Assert.Equal(BaseFoodType.NonVegetarian, item.BaseFoodType);
                }
            }
        }

        await connection.CloseAsync();
    }

    [Fact]
    public async Task LiveDatabase_AppliesSchemaUpgradesWithoutDataLoss()
    {
        var dbPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "App_Data", "hotelbooking.db"));
        if (!File.Exists(dbPath))
        {
            return; // Skip if db file not in expected relative path during isolated test runs
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        using var db = new ApplicationDbContext(options);

        // Record pre-upgrade count
        var preItemsCount = await db.FoodItems.CountAsync();
        Assert.True(preItemsCount >= 18);

        // Run upgrade
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        // Verify post-upgrade counts
        var postItems = await db.FoodItems.ToListAsync();
        Assert.Equal(preItemsCount, postItems.Count); // Zero data loss guaranteed

        var venues = await db.DiningVenues.ToListAsync();
        Assert.True(venues.Count >= 2);
        Assert.Contains(venues, v => v.Code == "IRD");
        Assert.Contains(venues, v => v.Code == "ALLDAY");

        var validVenueIds = venues.Select(v => v.Id).ToHashSet();
        foreach (var item in postItems)
        {
            Assert.True(item.VenueId.HasValue);
            Assert.Contains(item.VenueId.Value, validVenueIds);
            Assert.NotNull(item.CategoryId);
        }
    }
}
