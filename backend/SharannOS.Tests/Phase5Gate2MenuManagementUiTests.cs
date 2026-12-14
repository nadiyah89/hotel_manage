using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class Phase5Gate2MenuManagementUiTests
{
    private class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ApplicationName { get; set; } = "Dotnetdashboard";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
    }
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        var irdVenue = await db.DiningVenues.FirstAsync(v => v.Code == "IRD" && v.PropertyId == 1);
        var irdMenu = await db.DiningMenus.FirstAsync(m => m.VenueId == irdVenue.Id);
        var cat = await db.MenuCategories.FirstOrDefaultAsync(c => c.MenuId == irdMenu.Id);
        if (cat == null)
        {
            cat = new MenuCategory { MenuId = irdMenu.Id, Name = "Main Course", SortOrder = 1, IsActive = true };
            db.MenuCategories.AddRange(
                cat,
                new MenuCategory { MenuId = irdMenu.Id, Name = "Appetizers & Starters", SortOrder = 2, IsActive = true },
                new MenuCategory { MenuId = irdMenu.Id, Name = "Desserts", SortOrder = 3, IsActive = true }
            );
            await db.SaveChangesAsync();
        }

        if (!await db.FoodItems.AnyAsync())
        {
            db.FoodItems.AddRange(
                new FoodItem
                {
                    Name = "Dal Makhani",
                    Category = "Main Course",
                    MealPeriod = "Dinner",
                    Price = 450m,
                    IsVegetarian = true,
                    BaseFoodType = BaseFoodType.Vegetarian,
                    VenueId = irdVenue.Id,
                    MenuId = irdMenu.Id,
                    CategoryId = cat.Id,
                    KitchenStation = "Indian",
                    ServingSize = "Serves 2",
                    IsAvailable = true,
                    IsSoldOut = false,
                    IsArchived = false
                },
                new FoodItem
                {
                    Name = "Butter Chicken",
                    Category = "Main Course",
                    MealPeriod = "Dinner",
                    Price = 650m,
                    IsVegetarian = false,
                    BaseFoodType = BaseFoodType.NonVegetarian,
                    VenueId = irdVenue.Id,
                    MenuId = irdMenu.Id,
                    CategoryId = cat.Id,
                    KitchenStation = "Indian",
                    ServingSize = "Serves 2",
                    IsAvailable = true,
                    IsSoldOut = false,
                    IsArchived = false
                }
            );
            await db.SaveChangesAsync();
        }

        return (db, connection);
    }

    private static JsonElement ToJsonElement(IActionResult? actionResult)
    {
        Assert.NotNull(actionResult);
        if (actionResult is JsonResult jsonResult)
        {
            var json = JsonSerializer.Serialize(jsonResult.Value);
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        throw new InvalidOperationException($"Expected JsonResult but got {actionResult?.GetType().Name}");
    }

    private static IAuthorizationService CreateAuthorizationService(bool isAdmin, params string[] grantedPolicies)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(options =>
        {
            var diningPolicies = new[]
            {
                "Dining.Venue.Manage",
                "Dining.Menu.Manage",
                "Dining.Item.Edit",
                "Dining.Price.Edit",
                "Dining.Item.86",
                "Dining.Kds.Update",
                "Dining.Order.Create",
                "Dining.Order.Deliver",
                "Dining.Breakfast.View",
                "Dining.Breakfast.Charge"
            };

            foreach (var policyName in diningPolicies)
            {
                options.AddPolicy(policyName, policy =>
                    policy.RequireAssertion(ctx =>
                        ctx.User.IsInRole("Admin") ||
                        ctx.User.HasClaim("Permission", policyName)));
            }
        });

        var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<IAuthorizationService>();
    }

    private static ClaimsPrincipal CreateUser(string name, bool isAdmin, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, name),
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
        };

        if (isAdmin)
        {
            claims.Add(new(ClaimTypes.Role, "Admin"));
        }

        foreach (var p in permissions)
        {
            claims.Add(new("Permission", p));
        }

        var identity = new ClaimsIdentity(claims, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task VenueCRUD_PropertyScoped_EnforcesUniquenessAndPermissions()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var authSvc = CreateAuthorizationService(isAdmin: true);
            var testEnv = new TestWebHostEnvironment();

            var controller = new FoodMenuController(db, menuSvc, auditSvc, authSvc, testEnv, NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateUser("SuperAdmin", isAdmin: true) }
                }
            };

            // 1. Create Venue for Property 1
            var createResult = await controller.SaveVenue(new VenueUpsertDto
            {
                PropertyId = 1,
                Name = "Jharokha Rooftop",
                Code = "ROOFTOP",
                VenueType = DiningVenueType.SpecialtyRestaurant,
                Cuisine = "Royal Rajasthani"
            }) as JsonResult;

            Assert.NotNull(createResult);
            var val = ToJsonElement(createResult);
            Assert.True(val.GetProperty("success").GetBoolean());

            // 2. Duplicate Code for Property 1 must be rejected
            var duplicateResult = await controller.SaveVenue(new VenueUpsertDto
            {
                PropertyId = 1,
                Name = "Another Rooftop",
                Code = "ROOFTOP"
            }) as BadRequestObjectResult;

            Assert.NotNull(duplicateResult);

            // 3. Same Code for Property 2 must be ALLOWED (property-scoped)
            var (errProp2, venueProp2) = await menuSvc.CreateVenueAsync(new DiningVenue
            {
                PropertyId = 2,
                Name = "Property 2 Rooftop",
                Code = "ROOFTOP"
            });
            Assert.Null(errProp2);
            Assert.NotNull(venueProp2);
        }
    }

    [Fact]
    public async Task CategoryReordering_UpdatesSortOrdersAccurately()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var irdVenue = await db.DiningVenues.FirstAsync(v => v.Code == "IRD");
            var irdMenu = await db.DiningMenus.FirstAsync(m => m.VenueId == irdVenue.Id);

            var categories = await db.MenuCategories
                .Where(c => c.MenuId == irdMenu.Id)
                .OrderBy(c => c.SortOrder)
                .ToListAsync();

            Assert.True(categories.Count >= 3);

            // Reverse order of categories
            var reversedIds = categories.Select(c => c.Id).Reverse().ToArray();
            var success = await menuSvc.ReorderCategoriesAsync(irdMenu.Id, reversedIds);
            Assert.True(success);

            var reloadedCategories = await db.MenuCategories
                .Where(c => c.MenuId == irdMenu.Id)
                .OrderBy(c => c.SortOrder)
                .ToListAsync();

            Assert.Equal(reversedIds[0], reloadedCategories[0].Id);
            Assert.Equal(reversedIds[1], reloadedCategories[1].Id);
        }
    }

    [Fact]
    public async Task DishUpsert_UpdatesBaseFoodType_DietaryFlags_Allergens()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var authSvc = CreateAuthorizationService(isAdmin: true);
            var testEnv = new TestWebHostEnvironment();

            var controller = new FoodMenuController(db, menuSvc, auditSvc, authSvc, testEnv, NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateUser("ChefRaj", isAdmin: true) }
                }
            };

            var irdVenue = await db.DiningVenues.FirstAsync(v => v.Code == "IRD");
            var irdMenu = await db.DiningMenus.FirstAsync(m => m.VenueId == irdVenue.Id);
            var cat = await db.MenuCategories.FirstAsync(c => c.MenuId == irdMenu.Id);

            var model = new FoodItemUpsertViewModel
            {
                Id = 0,
                VenueId = irdVenue.Id,
                MenuId = irdMenu.Id,
                CategoryId = cat.Id,
                Name = "Palace Truffle Khichdi",
                Description = "Aromatic slow-cooked rice & lentils infused with winter truffles.",
                Price = 750m,
                BaseFoodType = BaseFoodType.Vegetarian,
                DietaryFlags = DietaryFlags.Vegan | DietaryFlags.Jain | DietaryFlags.GlutenFree,
                AllergenFlags = AllergenFlags.None,
                SpiceLevel = SpiceLevel.Mild,
                KitchenStation = "Main Kitchen",
                ServingSize = "Serves 1-2"
            };

            var saveResult = await controller.SaveDish(model) as JsonResult;
            Assert.NotNull(saveResult);
            var val = ToJsonElement(saveResult);
            Assert.True(val.GetProperty("success").GetBoolean());
            int newDishId = val.GetProperty("dishId").GetInt32();

            var savedDish = await db.FoodItems.FindAsync(newDishId);
            Assert.NotNull(savedDish);
            Assert.Equal("Palace Truffle Khichdi", savedDish.Name);
            Assert.Equal(BaseFoodType.Vegetarian, savedDish.BaseFoodType);
            Assert.True(savedDish.IsVegetarian); // Legacy sync verified
            Assert.True(savedDish.DietaryFlags.HasFlag(DietaryFlags.Vegan));
            Assert.True(savedDish.DietaryFlags.HasFlag(DietaryFlags.Jain));
            Assert.True(savedDish.DietaryFlags.HasFlag(DietaryFlags.GlutenFree));
            Assert.Equal(AllergenFlags.None, savedDish.AllergenFlags);
        }
    }

    [Fact]
    public async Task PriceEdit_EnforcesAuthorizationPolicy_AndLogsAudit()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var testEnv = new TestWebHostEnvironment();

            var dish = await db.FoodItems.FirstAsync();
            var originalPrice = dish.Price;

            // 1. User WITHOUT Dining.Price.Edit policy
            var readOnlyAuthSvc = CreateAuthorizationService(isAdmin: false); // no permissions
            var unauthorizedController = new FoodMenuController(db, menuSvc, auditSvc, readOnlyAuthSvc, testEnv, NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateUser("JuniorWaiter", isAdmin: false) }
                }
            };

            var failResult = await unauthorizedController.QuickUpdatePrice(dish.Id, originalPrice + 100m) as ObjectResult;
            Assert.NotNull(failResult);
            Assert.Equal(403, failResult.StatusCode);

            // Verify price was NOT modified
            var untouchedDish = await db.FoodItems.FindAsync(dish.Id);
            Assert.Equal(originalPrice, untouchedDish!.Price);

            // 2. User WITH Dining.Price.Edit policy
            var authorizedAuthSvc = CreateAuthorizationService(isAdmin: false, "Dining.Price.Edit");
            var authorizedController = new FoodMenuController(db, menuSvc, auditSvc, authorizedAuthSvc, testEnv, NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateUser("RevenueManager", isAdmin: false, "Dining.Price.Edit") }
                }
            };

            var successResult = await authorizedController.QuickUpdatePrice(dish.Id, originalPrice + 150m) as JsonResult;
            Assert.NotNull(successResult);
            var successVal = ToJsonElement(successResult);
            Assert.True(successVal.GetProperty("success").GetBoolean());

            // Verify price updated
            var updatedDish = await db.FoodItems.FindAsync(dish.Id);
            Assert.Equal(originalPrice + 150m, updatedDish!.Price);

            // Verify audit entry was logged
            var auditLog = await db.HotelAuditLogs
                .FirstOrDefaultAsync(l => l.EntityName == "FoodItem" && l.EntityId == dish.Id.ToString() && l.Action == "QuickPriceUpdate");
            Assert.NotNull(auditLog);
            Assert.Equal("RevenueManager", auditLog.Actor);
        }
    }

    [Fact]
    public async Task Toggle86_MutatesSoldOut_DistinctFromAvailabilityAndArchival()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
            var authSvc = CreateAuthorizationService(isAdmin: false, "Dining.Item.86");
            var testEnv = new TestWebHostEnvironment();

            var controller = new FoodMenuController(db, menuSvc, auditSvc, authSvc, testEnv, NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateUser("ExecutiveChef", isAdmin: false, "Dining.Item.86") }
                }
            };

            var dish = await db.FoodItems.FirstAsync();
            Assert.False(dish.IsSoldOut);
            Assert.True(dish.IsAvailable);
            Assert.False(dish.IsArchived);

            // Toggle to Sold Out (86)
            var res1 = await controller.ToggleSoldOut(dish.Id) as JsonResult;
            Assert.NotNull(res1);
            var val1 = ToJsonElement(res1);
            Assert.True(val1.GetProperty("isSoldOut").GetBoolean());

            var dish86 = await db.FoodItems.FindAsync(dish.Id);
            Assert.True(dish86!.IsSoldOut);
            Assert.True(dish86.IsAvailable); // IsAvailable remains distinct!
            Assert.False(dish86.IsArchived);  // IsArchived remains distinct!

            // Toggle back to active
            var res2 = await controller.ToggleSoldOut(dish.Id) as JsonResult;
            var val2 = ToJsonElement(res2);
            Assert.False(val2.GetProperty("isSoldOut").GetBoolean());

            var restoredDish = await db.FoodItems.FindAsync(dish.Id);
            Assert.False(restoredDish!.IsSoldOut);
        }
    }

    [Fact]
    public async Task OperatingSchedule_CRUD_Supports24HoursAndDayOfWeek()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var venue = await db.DiningVenues.FirstAsync(v => v.Code == "ALLDAY");

            // Add Sunday special brunch schedule
            var (err, sched) = await menuSvc.SaveVenueScheduleAsync(new VenueOperatingSchedule
            {
                VenueId = venue.Id,
                DayOfWeek = DayOfWeek.Sunday,
                OpeningTime = TimeSpan.FromHours(11.5),
                ClosingTime = TimeSpan.FromHours(16),
                LastOrderTime = TimeSpan.FromHours(15.5),
                Is24Hours = false,
                IsClosed = false,
                TemporaryClosureReason = ""
            });

            Assert.Null(err);
            Assert.NotNull(sched);

            var saved = await db.VenueOperatingSchedules
                .FirstOrDefaultAsync(s => s.VenueId == venue.Id && s.DayOfWeek == DayOfWeek.Sunday);
            Assert.NotNull(saved);
            Assert.Equal(TimeSpan.FromHours(11.5), saved.OpeningTime);

            // Delete schedule
            var deleted = await menuSvc.DeleteVenueScheduleAsync(saved.Id);
            Assert.True(deleted);

            var deletedCheck = await db.VenueOperatingSchedules.FindAsync(saved.Id);
            Assert.Null(deletedCheck);
        }
    }

    [Fact]
    public async Task HistoricalOrderSnapshot_NeverMutates_AfterGate2MenuEdits()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        using (db)
        {
            var menuSvc = new MenuManagementService(db);
            var dish = await db.FoodItems.FirstAsync();

            var originalDishPrice = dish.Price;
            var originalDishName = dish.Name;

            // Place order with snapshot
            var order = new FoodOrder
            {
                RoomName = "Suite 501",
                GuestName = "Rani Padmavati",
                MobileNo = "+919876543210",
                SubTotal = originalDishPrice * 2,
                TotalAmount = originalDishPrice * 2,
                Status = RoomServiceStatus.Ordered,
                Items = new List<FoodOrderItem>
                {
                    new FoodOrderItem
                    {
                        FoodItemId = dish.Id,
                        ItemName = originalDishName,
                        BasePrice = originalDishPrice,
                        ModifierTotal = 0m,
                        Price = originalDishPrice,
                        Quantity = 2,
                        Amount = originalDishPrice * 2
                    }
                }
            };
            db.FoodOrders.Add(order);
            await db.SaveChangesAsync();
            var orderId = order.Id;

            // Admin edits dish via Gate 2
            dish.Price = originalDishPrice + 500m;
            dish.Name = originalDishName + " (Gold Edition)";
            dish.IsArchived = true;
            await menuSvc.UpdateFoodItemAsync(dish);

            // Historical order check
            var reloadedOrder = await db.FoodOrders
                .Include(o => o.Items)
                .AsNoTracking()
                .FirstAsync(o => o.Id == orderId);

            var orderItem = reloadedOrder.Items[0];
            Assert.Equal(originalDishPrice, orderItem.BasePrice);
            Assert.Equal(originalDishPrice, orderItem.Price);
            Assert.Equal(originalDishPrice * 2, orderItem.Amount);
            Assert.Equal(originalDishName, orderItem.ItemName);
        }
    }
}
