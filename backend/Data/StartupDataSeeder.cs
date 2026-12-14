using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Data;

/// <summary>
/// Authoritative, idempotent, and environment-safe startup data seeder.
/// Guarantees that live tenant, room, menu, and property configuration are NEVER silently overwritten.
/// </summary>
public static class StartupDataSeeder
{
    public static async Task SeedDatabaseAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;

        var dbContext = sp.GetRequiredService<ApplicationDbContext>();
        var configuration = sp.GetRequiredService<IConfiguration>();
        var logger = sp.GetRequiredService<ILogger<Program>>();
        var env = sp.GetRequiredService<IHostEnvironment>();
        var businessDateService = sp.GetRequiredService<Dotnetdashboard.Application.Audit.INightAuditService>();

        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(dbContext, logger);
        await businessDateService.GetCurrentBusinessDateAsync();

        var adminEmail = await Dotnetdashboard.Application.Identity.AdminSeeder.SeedAsync(sp, configuration, logger, env);

        await SeedCompanyProfileAsync(dbContext, adminEmail, logger);
        await SeedCuratedFoodItemsAsync(dbContext, logger);
        await SeedCuratedRoomsAsync(dbContext, adminEmail, logger);

        var webHostEnv = sp.GetService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        if (webHostEnv != null)
        {
            await Dotnetdashboard.FoodMenuTaxonomySeeder.SeedAsync(dbContext, webHostEnv);
        }

        // Demo and acceptance data are environment-guarded and never seeded in Production
        if (!env.IsProduction())
        {
            var seedDemoData = configuration.GetValue<bool>("SeedDemoData", true);
            if (seedDemoData)
            {
                await Dotnetdashboard.Gate3DemoDataSeeder.SeedGate3LiveDemoOrdersAsync(services);
            }

            var seedSaasAcceptanceData = configuration.GetValue<bool>("SeedSaasAcceptanceData", env.IsDevelopment());
            if (seedSaasAcceptanceData)
            {
                await Dotnetdashboard.Data.SaasAcceptanceDataSeeder.SeedSaasAcceptanceDataAsync(services);
            }
        }
        else
        {
            logger.LogInformation("[SharannOS Seed] Production environment detected: Demo orders and synthetic acceptance data skipped.");
        }
    }

    public static async Task SeedCompanyProfileAsync(ApplicationDbContext dbContext, string adminEmail, ILogger? logger = null)
    {
        var companyProfile = await dbContext.CompanyProfiles.FirstOrDefaultAsync();
        if (companyProfile == null)
        {
            dbContext.CompanyProfiles.Add(new CompanyProfile
            {
                HotelName = "SharannOS",
                Address = "Udaipur, Rajasthan",
                City = "Udaipur",
                State = "Rajasthan",
                District = "Udaipur",
                ContactNo = "",
                Email = adminEmail,
                LogoPath = "/uploads/brand/sharannos-logo-transparent.png"
            });
            await dbContext.SaveChangesAsync();
            logger?.LogInformation("[SharannOS Seed] Default CompanyProfile initialized.");
        }
        else
        {
            // Existing CompanyProfile branding, name, and contact details must remain untouched across restarts
            logger?.LogDebug("[SharannOS Seed] Existing CompanyProfile '{HotelName}' preserved.", companyProfile.HotelName);
        }
    }

    public static async Task SeedCuratedFoodItemsAsync(ApplicationDbContext dbContext, ILogger? logger = null)
    {
        var curatedFoodItems = GetDefaultCuratedFoodItems();
        var existingFoodItems = await dbContext.FoodItems.ToListAsync();
        var itemsAdded = 0;

        foreach (var seedItem in curatedFoodItems)
        {
            var existingItem = existingFoodItems.FirstOrDefault(item => item.Name.Equals(seedItem.Name, StringComparison.OrdinalIgnoreCase));
            if (existingItem == null)
            {
                dbContext.FoodItems.Add(seedItem);
                itemsAdded++;
            }
            // If the item exists, NEVER overwrite user customizations (Price, IsAvailable, Description, etc.)
        }

        if (itemsAdded > 0)
        {
            await dbContext.SaveChangesAsync();
            logger?.LogInformation("[SharannOS Seed] {Count} reference food items added without modifying existing items.", itemsAdded);
        }
    }

    public static async Task SeedCuratedRoomsAsync(ApplicationDbContext dbContext, string adminEmail, ILogger? logger = null)
    {
        var curatedRooms = GetDefaultCuratedRooms(adminEmail);
        var existingRooms = await dbContext.Room.ToListAsync();
        var roomsAdded = 0;

        foreach (var seedRoom in curatedRooms)
        {
            var existingRoom = existingRooms.FirstOrDefault(room => room.Name.Equals(seedRoom.Name, StringComparison.OrdinalIgnoreCase));
            if (existingRoom == null)
            {
                seedRoom.CreatedAt = DateTime.Now;
                seedRoom.UpdatedAt = DateTime.Now;
                seedRoom.CreatedBy = adminEmail;
                dbContext.Room.Add(seedRoom);
                roomsAdded++;
            }
            // If the room exists, NEVER overwrite price, occupancy, status (e.g. dirty/occupied), or amenities
        }

        if (roomsAdded > 0)
        {
            await dbContext.SaveChangesAsync();
            logger?.LogInformation("[SharannOS Seed] {Count} reference rooms added without modifying existing rooms.", roomsAdded);
        }
    }

    public static List<FoodItem> GetDefaultCuratedFoodItems() => new()
    {
        new() { Name = "Masala Tea", Category = "Beverage", MealPeriod = "All Day", Description = "Freshly brewed tea with palace spices", Price = 60, IsVegetarian = true, IsFeatured = true, PrepMinutes = 8, SortOrder = 1 },
        new() { Name = "Filter Coffee", Category = "Beverage", MealPeriod = "All Day", Description = "South Indian style hot filter coffee", Price = 90, IsVegetarian = true, IsFeatured = true, PrepMinutes = 8, SortOrder = 2 },
        new() { Name = "Fresh Lime Soda", Category = "Beverage", MealPeriod = "All Day", Description = "Sweet, salted or mixed sparkling lime cooler", Price = 120, IsVegetarian = true, PrepMinutes = 6, SortOrder = 3 },
        new() { Name = "Poha with Sev", Category = "Breakfast", MealPeriod = "Breakfast", Description = "Light flattened rice with herbs, peanuts and sev", Price = 140, IsVegetarian = true, PrepMinutes = 12, SortOrder = 4 },
        new() { Name = "Aloo Paratha Curd", Category = "Breakfast", MealPeriod = "Breakfast", Description = "Stuffed paratha served with curd, pickle and butter", Price = 180, IsVegetarian = true, IsFeatured = true, PrepMinutes = 18, SortOrder = 5 },
        new() { Name = "Veg Sandwich", Category = "Snacks", MealPeriod = "All Day", Description = "Grilled sandwich with vegetables and mint chutney", Price = 160, IsVegetarian = true, PrepMinutes = 15, SortOrder = 6 },
        new() { Name = "Paneer Tikka", Category = "Starters", MealPeriod = "Lunch", Description = "Tandoor grilled paneer with bell peppers and chutney", Price = 280, IsVegetarian = true, IsFeatured = true, PrepMinutes = 22, SortOrder = 7 },
        new() { Name = "Hara Bhara Kebab", Category = "Starters", MealPeriod = "Dinner", Description = "Spinach, peas and potato kebab with house dip", Price = 240, IsVegetarian = true, PrepMinutes = 20, SortOrder = 8 },
        new() { Name = "Chicken Tikka", Category = "Non-Veg Starters", MealPeriod = "Dinner", Description = "Chargrilled chicken morsels with royal marinade", Price = 360, IsVegetarian = false, IsFeatured = true, PrepMinutes = 25, SortOrder = 9 },
        new() { Name = "Dal Tadka", Category = "Main Course", MealPeriod = "Lunch", Description = "Yellow dal with aromatic tempering", Price = 220, IsVegetarian = true, PrepMinutes = 20, SortOrder = 10 },
        new() { Name = "Paneer Butter Masala", Category = "Main Course", MealPeriod = "Dinner", Description = "Paneer in rich tomato gravy", Price = 320, IsVegetarian = true, IsFeatured = true, PrepMinutes = 25, SortOrder = 11 },
        new() { Name = "Laal Maas", Category = "Non-Veg Main Course", MealPeriod = "Dinner", Description = "Rajasthani mutton curry with Mathania chilli", Price = 520, IsVegetarian = false, IsFeatured = true, PrepMinutes = 35, SortOrder = 12 },
        new() { Name = "Veg Biryani", Category = "Rice & Biryani", MealPeriod = "Lunch", Description = "Fragrant basmati rice with vegetables and raita", Price = 280, IsVegetarian = true, PrepMinutes = 25, SortOrder = 13 },
        new() { Name = "Jeera Rice", Category = "Rice & Biryani", MealPeriod = "All Day", Description = "Steamed basmati rice tempered with cumin", Price = 180, IsVegetarian = true, PrepMinutes = 15, SortOrder = 14 },
        new() { Name = "Butter Naan", Category = "Breads", MealPeriod = "All Day", Description = "Tandoor baked soft naan finished with butter", Price = 70, IsVegetarian = true, PrepMinutes = 10, SortOrder = 15 },
        new() { Name = "Gulab Jamun", Category = "Dessert", MealPeriod = "All Day", Description = "Warm milk dumplings in saffron syrup", Price = 140, IsVegetarian = true, PrepMinutes = 8, SortOrder = 16 },
        new() { Name = "Royal Thali", Category = "Chef Special", MealPeriod = "Lunch", Description = "Curated vegetarian thali with dal, sabzi, rice, breads and dessert", Price = 650, IsVegetarian = true, IsFeatured = true, PrepMinutes = 30, SortOrder = 17 },
        new() { Name = "Kids Mini Meal", Category = "Kids Menu", MealPeriod = "All Day", Description = "Mild paneer roll, fries and fresh juice", Price = 260, IsVegetarian = true, PrepMinutes = 18, SortOrder = 18 }
    };

    public static List<Room> GetDefaultCuratedRooms(string adminEmail) => new()
    {
        new() { Name = "Royal Suite 101", Floor = 1, RoomType = "Royal Suite", BedType = "King Size", Occupancy = 3, Price = 125000, Extension = 101, Adult = 2, Children = 1, ExtraAdult = 1, Amenity = "Lake view, private jharokha, butler service, Wi-Fi, breakfast", RoomImage1 = "/uploads/palace/suite.jpg", RoomImage2 = "/uploads/palace/hero-palace.jpg", RoomImage3 = "/uploads/palace/property-udaipur.jpg", RoomImage4 = "/uploads/palace/property-jaipur.jpg", Status = 1 },
        new() { Name = "Heritage Chamber 102", Floor = 1, RoomType = "Heritage Chamber", BedType = "Queen Size", Occupancy = 2, Price = 75000, Extension = 102, Adult = 2, Children = 0, ExtraAdult = 0, Amenity = "Courtyard view, handloom textiles, Wi-Fi, breakfast", RoomImage1 = "/uploads/palace/property-jaipur.jpg", RoomImage2 = "/uploads/palace/suite.jpg", RoomImage3 = "/uploads/palace/property-udaipur.jpg", RoomImage4 = "/uploads/palace/property-jodhpur.jpg", Status = 1 },
        new() { Name = "Garden View Deluxe 201", Floor = 2, RoomType = "Deluxe", BedType = "King Size", Occupancy = 3, Price = 42000, Extension = 201, Adult = 2, Children = 1, ExtraAdult = 1, Amenity = "Garden view, work desk, Wi-Fi, tea service", RoomImage1 = "/uploads/palace/property-udaipur.jpg", RoomImage2 = "/uploads/palace/property-jaipur.jpg", RoomImage3 = "/uploads/palace/suite.jpg", RoomImage4 = "/uploads/palace/hero-palace.jpg", Status = 1 },
        new() { Name = "Jaipur Courtyard 202", Floor = 2, RoomType = "Courtyard Room", BedType = "Twin Bed", Occupancy = 2, Price = 38000, Extension = 202, Adult = 2, Children = 0, ExtraAdult = 0, Amenity = "Courtyard access, breakfast, Wi-Fi, room dining", RoomImage1 = "/uploads/palace/property-jaipur.jpg", RoomImage2 = "/uploads/palace/property-udaipur.jpg", RoomImage3 = "/uploads/palace/property-jodhpur.jpg", RoomImage4 = "/uploads/palace/suite.jpg", Status = 1 },
        new() { Name = "Jodhpur Terrace Suite 301", Floor = 3, RoomType = "Terrace Suite", BedType = "King Size", Occupancy = 4, Price = 98000, Extension = 301, Adult = 2, Children = 2, ExtraAdult = 1, Amenity = "Private terrace, city view, vintage cart transfer, Wi-Fi", RoomImage1 = "/uploads/palace/property-jodhpur.jpg", RoomImage2 = "/uploads/palace/hero-palace.jpg", RoomImage3 = "/uploads/palace/suite.jpg", RoomImage4 = "/uploads/palace/property-jaipur.jpg", Status = 1 },
        new() { Name = "Grand Presidential Residence 401", Floor = 4, RoomType = "Presidential Residence", BedType = "King Size", Occupancy = 5, Price = 350000, Extension = 401, Adult = 4, Children = 1, ExtraAdult = 2, Amenity = "Plunge pool, butler service, vintage car transfer, dining lounge", RoomImage1 = "/uploads/palace/hero-palace.jpg", RoomImage2 = "/uploads/palace/suite.jpg", RoomImage3 = "/uploads/palace/property-jodhpur.jpg", RoomImage4 = "/uploads/palace/property-udaipur.jpg", Status = 1 }
    };
}
