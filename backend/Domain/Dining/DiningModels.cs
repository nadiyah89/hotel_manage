using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Dotnetdashboard.Models;

namespace Dotnetdashboard.Domain.Dining;

/// <summary>
/// Core mutually exclusive base dietary categorization (standard for Indian and international hospitality).
/// </summary>
public enum BaseFoodType
{
    Vegetarian = 1,
    NonVegetarian = 2,
    ContainsEgg = 3
}

/// <summary>
/// Independent dietary attributes that can be combined with any base food type.
/// </summary>
[Flags]
public enum DietaryFlags
{
    None = 0,
    Vegan = 1 << 0,
    Jain = 1 << 1,
    GlutenFree = 1 << 2,
    DairyFree = 1 << 3,
    NutFree = 1 << 4,
    HealthyChoice = 1 << 5,
    KidsMenu = 1 << 6,
    ChefSignature = 1 << 7,
    Halal = 1 << 8,
    Organic = 1 << 9
}

/// <summary>
/// Structured commercial allergens for guest safety and declared allergen notices.
/// </summary>
[Flags]
public enum AllergenFlags
{
    None = 0,
    Milk = 1 << 0,
    Egg = 1 << 1,
    Peanut = 1 << 2,
    TreeNut = 1 << 3,
    Soy = 1 << 4,
    WheatGluten = 1 << 5,
    Sesame = 1 << 6,
    Fish = 1 << 7,
    Shellfish = 1 << 8
}

public enum SpiceLevel
{
    None = 0,
    Mild = 1,
    Medium = 2,
    Spicy = 3,
    ExtraSpicy = 4
}

public enum DiningVenueType
{
    InRoomDining = 1,
    AllDayDining = 2,
    SpecialtyRestaurant = 3,
    LobbyLounge = 4,
    Bar = 5,
    Poolside = 6,
    Banquets = 7,
    ExecutiveLounge = 8
}

public enum TrayClearanceStatus
{
    NotRequired = 0,
    Pending = 1,
    PickupRequested = 2,
    Collected = 3
}

public static class KitchenItemStatus
{
    public const string Queued = "Queued";
    public const string Preparing = "Preparing";
    public const string Ready = "Ready";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] ActiveItemStatuses = [Queued, Preparing, Ready];
}

public static class KitchenCourseType
{
    public const string Beverage = "Beverage";
    public const string Starter = "Starter";
    public const string Soup = "Soup";
    public const string Main = "Main";
    public const string Dessert = "Dessert";
    public const string Unknown = "Unknown";
}

/// <summary>
/// Physical or operational dining venue within a property (e.g. All-Day Dining, In-Room Dining, Lounge).
/// Code is scoped uniquely per property.
/// </summary>
public class DiningVenue
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string Code { get; set; } = string.Empty; // e.g. "IRD", "ALLDAY" (unique per PropertyId)

    public DiningVenueType VenueType { get; set; } = DiningVenueType.AllDayDining;

    [MaxLength(100)]
    public string Cuisine { get; set; } = "Multi-Cuisine";

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(100)]
    public string OpeningHoursDisplay { get; set; } = "06:00 - 23:00";

    [MaxLength(100)]
    public string DressCode { get; set; } = "Smart Casual";

    [MaxLength(20)]
    public string Extension { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? ImagePath { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<VenueOperatingSchedule> Schedules { get; set; } = new();
    public List<DiningMenu> Menus { get; set; } = new();
}

/// <summary>
/// Physical restaurant table scoped to a dining venue. Contains no guest PII.
/// </summary>
public class DiningTable
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int DiningVenueId { get; set; }
    public DiningVenue? DiningVenue { get; set; }

    [Required]
    [MaxLength(50)]
    public string TableCode { get; set; } = string.Empty;

    [MaxLength(100)]
    public string DisplayName { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;
    public int QrKeyVersion { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Configurable operating schedule per venue supporting day-of-week, 24-hr, and midnight-crossing hours.
/// </summary>
public class VenueOperatingSchedule
{
    public int Id { get; set; }
    public int VenueId { get; set; }
    public DiningVenue? Venue { get; set; }

    public DayOfWeek? DayOfWeek { get; set; } // null = Applies to all days
    public TimeSpan OpeningTime { get; set; } = TimeSpan.FromHours(6);
    public TimeSpan ClosingTime { get; set; } = TimeSpan.FromHours(23);
    public TimeSpan? LastOrderTime { get; set; } = TimeSpan.FromHours(22.5);

    public bool Is24Hours { get; set; }
    public bool IsClosed { get; set; }

    [MaxLength(200)]
    public string? TemporaryClosureReason { get; set; }
}

/// <summary>
/// Menu catalog scoped to a venue (e.g. All-Day Menu, Breakfast Buffet, Late-Night IRD).
/// </summary>
public class DiningMenu
{
    public int Id { get; set; }
    public int VenueId { get; set; }
    public DiningVenue? Venue { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    public string MealPeriod { get; set; } = "All Day"; // Breakfast, Brunch, Lunch, Afternoon Tea, Dinner, Late Night, All Day

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public List<MenuCategory> Categories { get; set; } = new();
}

/// <summary>
/// Logical section/category within a menu (e.g. Soups, Clay Oven Tandoor, Desserts).
/// Staff can create, rename, and reorder these dynamically.
/// </summary>
public class MenuCategory
{
    public int Id { get; set; }
    public int MenuId { get; set; }
    public DiningMenu? Menu { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public List<FoodItem> Items { get; set; } = new();
}

/// <summary>
/// Modifier group for customizable food items (e.g. "Bread Choice", "Egg Preparation", "Add Extra Cheese").
/// </summary>
public class MenuItemModifierGroup
{
    public int Id { get; set; }
    public int FoodItemId { get; set; }
    public FoodItem? FoodItem { get; set; }

    [Required]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    public int MinSelections { get; set; } = 0; // 0 = optional, 1 = required
    public int MaxSelections { get; set; } = 1; // 1 = radio, >1 = checkbox/multiple
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public List<MenuItemModifierOption> Options { get; set; } = new();
}

/// <summary>
/// Specific modifier option with price delta (e.g. "Butter Naan (+Rs. 40)", "Gluten-Free Toast (+Rs. 0)").
/// </summary>
public class MenuItemModifierOption
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public MenuItemModifierGroup? Group { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PriceDelta { get; set; } = 0m;

    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Read snapshot of an applied modifier for historical order integrity.
/// </summary>
public sealed record SelectedModifierSnapshot(
    int ModifierOptionId,
    string GroupTitle,
    string OptionName,
    decimal PriceDelta);
