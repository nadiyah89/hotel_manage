using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;

namespace Dotnetdashboard.Application.Dining;

public class FoodMenuWorkspaceViewModel
{
    public int PropertyId { get; set; } = 1;
    public List<DiningVenueViewModel> Venues { get; set; } = new();
    public int? SelectedVenueId { get; set; }
    public DiningVenue? SelectedVenue { get; set; }

    public List<DiningMenu> Menus { get; set; } = new();
    public int? SelectedMenuId { get; set; }
    public DiningMenu? SelectedMenu { get; set; }

    public List<MenuCategoryViewModel> Categories { get; set; } = new();

    // Summary counts
    public int TotalDishes { get; set; }
    public int ActiveVenuesCount { get; set; }
    public int ActiveMenusCount { get; set; }
    public int VegCount { get; set; }
    public int NonVegCount { get; set; }
    public int EggCount { get; set; }
    public int SoldOutCount { get; set; }
    public int ArchivedCount { get; set; }
    public int ActiveDishesCount { get; set; }
    public int RealDishPhotographsCount { get; set; }
    public int PropertyOwnedPhotographsCount { get; set; }
    public int FallbackImagesCount { get; set; }
    public int MissingPhotographsCount { get; set; }
    public int VenuesWithCoverImageCount { get; set; }
    public int VenuesMissingCoverImageCount { get; set; }
    public string? SelectedVenueGuestMenuUrl { get; set; }
    public string? SelectedVenueQrUrl { get; set; }
    public List<DiningTableQrActionViewModel> SelectedVenueTables { get; set; } = new();

    // Filter and display state
    public string? SearchQuery { get; set; }
    public string? CategoryFilter { get; set; }
    public string? TypeFilter { get; set; }
    public string? DietaryFilter { get; set; }
    public string? StatusFilter { get; set; }
    public string? SectionFilter { get; set; }
    public string? MealPeriodFilter { get; set; }
    public string? CuisineFilter { get; set; }
    public string? CourseFilter { get; set; }
    public string? BeverageTypeFilter { get; set; }
    public string? AvailabilityFilter { get; set; }
    public int ResultCount { get; set; }
    public string ViewMode { get; set; } = "cards"; // "cards" or "table"

    // Operational permissions for the current user
    public bool CanManageVenues { get; set; }
    public bool CanManageMenus { get; set; }
    public bool CanEditItems { get; set; }
    public bool CanEditPrices { get; set; }
    public bool CanToggle86 { get; set; }
}

public class DiningTableQrActionViewModel
{
    public int TableId { get; set; }
    public string TableCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int QrKeyVersion { get; set; }
    public string AccessUrl { get; set; } = string.Empty;
}

public class DiningVenueViewModel
{
    public DiningVenue Venue { get; set; } = default!;
    public List<VenueOperatingSchedule> Schedules { get; set; } = new();
    public int MenusCount { get; set; }
    public int DishesCount { get; set; }
}

public class MenuCategoryViewModel
{
    public MenuCategory Category { get; set; } = default!;
    public List<FoodItem> Dishes { get; set; } = new();
}

public class FoodItemUpsertViewModel
{
    public int Id { get; set; }

    public int? VenueId { get; set; }
    public int? MenuId { get; set; }
    public int? CategoryId { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Cuisine { get; set; } = string.Empty;

    [Range(0, 1000000, ErrorMessage = "Price must be non-negative.")]
    public decimal Price { get; set; }

    [MaxLength(50)]
    public string ServingSize { get; set; } = string.Empty;

    [Range(1, 240)]
    public int PrepMinutes { get; set; } = 20;

    [MaxLength(100)]
    public string KitchenStation { get; set; } = "Main Kitchen";

    public string ImagePath { get; set; } = string.Empty;
    public IFormFile? ImageFile { get; set; }
    public bool RemoveImage { get; set; }

    public BaseFoodType BaseFoodType { get; set; } = BaseFoodType.Vegetarian;
    public DietaryFlags DietaryFlags { get; set; } = DietaryFlags.None;
    public AllergenFlags AllergenFlags { get; set; } = AllergenFlags.None;
    public SpiceLevel SpiceLevel { get; set; } = SpiceLevel.None;

    public bool IsSoldOut { get; set; }
    public bool IsArchived { get; set; }
    public bool IsAvailable { get; set; } = true;
    public bool IsFeatured { get; set; }

    public bool IsRoomServiceEligible { get; set; } = true;
    public bool IsDineInEligible { get; set; } = true;
    public bool IsTakeawayEligible { get; set; }
    public bool IsBanquetEligible { get; set; }

    public List<MenuItemModifierGroupUpsertDto> ModifierGroups { get; set; } = new();
}

public class MenuItemModifierGroupUpsertDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int MinSelections { get; set; }
    public int MaxSelections { get; set; } = 1;
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
    public List<MenuItemModifierOptionUpsertDto> Options { get; set; } = new();
}

public class MenuItemModifierOptionUpsertDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal PriceDelta { get; set; }
    public bool IsDefault { get; set; }
    public bool IsAvailable { get; set; } = true;
    public int SortOrder { get; set; }
}

public class VenueUpsertDto
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(20)]
    public string Code { get; set; } = string.Empty;

    public DiningVenueType VenueType { get; set; } = DiningVenueType.AllDayDining;

    [MaxLength(100)]
    public string Cuisine { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(100)]
    public string OpeningHoursDisplay { get; set; } = string.Empty;

    [MaxLength(100)]
    public string DressCode { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Extension { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? ImagePath { get; set; }

    public IFormFile? ImageFile { get; set; }
    public bool RemoveImage { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
}

public class VenueScheduleUpsertDto
{
    public int Id { get; set; }
    public int VenueId { get; set; }
    public DayOfWeek? DayOfWeek { get; set; }
    public TimeSpan OpeningTime { get; set; } = TimeSpan.FromHours(7);
    public TimeSpan ClosingTime { get; set; } = TimeSpan.FromHours(23);
    public TimeSpan LastOrderTime { get; set; } = TimeSpan.FromHours(22.5);
    public bool Is24Hours { get; set; }
    public bool IsClosed { get; set; }
    public string TemporaryClosureReason { get; set; } = string.Empty;
}

public class MenuUpsertDto
{
    public int Id { get; set; }
    public int VenueId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    public string MealPeriod { get; set; } = "All Day";

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
}

public class CategoryUpsertDto
{
    public int Id { get; set; }
    public int MenuId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(250)]
    public string Description { get; set; } = string.Empty;

    public int SortOrder { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}
