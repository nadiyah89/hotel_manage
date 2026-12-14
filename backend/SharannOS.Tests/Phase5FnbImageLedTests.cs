using System;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Dining;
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

namespace SharannOS.Tests
{
    public class Phase5FnbImageLedTests : IDisposable
    {
        private class TestWebHostEnvironment : IWebHostEnvironment
        {
            public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "SharannOSTestWebRoot_" + Guid.NewGuid().ToString("N"));
            public IFileProvider WebRootFileProvider { get; set; } = null!;
            public string ApplicationName { get; set; } = "Dotnetdashboard";
            public IFileProvider ContentRootFileProvider { get; set; } = null!;
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public string EnvironmentName { get; set; } = "Development";
        }

        private readonly SqliteConnection _connection;
        private readonly ApplicationDbContext _db;
        private readonly TestWebHostEnvironment _env;
        private readonly IAuthorizationService _auth;
        private readonly HotelAuditService _auditService;
        private readonly MenuManagementService _menuService;

        public Phase5FnbImageLedTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection)
                .Options;

            _db = new ApplicationDbContext(options);
            _db.Database.EnsureCreated();

            // Run schema upgrader to apply additive migrations
            DatabaseSchemaUpgrader.UpgradeSchemaAsync(_db).GetAwaiter().GetResult();

            _env = new TestWebHostEnvironment();
            Directory.CreateDirectory(_env.WebRootPath);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization(opt =>
            {
                opt.AddPolicy("Dining.Venue.Manage", p => p.RequireAssertion(_ => true));
                opt.AddPolicy("Dining.Menu.Manage", p => p.RequireAssertion(_ => true));
                opt.AddPolicy("Dining.Item.Edit", p => p.RequireAssertion(_ => true));
                opt.AddPolicy("Dining.Price.Edit", p => p.RequireAssertion(_ => true));
                opt.AddPolicy("Dining.Item.86", p => p.RequireAssertion(_ => true));
            });
            var sp = services.BuildServiceProvider();
            _auth = sp.GetRequiredService<IAuthorizationService>();

            _auditService = new HotelAuditService(_db, NullLogger<HotelAuditService>.Instance);
            _menuService = new MenuManagementService(_db);
        }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }

        private ClaimsPrincipal CreateAdminUser()
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "admin-1"),
                new Claim(ClaimTypes.Name, "admin@hotel.local"),
                new Claim(ClaimTypes.Role, "SuperAdmin")
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        private FoodMenuController CreateController()
        {
            var controller = new FoodMenuController(
                _db,
                _menuService,
                _auditService,
                _auth,
                _env,
                NullLogger<FoodMenuController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = CreateAdminUser() }
                }
            };
            return controller;
        }

        [Fact]
        public async Task DiningVenue_ImagePath_PersistenceAndRetrieval_Succeeds()
        {
            var controller = CreateController();
            var dto = new VenueUpsertDto
            {
                PropertyId = 1,
                Name = "The Royal Verandah",
                Code = "VERANDAH",
                VenueType = DiningVenueType.AllDayDining,
                Cuisine = "International",
                ImagePath = "/uploads/venues/royal-verandah.jpg"
            };

            var actionResult = await controller.SaveVenue(dto) as JsonResult;
            Assert.NotNull(actionResult);

            var savedVenue = await _db.DiningVenues.FirstOrDefaultAsync(v => v.Code == "VERANDAH");
            Assert.NotNull(savedVenue);
            Assert.Equal("/uploads/venues/royal-verandah.jpg", savedVenue.ImagePath);
        }

        [Fact]
        public async Task DiningVenue_ImageReplace_UpdatesDatabaseCorrectly()
        {
            var controller = CreateController();
            var venue = new DiningVenue
            {
                PropertyId = 1,
                Name = "The Crimson Lounge",
                Code = "CRIMSON",
                VenueType = DiningVenueType.Bar,
                ImagePath = "/uploads/venues/old-crimson.jpg"
            };
            _db.DiningVenues.Add(venue);
            await _db.SaveChangesAsync();

            var updateDto = new VenueUpsertDto
            {
                Id = venue.Id,
                PropertyId = 1,
                Name = "The Crimson Lounge",
                Code = "CRIMSON",
                VenueType = DiningVenueType.Bar,
                ImagePath = "/uploads/venues/new-crimson-luxury.jpg"
            };

            var actionResult = await controller.SaveVenue(updateDto) as JsonResult;
            Assert.NotNull(actionResult);

            var updatedVenue = await _db.DiningVenues.FindAsync(venue.Id);
            Assert.NotNull(updatedVenue);
            Assert.Equal("/uploads/venues/new-crimson-luxury.jpg", updatedVenue.ImagePath);
        }

        [Fact]
        public async Task DiningVenue_ImageRemove_ClearsImagePathToNull()
        {
            var controller = CreateController();
            var venue = new DiningVenue
            {
                PropertyId = 1,
                Name = "Poolside Pavilion",
                Code = "POOL",
                VenueType = DiningVenueType.Poolside,
                ImagePath = "/uploads/venues/poolside.jpg"
            };
            _db.DiningVenues.Add(venue);
            await _db.SaveChangesAsync();

            var removeDto = new VenueUpsertDto
            {
                Id = venue.Id,
                PropertyId = 1,
                Name = "Poolside Pavilion",
                Code = "POOL",
                VenueType = DiningVenueType.Poolside,
                RemoveImage = true
            };

            var actionResult = await controller.SaveVenue(removeDto) as JsonResult;
            Assert.NotNull(actionResult);

            var clearedVenue = await _db.DiningVenues.FindAsync(venue.Id);
            Assert.NotNull(clearedVenue);
            Assert.Null(clearedVenue.ImagePath);
        }

        [Fact]
        public async Task FoodItem_ImagePath_UpdateAndRemove_WorksCorrectly()
        {
            var controller = CreateController();
            var item = new FoodItem
            {
                Name = "Paneer Tikka Classic",
                Price = 420m,
                ImagePath = "/uploads/food/paneer-tikka-original.jpg",
                Category = "Starters",
                KitchenStation = "Tandoor"
            };
            _db.FoodItems.Add(item);
            await _db.SaveChangesAsync();

            // 1. Update ImagePath
            var updateModel = new FoodItemUpsertViewModel
            {
                Id = item.Id,
                Name = "Paneer Tikka Classic",
                Price = 450m,
                ImagePath = "/uploads/food/paneer-tikka-v2.jpg"
            };
            await controller.SaveDish(updateModel);

            var updatedItem = await _db.FoodItems.FindAsync(item.Id);
            Assert.NotNull(updatedItem);
            Assert.Equal("/uploads/food/paneer-tikka-v2.jpg", updatedItem.ImagePath);

            // 2. Remove Image
            var removeModel = new FoodItemUpsertViewModel
            {
                Id = item.Id,
                Name = "Paneer Tikka Classic",
                Price = 450m,
                RemoveImage = true
            };
            await controller.SaveDish(removeModel);

            var clearedItem = await _db.FoodItems.FindAsync(item.Id);
            Assert.NotNull(clearedItem);
            Assert.Equal(string.Empty, clearedItem.ImagePath);
        }

        [Fact]
        public async Task SaveVenue_RejectsExecutableFiles_WithValidationException()
        {
            var controller = CreateController();
            var content = "This is a malicious executable"u8.ToArray();
            var stream = new MemoryStream(content);
            var file = new FormFile(stream, 0, content.Length, "ImageFile", "malware.exe")
            {
                Headers = new HeaderDictionary(),
                ContentType = "application/x-msdownload"
            };

            var dto = new VenueUpsertDto
            {
                PropertyId = 1,
                Name = "Dangerous Venue",
                Code = "DANGER",
                ImageFile = file
            };

            var result = await controller.SaveVenue(dto) as BadRequestObjectResult;
            Assert.NotNull(result);
            var json = JsonSerializer.Serialize(result.Value);
            Assert.Contains("Invalid image format", json);
        }

        [Fact]
        public async Task DatabaseSchemaUpgrader_Idempotency_SecondRunCausesNoError()
        {
            // First run already executed in constructor. Run a second time:
            await DatabaseSchemaUpgrader.UpgradeSchemaAsync(_db);

            // Verify table and column still exist and queryable
            var count = await _db.DiningVenues.CountAsync();
            Assert.True(count >= 0);
        }

        [Fact]
        public async Task HistoricalFoodOrders_AndOrderItems_RemainUnaffected()
        {
            var order = new FoodOrder
            {
                PropertyId = 1,
                GuestName = "Maharaja Arvind Singh",
                MobileNo = "9876543210",
                TotalAmount = 1500m,
                SubTotal = 1300m,
                ServiceCharge = 100m,
                Status = "Ordered"
            };
            _db.FoodOrders.Add(order);
            await _db.SaveChangesAsync();

            var item = new FoodOrderItem
            {
                FoodOrderId = order.Id,
                FoodItemId = 1,
                ItemName = "Laal Maas",
                Price = 750m,
                Quantity = 2,
                Amount = 1500m,
                KitchenStatus = "Queued",
                CourseType = "Main"
            };
            _db.FoodOrderItems.Add(item);
            await _db.SaveChangesAsync();

            // Run migration again
            await DatabaseSchemaUpgrader.UpgradeSchemaAsync(_db);

            var retrievedOrder = await _db.FoodOrders.FindAsync(order.Id);
            Assert.NotNull(retrievedOrder);
            Assert.Equal(1500m, retrievedOrder.TotalAmount);
            Assert.Equal(1300m, retrievedOrder.SubTotal);

            var retrievedItem = await _db.FoodOrderItems.FindAsync(item.Id);
            Assert.NotNull(retrievedItem);
            Assert.Equal(1500m, retrievedItem.Amount);
            Assert.Equal("Queued", retrievedItem.KitchenStatus);
        }
    }
}
