using System.Text;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard;

public static class FoodMenuTaxonomySeeder
{
    private sealed record DemoItem(
        string Name,
        string Description,
        decimal Price,
        string MealPeriod,
        string Cuisine,
        string Course,
        BaseFoodType BaseType,
        DietaryFlags Dietary,
        AllergenFlags Allergens,
        SpiceLevel Spice,
        int Prep,
        string Station,
        bool Signature = false);

    public static async Task SeedAsync(ApplicationDbContext db, IWebHostEnvironment env)
    {
        var venue = await EnsureVenueAsync(db);
        var menu = await EnsureMenuAsync(db, venue.Id);
        var categories = await EnsureCategoriesAsync(db, menu.Id);
        var items = BuildItems();

        foreach (var item in items)
        {
            var category = categories[item.Course];
            var imagePath = EnsureMenuImage(env, item.Name, item.Course);
            var existing = await db.FoodItems.FirstOrDefaultAsync(i => i.Name == item.Name);
            if (existing == null)
            {
                db.FoodItems.Add(new FoodItem
                {
                    VenueId = venue.Id,
                    MenuId = menu.Id,
                    CategoryId = category.Id,
                    Name = item.Name,
                    Description = item.Description,
                    Price = item.Price,
                    Category = item.Cuisine,
                    MealPeriod = item.MealPeriod,
                    BaseFoodType = item.BaseType,
                    IsVegetarian = item.BaseType == BaseFoodType.Vegetarian,
                    DietaryFlags = item.Dietary,
                    AllergenFlags = item.Allergens,
                    SpiceLevel = item.Spice,
                    PrepMinutes = item.Prep,
                    KitchenStation = item.Station,
                    ServingSize = item.Course.Contains("Beverage") || IsBeverageCourse(item.Course) ? "Glass / Bottle" : "A la carte",
                    ImagePath = imagePath,
                    IsAvailable = true,
                    IsSoldOut = false,
                    IsArchived = false,
                    IsFeatured = item.Signature,
                    IsChefSignature = item.Signature,
                    IsRoomServiceEligible = !item.MealPeriod.Contains("Alcohol"),
                    IsDineInEligible = true,
                    SortOrder = items.IndexOf(item) + 1,
                    CreatedAt = DateTime.UtcNow
                });
            }
            else
            {
                if (existing.VenueId == null || existing.VenueId == 0) existing.VenueId = venue.Id;
                if (existing.MenuId == null || existing.MenuId == 0) existing.MenuId = menu.Id;
                if (existing.CategoryId == null || existing.CategoryId == 0) existing.CategoryId = category.Id;
                if (string.IsNullOrWhiteSpace(existing.ImagePath)) existing.ImagePath = imagePath;
                if (string.IsNullOrWhiteSpace(existing.KitchenStation)) existing.KitchenStation = item.Station;
                if (string.IsNullOrWhiteSpace(existing.Description)) existing.Description = item.Description;
                if (string.IsNullOrWhiteSpace(existing.Category)) existing.Category = item.Cuisine;
                if (string.IsNullOrWhiteSpace(existing.MealPeriod)) existing.MealPeriod = item.MealPeriod;
                if (existing.BaseFoodType == 0)
                {
                    existing.BaseFoodType = item.BaseType;
                    existing.IsVegetarian = item.BaseType == BaseFoodType.Vegetarian;
                }
                // Existing prices, availability (86 status), and archive flags are strictly preserved across restarts
            }
        }

        BackfillExistingFoodImages(db, env);
        await db.SaveChangesAsync();
    }

    private static async Task<DiningVenue> EnsureVenueAsync(ApplicationDbContext db)
    {
        var venue = await db.DiningVenues.FirstOrDefaultAsync(v => v.PropertyId == 1 && v.Code == "ALLDAY");
        if (venue == null)
        {
            venue = new DiningVenue
            {
                PropertyId = 1,
                Name = "Maharaja Pavilion",
                Code = "ALLDAY",
                VenueType = DiningVenueType.AllDayDining,
                Cuisine = "Indian, Continental, Asian, Beverages",
                Description = "All-day luxury hotel restaurant, lounge and room-dining production menu.",
                OpeningHoursDisplay = "06:00 - 23:30",
                DressCode = "Smart Casual",
                IsActive = true,
                SortOrder = 1,
                CreatedAt = DateTime.UtcNow
            };
            db.DiningVenues.Add(venue);
            await db.SaveChangesAsync();
        }
        else
        {
            venue.SortOrder = 1;
            venue.Cuisine = "Indian, Continental, Asian, Beverages";
            venue.IsActive = true;
        }

        return venue;
    }

    private static async Task<DiningMenu> EnsureMenuAsync(ApplicationDbContext db, int venueId)
    {
        var menu = await db.DiningMenus.FirstOrDefaultAsync(m => m.VenueId == venueId && m.Name == "Luxury Taxonomy Master Menu");
        if (menu == null)
        {
            menu = new DiningMenu
            {
                VenueId = venueId,
                Name = "Luxury Taxonomy Master Menu",
                MealPeriod = "All Day",
                IsActive = true,
                SortOrder = 0
            };
            db.DiningMenus.Add(menu);
            await db.SaveChangesAsync();
        }
        else
        {
            menu.IsActive = true;
            menu.SortOrder = 0;
        }

        return menu;
    }

    private static async Task<Dictionary<string, MenuCategory>> EnsureCategoriesAsync(ApplicationDbContext db, int menuId)
    {
        var required = new[]
        {
            "Breakfast", "Soups", "Salads", "Starters", "Kebabs & Tandoor", "Main Course", "Curries", "Dal",
            "Rice & Biryani", "Indian Breads", "Pasta", "Pizza", "Sandwiches & Burgers", "Noodles", "Snacks",
            "Accompaniments", "Indian Mithai", "Traditional Indian Desserts", "Rajasthani Desserts", "Cakes",
            "Pastries", "Chocolate Desserts", "Ice Cream", "Kulfi", "Sorbet", "Sugar-Free Desserts",
            "Tea", "Coffee", "Hot Chocolate", "Fresh Juice", "Cold-Pressed Juice", "Smoothies", "Milkshakes",
            "Lassi", "Mocktails", "Soft Drinks", "Soda & Tonic", "Mineral Water", "Sparkling Water",
            "Beer", "Wine", "Champagne / Sparkling Wine", "Whisky", "Scotch", "Bourbon", "Vodka", "Gin",
            "Rum", "Tequila", "Brandy / Cognac", "Liqueurs", "Cocktails"
        };

        var existing = await db.MenuCategories.Where(c => c.MenuId == menuId).ToListAsync();
        for (var i = 0; i < required.Length; i++)
        {
            if (existing.All(c => c.Name != required[i]))
            {
                db.MenuCategories.Add(new MenuCategory
                {
                    MenuId = menuId,
                    Name = required[i],
                    Description = $"Operational classification: {required[i]}",
                    SortOrder = i + 1,
                    IsActive = true
                });
            }
        }

        await db.SaveChangesAsync();
        return await db.MenuCategories
            .Where(c => c.MenuId == menuId)
            .ToDictionaryAsync(c => c.Name);
    }

    private static List<DemoItem> BuildItems() =>
    [
        new("Masala Dosa", "Crisp rice-lentil crepe with spiced potato, sambar and coconut chutney.", 360, "Breakfast", "South Indian", "Breakfast", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.Mild, 18, "South Indian", true),
        new("Idli Sambar", "Steamed rice cakes with lentil sambar and trio of chutneys.", 280, "Breakfast", "South Indian", "Breakfast", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.Mild, 14, "South Indian"),
        new("Vegetarian Upma", "Semolina breakfast tossed with curry leaves, vegetables and cashews.", 260, "Breakfast", "South Indian", "Breakfast", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.TreeNut, SpiceLevel.Mild, 12, "South Indian"),
        new("Eggs Benedict", "Poached eggs, toasted muffin, hollandaise and breakfast potatoes.", 520, "Breakfast", "Continental", "Breakfast", BaseFoodType.ContainsEgg, DietaryFlags.None, AllergenFlags.Egg | AllergenFlags.Milk, SpiceLevel.None, 18, "Continental"),
        new("Jain Paneer Tikka", "No onion, no garlic paneer tikka with Jain green chutney.", 620, "Dinner", "North Indian", "Kebabs & Tandoor", BaseFoodType.Vegetarian, DietaryFlags.Jain | DietaryFlags.GlutenFree, AllergenFlags.Milk, SpiceLevel.Medium, 24, "Tandoor", true),
        new("Paneer Tikka", "Tandoor roasted cottage cheese with bell peppers and kasundi-spiced marinade.", 590, "Dinner", "North Indian", "Kebabs & Tandoor", BaseFoodType.Vegetarian, DietaryFlags.GlutenFree, AllergenFlags.Milk, SpiceLevel.Medium, 22, "Tandoor"),
        new("Murgh Malai Kebab", "Cream-marinated chicken kebabs finished in the clay oven.", 760, "Dinner", "Mughlai", "Kebabs & Tandoor", BaseFoodType.NonVegetarian, DietaryFlags.Halal, AllergenFlags.Milk, SpiceLevel.Mild, 26, "Tandoor"),
        new("Chicken Chettinad", "Peppery South Indian chicken curry with roasted coconut and stone-ground spices.", 820, "Dinner", "South Indian", "Main Course", BaseFoodType.NonVegetarian, DietaryFlags.None, AllergenFlags.None, SpiceLevel.Spicy, 32, "Indian Hot Kitchen"),
        new("Murgh Makhani", "North Indian butter chicken simmered in tomato, kasuri methi and cultured cream.", 860, "Dinner", "North Indian", "Main Course", BaseFoodType.NonVegetarian, DietaryFlags.Halal, AllergenFlags.Milk, SpiceLevel.Medium, 30, "Indian Hot Kitchen", true),
        new("Laal Maas", "Rajasthani mutton curry cooked with Mathania chilli and smoked ghee.", 980, "Dinner", "Rajasthani", "Main Course", BaseFoodType.NonVegetarian, DietaryFlags.None, AllergenFlags.Milk, SpiceLevel.ExtraSpicy, 38, "Indian Hot Kitchen", true),
        new("Jain Dal Tadka", "Yellow lentils tempered without onion or garlic, finished with cumin and asafoetida.", 420, "Lunch", "North Indian", "Dal", BaseFoodType.Vegetarian, DietaryFlags.Jain | DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.Mild, 18, "Indian Hot Kitchen"),
        new("Dal Baati Churma", "Rajasthani baati, panchmel dal and cardamom churma.", 720, "Lunch", "Rajasthani", "Main Course", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk | AllergenFlags.WheatGluten, SpiceLevel.Medium, 34, "Indian Hot Kitchen", true),
        new("Vegetable Thai Green Curry", "Thai basil coconut curry with seasonal vegetables and jasmine rice.", 690, "Dinner", "Thai", "Curries", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.Medium, 24, "Asian Kitchen"),
        new("Hakka Noodles", "Wok-tossed noodles with vegetables, scallions and light soy.", 520, "All-Day Dining", "Chinese", "Noodles", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.WheatGluten | AllergenFlags.Soy, SpiceLevel.Mild, 18, "Asian Kitchen"),
        new("Margherita Pizza", "San Marzano tomato, mozzarella and basil on hand-stretched dough.", 640, "All-Day Dining", "Italian", "Pizza", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk | AllergenFlags.WheatGluten, SpiceLevel.None, 22, "Continental"),
        new("Club Sandwich", "Triple-decker grilled sandwich with chicken, egg, lettuce and fries.", 680, "In-Room Dining", "Continental", "Sandwiches & Burgers", BaseFoodType.NonVegetarian, DietaryFlags.None, AllergenFlags.Egg | AllergenFlags.WheatGluten, SpiceLevel.None, 18, "IRD Pantry"),
        new("Kids Paneer Roll", "Mild paneer kathi roll with potato smiles and fresh fruit.", 390, "Kids Menu", "North Indian", "Snacks", BaseFoodType.Vegetarian, DietaryFlags.KidsMenu, AllergenFlags.Milk | AllergenFlags.WheatGluten, SpiceLevel.None, 16, "IRD Pantry"),
        new("Steamed Basmati Rice", "Long-grain basmati steamed to order.", 260, "All-Day Dining", "North Indian", "Rice & Biryani", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree | DietaryFlags.Jain, AllergenFlags.None, SpiceLevel.None, 14, "Indian Hot Kitchen"),
        new("Garlic Naan", "Tandoor-baked naan brushed with garlic butter.", 180, "All-Day Dining", "North Indian", "Indian Breads", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk | AllergenFlags.WheatGluten, SpiceLevel.None, 10, "Tandoor"),
        new("Gulab Jamun", "Warm khoya dumplings in saffron-cardamom syrup.", 320, "Desserts", "Dessert", "Indian Mithai", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk | AllergenFlags.WheatGluten, SpiceLevel.None, 8, "Pastry"),
        new("Malai Kulfi", "Slow-reduced milk kulfi with pistachio dust.", 340, "Desserts", "Dessert", "Kulfi", BaseFoodType.Vegetarian, DietaryFlags.GlutenFree, AllergenFlags.Milk | AllergenFlags.TreeNut, SpiceLevel.None, 6, "Pastry"),
        new("Vanilla Bean Ice Cream", "Madagascar vanilla ice cream with almond praline and berry compote.", 320, "Desserts", "Dessert", "Ice Cream", BaseFoodType.Vegetarian, DietaryFlags.GlutenFree, AllergenFlags.Milk | AllergenFlags.TreeNut, SpiceLevel.None, 4, "Pastry"),
        new("Mango Sorbet", "Seasonal mango sorbet with mint and lime zest.", 300, "Desserts", "Dessert", "Sorbet", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.None, 5, "Pastry"),
        new("Sugar-Free Rasmalai", "Stevia-sweetened rasmalai with saffron milk.", 380, "Desserts", "Dessert", "Sugar-Free Desserts", BaseFoodType.Vegetarian, DietaryFlags.GlutenFree, AllergenFlags.Milk | AllergenFlags.TreeNut, SpiceLevel.None, 8, "Pastry"),
        new("Masala Chai", "Assam tea simmered with ginger, cardamom and cloves.", 180, "Beverages", "Beverage", "Tea", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk, SpiceLevel.None, 7, "Beverage"),
        new("South Indian Filter Coffee", "Decoction coffee with hot milk and brass davara service.", 220, "Beverages", "Beverage", "Coffee", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.Milk, SpiceLevel.None, 8, "Beverage"),
        new("Fresh Orange Juice", "Freshly pressed orange juice served chilled.", 320, "Beverages", "Beverage", "Fresh Juice", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.None, 6, "Beverage"),
        new("Cold-Pressed Green Juice", "Spinach, cucumber, apple, ginger and lime cold-pressed juice.", 420, "Beverages", "Beverage", "Cold-Pressed Juice", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree | DietaryFlags.HealthyChoice, AllergenFlags.None, SpiceLevel.None, 8, "Beverage"),
        new("Virgin Mojito", "Mint, lime, sugar and soda built as a zero-alcohol cooler.", 390, "Beverages", "Beverage", "Mocktails", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.None, 6, "Bar"),
        new("Kokum Spritz", "Kokum, lime, jaggery and sparkling soda.", 360, "Beverages", "Beverage", "Mocktails", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.None, 6, "Bar"),
        new("Classic Cola", "Chilled premium packaged cola.", 180, "Beverages", "Beverage", "Soft Drinks", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.None, SpiceLevel.None, 2, "Beverage"),
        new("Sparkling Mineral Water", "Imported sparkling mineral water, 750 ml.", 340, "Beverages", "Beverage", "Sparkling Water", BaseFoodType.Vegetarian, DietaryFlags.Vegan | DietaryFlags.GlutenFree | DietaryFlags.DairyFree, AllergenFlags.None, SpiceLevel.None, 2, "Beverage"),
        new("Kingfisher Premium Beer", "Indian lager, served chilled.", 480, "Alcoholic", "Beverage", "Beer", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.WheatGluten, SpiceLevel.None, 2, "Bar"),
        new("Sula Brut Sparkling Wine", "Indian sparkling wine served by the glass.", 950, "Alcoholic", "Beverage", "Champagne / Sparkling Wine", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.None, SpiceLevel.None, 3, "Bar"),
        new("Single Malt Whisky", "Premium single malt whisky, 60 ml pour.", 1450, "Alcoholic", "Beverage", "Whisky", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.None, SpiceLevel.None, 3, "Bar"),
        new("Gin & Tonic", "London dry gin, tonic water and lime.", 980, "Alcoholic", "Beverage", "Cocktails", BaseFoodType.Vegetarian, DietaryFlags.None, AllergenFlags.None, SpiceLevel.None, 5, "Bar")
    ];

    private static bool IsBeverageCourse(string course) =>
        course.Contains("Tea") || course.Contains("Coffee") || course.Contains("Juice") || course.Contains("Mocktail") ||
        course.Contains("Drink") || course.Contains("Water") || course.Contains("Beer") || course.Contains("Wine") ||
        course.Contains("Whisky") || course.Contains("Vodka") || course.Contains("Gin") || course.Contains("Rum") ||
        course.Contains("Cocktail");

    private static string EnsureMenuImage(IWebHostEnvironment env, string itemName, string course)
    {
        var slug = Slugify(itemName);
        var folder = Path.Combine(env.WebRootPath, "uploads", "food");
        Directory.CreateDirectory(folder);

        if (File.Exists(Path.Combine(folder, $"{slug}.jpg")))
            return $"/uploads/food/{slug}.jpg";
        if (File.Exists(Path.Combine(folder, $"{slug}.jpeg")))
            return $"/uploads/food/{slug}.jpeg";
        if (File.Exists(Path.Combine(folder, $"{slug}.png")))
            return $"/uploads/food/{slug}.png";
        return EnsureCategoryFallbackImage(folder, course, itemName);
    }

    private static void BackfillExistingFoodImages(ApplicationDbContext db, IWebHostEnvironment env)
    {
        var folder = Path.Combine(env.WebRootPath, "uploads", "food");
        Directory.CreateDirectory(folder);

        foreach (var item in db.FoodItems)
        {
            if (NeedsFallbackImage(env, item.ImagePath))
            {
                var course = string.IsNullOrWhiteSpace(item.Category) ? item.MealPeriod : item.Category;
                item.ImagePath = EnsureCategoryFallbackImage(folder, course ?? string.Empty, item.Name);
            }
        }
    }

    private static bool NeedsFallbackImage(IWebHostEnvironment env, string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return true;
        }

        if (imagePath.Contains("/uploads/food/fallbacks/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var extension = Path.GetExtension(imagePath);
        if (extension.Equals(".svg", StringComparison.OrdinalIgnoreCase) &&
            imagePath.StartsWith("/uploads/food/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (imagePath.StartsWith("/uploads/food/", StringComparison.OrdinalIgnoreCase))
        {
            var relativePath = imagePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            return !File.Exists(Path.Combine(env.WebRootPath, relativePath));
        }

        return false;
    }

    private static string EnsureCategoryFallbackImage(string foodFolder, string course, string itemName)
    {
        var fallback = ResolveFallbackTheme(course, itemName);
        var fallbackFolder = Path.Combine(foodFolder, "fallbacks");
        Directory.CreateDirectory(fallbackFolder);

        var fileName = $"{fallback.Slug}.svg";
        var physicalPath = Path.Combine(fallbackFolder, fileName);
        if (File.Exists(physicalPath))
        {
            return $"/uploads/food/fallbacks/{fileName}";
        }

        var title = System.Security.SecurityElement.Escape(fallback.Title);
        var subtitle = System.Security.SecurityElement.Escape(fallback.Subtitle);
        var svg = $"""
<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="750" viewBox="0 0 1200 750">
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="{fallback.Bg1}"/>
      <stop offset="1" stop-color="{fallback.Bg2}"/>
    </linearGradient>
    <radialGradient id="plate" cx="50%" cy="42%" r="52%">
      <stop offset="0" stop-color="#fffdf8"/>
      <stop offset=".64" stop-color="#fbf0df"/>
      <stop offset="1" stop-color="#d7b77c"/>
    </radialGradient>
    <filter id="shadow" x="-20%" y="-20%" width="140%" height="140%">
      <feDropShadow dx="0" dy="18" stdDeviation="22" flood-color="#24170c" flood-opacity=".24"/>
    </filter>
  </defs>
  <rect width="1200" height="750" fill="url(#bg)"/>
  <path d="M0 612 C210 560 337 643 520 604 C725 560 859 492 1200 560 L1200 750 L0 750 Z" fill="#20120c" opacity=".12"/>
  <circle cx="600" cy="342" r="226" fill="url(#plate)" stroke="#fff7e7" stroke-width="18" filter="url(#shadow)"/>
  <circle cx="600" cy="342" r="154" fill="{fallback.Accent}" opacity=".11"/>
  <path d="{fallback.PathA}" fill="none" stroke="{fallback.Accent}" stroke-width="34" stroke-linecap="round" stroke-linejoin="round"/>
  <path d="{fallback.PathB}" fill="none" stroke="{fallback.Detail}" stroke-width="20" stroke-linecap="round" stroke-linejoin="round" opacity=".78"/>
  <circle cx="488" cy="306" r="18" fill="{fallback.Detail}" opacity=".78"/>
  <circle cx="710" cy="378" r="14" fill="{fallback.Accent}" opacity=".65"/>
  <circle cx="662" cy="254" r="11" fill="#ffffff" opacity=".82"/>
  <text x="600" y="642" text-anchor="middle" font-family="Georgia, 'Times New Roman', serif" font-size="52" fill="#3a2114">{title}</text>
  <text x="600" y="694" text-anchor="middle" font-family="'Plus Jakarta Sans', Arial, sans-serif" font-size="23" font-weight="800" letter-spacing="5" fill="#7a684f">{subtitle}</text>
</svg>
""";
        File.WriteAllText(physicalPath, svg, Encoding.UTF8);
        return $"/uploads/food/fallbacks/{fileName}";
    }

    private sealed record FallbackTheme(string Slug, string Title, string Subtitle, string Bg1, string Bg2, string Accent, string Detail, string PathA, string PathB);

    private static FallbackTheme ResolveFallbackTheme(string course, string itemName)
    {
        var value = $"{course} {itemName}".ToLowerInvariant();
        if (value.Contains("tea") || value.Contains("coffee") || value.Contains("juice") || value.Contains("mocktail") ||
            value.Contains("water") || value.Contains("beer") || value.Contains("wine") || value.Contains("whisky") || value.Contains("tonic") || value.Contains("cola"))
        {
            return new("beverages", "Curated Beverage", "BAR & BEVERAGE", "#f8efe0", "#d7c8a5", "#7a1020", "#b8863b", "M520 222 L680 222 L652 474 L548 474 Z", "M552 268 C595 292 628 292 668 268");
        }

        if (value.Contains("dessert") || value.Contains("mithai") || value.Contains("kulfi") || value.Contains("ice cream") || value.Contains("sorbet") || value.Contains("rasmalai"))
        {
            return new("desserts", "Signature Dessert", "PASTRY ATELIER", "#fff3ee", "#e8c6bc", "#8a1024", "#c79545", "M452 438 C520 300 683 300 748 438", "M488 402 C560 442 642 442 714 402");
        }

        if (value.Contains("kebab") || value.Contains("tandoor") || value.Contains("tikka") || value.Contains("naan"))
        {
            return new("tandoor", "Tandoor Selection", "CLAY OVEN", "#fff0de", "#d9a765", "#9b3f16", "#5f2712", "M430 424 C518 352 682 352 770 424", "M480 300 L720 402");
        }

        if (value.Contains("breakfast") || value.Contains("dosa") || value.Contains("idli") || value.Contains("upma") || value.Contains("eggs"))
        {
            return new("breakfast", "Breakfast Service", "MORNING KITCHEN", "#fff8e9", "#d5c28c", "#91651f", "#2f6f4e", "M430 360 C500 274 702 274 770 360", "M462 414 C540 462 660 462 738 414");
        }

        if (value.Contains("noodle") || value.Contains("thai") || value.Contains("asian") || value.Contains("green curry"))
        {
            return new("asian", "Asian Kitchen", "WOK & CURRY", "#eef6ef", "#b8cdbb", "#176a41", "#b8863b", "M424 390 C518 454 682 454 776 390", "M470 302 C560 342 650 342 730 302");
        }

        if (value.Contains("pizza") || value.Contains("sandwich") || value.Contains("club") || value.Contains("continental") || value.Contains("pasta"))
        {
            return new("continental", "Continental Plate", "ALL-DAY DINING", "#f2f0eb", "#c9bba6", "#7a1020", "#b8863b", "M430 420 L600 262 L770 420 Z", "M506 416 L694 416");
        }

        if (value.Contains("rice") || value.Contains("biryani") || value.Contains("dal") || value.Contains("curry") || value.Contains("maas") || value.Contains("makhani"))
        {
            return new("indian-main-course", "Indian Main Course", "PALACE KITCHEN", "#fff1dd", "#cfa06a", "#7a1020", "#d5a546", "M420 430 C505 334 695 334 780 430", "M480 280 C540 238 660 238 720 280");
        }

        return new("chef-selection", "Chef Selection", "ROOM DINING", "#f8efe0", "#d8c29a", "#7a1020", "#b8863b", "M420 430 C500 340 700 340 780 430", "M470 318 C550 270 650 270 730 318");
    }

    private static string Slugify(string value)
    {
        var sb = new StringBuilder();
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (char.IsWhiteSpace(ch) || ch == '&' || ch == '/') sb.Append('-');
        }
        return string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
    }
}
