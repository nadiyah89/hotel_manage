using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class StartupDataSafetyTests
{
    private sealed class FakeHostEnvironment : IHostEnvironment, IWebHostEnvironment
    {
        public FakeHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
            ApplicationName = "SharannOS.Tests";
            ContentRootPath = Directory.GetCurrentDirectory();
            WebRootPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            ContentRootFileProvider = new NullFileProvider();
            WebRootFileProvider = new NullFileProvider();
        }

        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; }
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; }
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDatabaseAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(conn)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return (db, conn);
    }

    [Fact]
    public async Task CompanyProfile_PreservesCustomBrandingAndHotelName_AcrossStartup()
    {
        var (db, conn) = await CreateTestDatabaseAsync();
        await using var _ = conn;
        await using var __ = db;

        // Simulate an existing hotel tenant with custom branding and name
        var customProfile = new CompanyProfile
        {
            HotelName = "The Royal Pichola Palace",
            Address = "Pichola Lakefront, Udaipur",
            City = "Udaipur",
            State = "Rajasthan",
            District = "Udaipur",
            ContactNo = "+91 294 242 0000",
            Email = "gm@royalpichola.example",
            LogoPath = "/uploads/brand/custom-palace-crest.png",
            Web = "https://www.royalpicholapalace.example",
            GstNo = "08AAAAA1234A1Z5"
        };
        db.CompanyProfiles.Add(customProfile);
        await db.SaveChangesAsync();

        // Run startup seeder
        await StartupDataSeeder.SeedCompanyProfileAsync(db, "admin@sharannos.local", NullLogger.Instance);

        var retrieved = await db.CompanyProfiles.FirstAsync();
        Assert.Equal("The Royal Pichola Palace", retrieved.HotelName);
        Assert.Equal("/uploads/brand/custom-palace-crest.png", retrieved.LogoPath);
        Assert.Equal("+91 294 242 0000", retrieved.ContactNo);
        Assert.Equal("gm@royalpichola.example", retrieved.Email);
        Assert.Equal("https://www.royalpicholapalace.example", retrieved.Web);
    }

    [Fact]
    public async Task FoodItems_PreservesCustomPriceAndAvailability_AcrossStartup()
    {
        var (db, conn) = await CreateTestDatabaseAsync();
        await using var _ = conn;
        await using var __ = db;

        // Custom menu item modified by restaurant manager:
        // Changed price from default 60 to 125, and marked 86'd (unavailable)
        var customItem = new FoodItem
        {
            Name = "Masala Tea",
            Category = "Artisan Teas",
            MealPeriod = "All Day",
            Description = "Custom spiced organic Assam tea blend",
            Price = 125m,
            IsVegetarian = true,
            IsFeatured = true,
            IsAvailable = false, // Marked 86 (Sold out / unavailable)
            PrepMinutes = 12,
            SortOrder = 1
        };
        db.FoodItems.Add(customItem);
        await db.SaveChangesAsync();

        // Run startup seeder and taxonomy seeder
        await StartupDataSeeder.SeedCuratedFoodItemsAsync(db, NullLogger.Instance);

        var env = new FakeHostEnvironment(Environments.Development);
        await FoodMenuTaxonomySeeder.SeedAsync(db, env);

        var retrieved = await db.FoodItems.FirstAsync(i => i.Name == "Masala Tea");
        Assert.Equal(125m, retrieved.Price);
        Assert.False(retrieved.IsAvailable); // MUST survive restart and remain unavailable
        Assert.Equal("Artisan Teas", retrieved.Category);
        Assert.Equal("Custom spiced organic Assam tea blend", retrieved.Description);
    }

    [Fact]
    public async Task Rooms_PreservesCustomPriceOccupancyAndStatus_AcrossStartup()
    {
        var (db, conn) = await CreateTestDatabaseAsync();
        await using var _ = conn;
        await using var __ = db;

        // Room modified by hotel front desk / manager:
        // Increased price from 125000 to 175000, and marked Status = 2 (Occupied / Dirty)
        var customRoom = new Room
        {
            Name = "Royal Suite 101",
            Floor = 1,
            RoomType = "Royal Suite",
            BedType = "Super King Size",
            Occupancy = 4,
            Price = 175000,
            Extension = 101,
            Adult = 2,
            Children = 2,
            ExtraAdult = 1,
            Amenity = "Private heated plunge pool, dedicated butler",
            Status = 2 // Occupied / Turnover pending
        };
        db.Room.Add(customRoom);
        await db.SaveChangesAsync();

        // Run startup seeder
        await StartupDataSeeder.SeedCuratedRoomsAsync(db, "admin@hotel.local", NullLogger.Instance);

        var retrieved = await db.Room.FirstAsync(r => r.Name == "Royal Suite 101");
        Assert.Equal(175000, retrieved.Price);
        Assert.Equal(2, retrieved.Status); // MUST survive restart and NOT be reset to 1 (Available)
        Assert.Equal(4, retrieved.Occupancy);
        Assert.Equal("Super King Size", retrieved.BedType);
        Assert.Equal("Private heated plunge pool, dedicated butler", retrieved.Amenity);
    }

    [Fact]
    public async Task DemoData_NeverInsertedInProductionEnvironment()
    {
        var (db, conn) = await CreateTestDatabaseAsync();
        await using var _ = conn;
        await using var __ = db;

        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment(Environments.Production));
        services.AddScoped<RoomServiceWorkflowService>();
        services.AddScoped<Dotnetdashboard.Application.Billing.FolioPostingService>();
        services.AddScoped<Dotnetdashboard.Application.Billing.FolioLedgerService>();
        services.AddScoped<Dotnetdashboard.Application.Audit.HotelAuditService>();
        services.AddScoped<Dotnetdashboard.Application.Events.IHotelEventBus, Dotnetdashboard.Application.Events.HotelEventBus>();
        services.AddScoped<Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher, Dotnetdashboard.Application.Realtime.HotelRealtimePublisher>();
        services.AddLogging();
        services.AddIdentityCore<ApplicationUsers>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();

        var sp = services.BuildServiceProvider();

        // Execute demo seeders in Production context
        await Gate3DemoDataSeeder.SeedGate3LiveDemoOrdersAsync(sp);
        await SaasAcceptanceDataSeeder.SeedSaasAcceptanceDataAsync(sp);

        // Production database MUST contain zero synthetic demo orders or QA tenants
        var orderCount = await db.FoodOrders.CountAsync();
        var tenantCount = await db.Tenants.CountAsync();
        var purchaseCount = await db.Purchases.CountAsync();

        Assert.Equal(0, orderCount);
        Assert.Equal(0, tenantCount);
        Assert.Equal(0, purchaseCount);
    }

    [Fact]
    public async Task StartupDataSeeder_IsIdempotent_AcrossMultipleRuns()
    {
        var (db, conn) = await CreateTestDatabaseAsync();
        await using var _ = conn;
        await using var __ = db;

        // Run seed pass 1
        await StartupDataSeeder.SeedCuratedFoodItemsAsync(db, NullLogger.Instance);
        await StartupDataSeeder.SeedCuratedRoomsAsync(db, "admin@hotel.local", NullLogger.Instance);

        var initialFoodCount = await db.FoodItems.CountAsync();
        var initialRoomCount = await db.Room.CountAsync();

        Assert.Equal(18, initialFoodCount);
        Assert.Equal(6, initialRoomCount);

        // Run seed pass 2 (simulating restart)
        await StartupDataSeeder.SeedCuratedFoodItemsAsync(db, NullLogger.Instance);
        await StartupDataSeeder.SeedCuratedRoomsAsync(db, "admin@hotel.local", NullLogger.Instance);

        var subsequentFoodCount = await db.FoodItems.CountAsync();
        var subsequentRoomCount = await db.Room.CountAsync();

        Assert.Equal(initialFoodCount, subsequentFoodCount);
        Assert.Equal(initialRoomCount, subsequentRoomCount);
    }
}
