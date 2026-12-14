using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Dining;

public interface IMenuManagementService
{
    // Venues (Property-scoped)
    Task<List<DiningVenue>> GetVenuesAsync(int propertyId = 1, bool includeInactive = false);
    Task<DiningVenue?> GetVenueByIdAsync(int venueId, int? propertyId = null);
    Task<DiningVenue?> GetVenueByCodeAsync(int propertyId, string code);
    Task<(string? Error, DiningVenue? Venue)> CreateVenueAsync(DiningVenue venue);
    Task<(string? Error, DiningVenue? Venue)> UpdateVenueAsync(DiningVenue venue, int? propertyId = null);
    Task<bool> ToggleVenueActiveAsync(int venueId, int? propertyId = null);

    // Venue Operating Schedules
    Task<(string? Error, VenueOperatingSchedule? Schedule)> SaveVenueScheduleAsync(VenueOperatingSchedule schedule, int? propertyId = null);
    Task<bool> DeleteVenueScheduleAsync(int scheduleId, int? propertyId = null);

    // Menus & Categories
    Task<List<DiningMenu>> GetMenusForVenueAsync(int venueId);
    Task<(string? Error, DiningMenu? Menu)> CreateMenuAsync(DiningMenu menu, int? propertyId = null);
    Task<(string? Error, DiningMenu? Menu)> UpdateMenuAsync(DiningMenu menu, int? propertyId = null);
    Task<bool> ToggleMenuActiveAsync(int menuId, int? propertyId = null);
    Task<(string? Error, MenuCategory? Category)> CreateCategoryAsync(MenuCategory category, int? propertyId = null);
    Task<(string? Error, MenuCategory? Category)> UpdateCategoryAsync(MenuCategory category, int? propertyId = null);
    Task<bool> ToggleCategoryActiveAsync(int categoryId, int? propertyId = null);
    Task<bool> ReorderCategoriesAsync(int menuId, int[] categoryIdsInOrder, int? propertyId = null);

    // Dishes / Catalog
    Task<List<FoodItem>> GetFoodItemsAsync(int? venueId = null, int? categoryId = null, bool includeArchived = false, bool includeSoldOut = true);
    Task<FoodItem?> GetFoodItemByIdAsync(int id);
    Task<(string? Error, FoodItem? Item)> CreateFoodItemAsync(FoodItem item, int? propertyId = null);
    Task<(string? Error, FoodItem? Item)> UpdateFoodItemAsync(FoodItem item, int? propertyId = null);
    Task<bool> QuickUpdatePriceAsync(int itemId, decimal newPrice);
    Task<bool> ToggleSoldOutAsync(int itemId, bool isSoldOut);
    Task<bool> ToggleAvailabilityAsync(int itemId, bool isAvailable);
    Task<bool> ArchiveFoodItemAsync(int itemId);
    Task<bool> RestoreFoodItemAsync(int itemId);

    // Modifiers & Server-Side Price Calculation
    Task<(string? Error, MenuItemModifierGroup? Group)> AddModifierGroupAsync(MenuItemModifierGroup group);
    Task<(string? Error, MenuItemModifierGroup? Group)> UpdateModifierGroupAsync(MenuItemModifierGroup group);
    Task<bool> DeleteModifierGroupAsync(int groupId);
    Task<(string? Error, MenuItemModifierOption? Option)> AddModifierOptionAsync(MenuItemModifierOption option);
    Task<(string? Error, MenuItemModifierOption? Option)> UpdateModifierOptionAsync(MenuItemModifierOption option);
    Task<bool> DeleteModifierOptionAsync(int optionId);
    Task<(string? Error, decimal UnitPrice, decimal LineAmount, SelectedModifierSnapshot[] Snapshots)> CalculateItemOrderPriceAsync(
        int foodItemId, int quantity, int[] selectedModifierOptionIds);
}

public class MenuManagementService : IMenuManagementService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<MenuManagementService>? _logger;

    public MenuManagementService(ApplicationDbContext db, ILogger<MenuManagementService>? logger = null)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<List<DiningVenue>> GetVenuesAsync(int propertyId = 1, bool includeInactive = false)
    {
        var query = _db.DiningVenues
            .Include(v => v.Schedules)
            .Include(v => v.Menus)
                .ThenInclude(m => m.Categories)
            .Where(v => v.PropertyId == propertyId);

        if (!includeInactive)
        {
            query = query.Where(v => v.IsActive);
        }

        return await query.OrderBy(v => v.SortOrder).ThenBy(v => v.Name).ToListAsync();
    }

    public async Task<DiningVenue?> GetVenueByIdAsync(int venueId, int? propertyId = null)
    {
        return await _db.DiningVenues
            .Include(v => v.Schedules)
            .Include(v => v.Menus)
                .ThenInclude(m => m.Categories)
            .FirstOrDefaultAsync(v => v.Id == venueId && (!propertyId.HasValue || v.PropertyId == propertyId.Value));
    }

    public async Task<DiningVenue?> GetVenueByCodeAsync(int propertyId, string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return await _db.DiningVenues
            .Include(v => v.Schedules)
            .Include(v => v.Menus)
            .FirstOrDefaultAsync(v => v.PropertyId == propertyId && v.Code.ToUpper() == normalized);
    }

    public async Task<(string? Error, DiningVenue? Venue)> CreateVenueAsync(DiningVenue venue)
    {
        venue.Name = venue.Name.Trim();
        venue.Code = venue.Code.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(venue.Name)) return ("Venue name is required.", null);
        if (string.IsNullOrWhiteSpace(venue.Code)) return ("Venue code is required.", null);

        // Check property-scoped uniqueness
        var existing = await _db.DiningVenues
            .AnyAsync(v => v.PropertyId == venue.PropertyId && v.Code.ToUpper() == venue.Code);

        if (existing)
        {
            return ($"Venue code '{venue.Code}' already exists for property #{venue.PropertyId}.", null);
        }

        venue.CreatedAt = DateTime.UtcNow;
        _db.DiningVenues.Add(venue);
        await _db.SaveChangesAsync();

        return (null, venue);
    }

    public async Task<(string? Error, DiningVenue? Venue)> UpdateVenueAsync(DiningVenue venue, int? propertyId = null)
    {
        var existing = await _db.DiningVenues.FindAsync(venue.Id);
        if (existing == null) return ("Venue not found.", null);
        if (propertyId.HasValue && existing.PropertyId != propertyId.Value) return ("Venue not found.", null);
        if (venue.PropertyId != existing.PropertyId) return ("Venue property cannot be changed.", null);

        var codeNormalized = venue.Code.Trim().ToUpperInvariant();
        if (existing.Code != codeNormalized)
        {
            var codeConflict = await _db.DiningVenues
                .AnyAsync(v => v.Id != venue.Id && v.PropertyId == existing.PropertyId && v.Code.ToUpper() == codeNormalized);
            if (codeConflict) return ($"Venue code '{codeNormalized}' already exists for this property.", null);
        }

        existing.Name = venue.Name.Trim();
        existing.Code = codeNormalized;
        existing.VenueType = venue.VenueType;
        existing.Cuisine = venue.Cuisine?.Trim() ?? "Multi-Cuisine";
        existing.Description = venue.Description?.Trim() ?? string.Empty;
        existing.OpeningHoursDisplay = venue.OpeningHoursDisplay?.Trim() ?? "06:00 - 23:00";
        existing.DressCode = venue.DressCode?.Trim() ?? "Smart Casual";
        existing.Extension = venue.Extension?.Trim() ?? string.Empty;
        existing.ImagePath = venue.ImagePath;
        existing.IsActive = venue.IsActive;
        existing.SortOrder = venue.SortOrder;

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    public async Task<bool> ToggleVenueActiveAsync(int venueId, int? propertyId = null)
    {
        var venue = await _db.DiningVenues.FindAsync(venueId);
        if (venue == null || (propertyId.HasValue && venue.PropertyId != propertyId.Value)) return false;
        venue.IsActive = !venue.IsActive;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(string? Error, VenueOperatingSchedule? Schedule)> SaveVenueScheduleAsync(VenueOperatingSchedule schedule, int? propertyId = null)
    {
        var venue = await _db.DiningVenues.FindAsync(schedule.VenueId);
        if (venue == null) return ("Dining venue not found.", null);
        if (propertyId.HasValue && venue.PropertyId != propertyId.Value) return ("Dining venue not found.", null);

        if (schedule.Id == 0)
        {
            _db.VenueOperatingSchedules.Add(schedule);
        }
        else
        {
            var existing = await _db.VenueOperatingSchedules.FindAsync(schedule.Id);
            if (existing == null) return ("Schedule record not found.", null);
            if (existing.VenueId != schedule.VenueId) return ("Schedule venue cannot be changed.", null);
            existing.DayOfWeek = schedule.DayOfWeek;
            existing.OpeningTime = schedule.OpeningTime;
            existing.ClosingTime = schedule.ClosingTime;
            existing.LastOrderTime = schedule.LastOrderTime;
            existing.Is24Hours = schedule.Is24Hours;
            existing.IsClosed = schedule.IsClosed;
            existing.TemporaryClosureReason = schedule.TemporaryClosureReason?.Trim() ?? string.Empty;
        }

        await _db.SaveChangesAsync();
        return (null, schedule);
    }

    public async Task<bool> DeleteVenueScheduleAsync(int scheduleId, int? propertyId = null)
    {
        var schedule = await _db.VenueOperatingSchedules.Include(s => s.Venue).FirstOrDefaultAsync(s => s.Id == scheduleId);
        if (schedule == null) return false;
        if (propertyId.HasValue && schedule.Venue?.PropertyId != propertyId.Value) return false;
        _db.VenueOperatingSchedules.Remove(schedule);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<List<DiningMenu>> GetMenusForVenueAsync(int venueId)
    {
        return await _db.DiningMenus
            .Include(m => m.Categories.OrderBy(c => c.SortOrder))
                .ThenInclude(c => c.Items.Where(i => !i.IsArchived).OrderBy(i => i.SortOrder))
            .Where(m => m.VenueId == venueId)
            .OrderBy(m => m.SortOrder)
            .ToListAsync();
    }

    public async Task<(string? Error, DiningMenu? Menu)> CreateMenuAsync(DiningMenu menu, int? propertyId = null)
    {
        if (string.IsNullOrWhiteSpace(menu.Name)) return ("Menu name is required.", null);

        var venue = await _db.DiningVenues.FindAsync(menu.VenueId);
        if (venue == null) return ("Target dining venue not found.", null);
        if (propertyId.HasValue && venue.PropertyId != propertyId.Value) return ("Target dining venue not found.", null);

        menu.Name = menu.Name.Trim();
        _db.DiningMenus.Add(menu);
        await _db.SaveChangesAsync();
        return (null, menu);
    }

    public async Task<(string? Error, DiningMenu? Menu)> UpdateMenuAsync(DiningMenu menu, int? propertyId = null)
    {
        var existing = await _db.DiningMenus.Include(m => m.Venue).FirstOrDefaultAsync(m => m.Id == menu.Id);
        if (existing == null) return ("Menu not found.", null);
        if (propertyId.HasValue && existing.Venue?.PropertyId != propertyId.Value) return ("Menu not found.", null);
        if (menu.VenueId != existing.VenueId) return ("Menu venue cannot be changed.", null);

        if (string.IsNullOrWhiteSpace(menu.Name)) return ("Menu name is required.", null);

        existing.Name = menu.Name.Trim();
        existing.MealPeriod = menu.MealPeriod?.Trim() ?? "All Day";
        existing.IsActive = menu.IsActive;
        existing.SortOrder = menu.SortOrder;

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    public async Task<bool> ToggleMenuActiveAsync(int menuId, int? propertyId = null)
    {
        var menu = await _db.DiningMenus.Include(m => m.Venue).FirstOrDefaultAsync(m => m.Id == menuId);
        if (menu == null || (propertyId.HasValue && menu.Venue?.PropertyId != propertyId.Value)) return false;
        menu.IsActive = !menu.IsActive;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(string? Error, MenuCategory? Category)> CreateCategoryAsync(MenuCategory category, int? propertyId = null)
    {
        if (string.IsNullOrWhiteSpace(category.Name)) return ("Category name is required.", null);

        var menu = await _db.DiningMenus.Include(m => m.Venue).FirstOrDefaultAsync(m => m.Id == category.MenuId);
        if (menu == null) return ("Parent menu not found.", null);
        if (propertyId.HasValue && menu.Venue?.PropertyId != propertyId.Value) return ("Parent menu not found.", null);

        category.Name = category.Name.Trim();
        _db.MenuCategories.Add(category);
        await _db.SaveChangesAsync();
        return (null, category);
    }

    public async Task<(string? Error, MenuCategory? Category)> UpdateCategoryAsync(MenuCategory category, int? propertyId = null)
    {
        var existing = await _db.MenuCategories.Include(c => c.Menu)!.ThenInclude(m => m!.Venue).FirstOrDefaultAsync(c => c.Id == category.Id);
        if (existing == null) return ("Category not found.", null);
        if (propertyId.HasValue && existing.Menu?.Venue?.PropertyId != propertyId.Value) return ("Category not found.", null);
        if (category.MenuId != existing.MenuId) return ("Category menu cannot be changed.", null);

        if (string.IsNullOrWhiteSpace(category.Name)) return ("Category name is required.", null);

        existing.Name = category.Name.Trim();
        existing.Description = category.Description?.Trim() ?? string.Empty;
        existing.SortOrder = category.SortOrder;
        existing.IsActive = category.IsActive;

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    public async Task<bool> ToggleCategoryActiveAsync(int categoryId, int? propertyId = null)
    {
        var cat = await _db.MenuCategories.Include(c => c.Menu)!.ThenInclude(m => m!.Venue).FirstOrDefaultAsync(c => c.Id == categoryId);
        if (cat == null || (propertyId.HasValue && cat.Menu?.Venue?.PropertyId != propertyId.Value)) return false;
        cat.IsActive = !cat.IsActive;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ReorderCategoriesAsync(int menuId, int[] categoryIdsInOrder, int? propertyId = null)
    {
        var menuAllowed = await _db.DiningMenus.AnyAsync(m => m.Id == menuId && (!propertyId.HasValue || (m.Venue != null && m.Venue.PropertyId == propertyId.Value)));
        if (!menuAllowed) return false;

        var categories = await _db.MenuCategories
            .Where(c => c.MenuId == menuId && categoryIdsInOrder.Contains(c.Id))
            .ToListAsync();

        for (int i = 0; i < categoryIdsInOrder.Length; i++)
        {
            var cat = categories.FirstOrDefault(c => c.Id == categoryIdsInOrder[i]);
            if (cat != null)
            {
                cat.SortOrder = i;
            }
        }

        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<List<FoodItem>> GetFoodItemsAsync(
        int? venueId = null, 
        int? categoryId = null, 
        bool includeArchived = false, 
        bool includeSoldOut = true)
    {
        var query = _db.FoodItems
            .Include(i => i.ModifierGroups.Where(g => g.IsActive))
                .ThenInclude(g => g.Options.Where(o => o.IsActive))
            .AsQueryable();

        if (venueId.HasValue) query = query.Where(i => i.VenueId == venueId.Value);
        if (categoryId.HasValue) query = query.Where(i => i.CategoryId == categoryId.Value);
        if (!includeArchived) query = query.Where(i => !i.IsArchived);
        if (!includeSoldOut) query = query.Where(i => !i.IsSoldOut);

        return await query
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Name)
            .ToListAsync();
    }

    public async Task<FoodItem?> GetFoodItemByIdAsync(int id)
    {
        return await _db.FoodItems
            .Include(i => i.ModifierGroups.Where(g => g.IsActive))
                .ThenInclude(g => g.Options.Where(o => o.IsActive))
            .Include(i => i.Venue)
            .Include(i => i.MenuCategory)
            .FirstOrDefaultAsync(i => i.Id == id);
    }

    public async Task<(string? Error, FoodItem? Item)> CreateFoodItemAsync(FoodItem item, int? propertyId = null)
    {
        item.Name = item.Name.Trim();
        if (string.IsNullOrWhiteSpace(item.Name)) return ("Dish name is required.", null);
        if (item.Price < 0) return ("Price cannot be negative.", null);
        var scopeError = await ValidateFoodItemScopeAsync(item, propertyId);
        if (!string.IsNullOrWhiteSpace(scopeError)) return (scopeError, null);

        // Synchronize legacy IsVegetarian with BaseFoodType
        item.IsVegetarian = item.BaseFoodType == BaseFoodType.Vegetarian;
        item.CreatedAt = DateTime.UtcNow;

        _db.FoodItems.Add(item);
        await _db.SaveChangesAsync();
        return (null, item);
    }

    public async Task<(string? Error, FoodItem? Item)> UpdateFoodItemAsync(FoodItem item, int? propertyId = null)
    {
        var existing = await LoadFoodItemForPropertyAsync(item.Id, propertyId);
        if (existing == null) return ("Food item not found.", null);
        var scopeError = await ValidateFoodItemScopeAsync(item, propertyId);
        if (!string.IsNullOrWhiteSpace(scopeError)) return (scopeError, null);

        existing.Name = item.Name.Trim();
        existing.Description = item.Description?.Trim() ?? string.Empty;
        existing.Price = item.Price;
        existing.Category = string.IsNullOrWhiteSpace(item.Category) ? existing.Category : item.Category.Trim();
        existing.MealPeriod = string.IsNullOrWhiteSpace(item.MealPeriod) ? existing.MealPeriod : item.MealPeriod.Trim();
        existing.VenueId = item.VenueId ?? existing.VenueId;
        existing.MenuId = item.MenuId ?? existing.MenuId;
        existing.CategoryId = item.CategoryId ?? existing.CategoryId;

        existing.BaseFoodType = item.BaseFoodType;
        existing.IsVegetarian = item.BaseFoodType == BaseFoodType.Vegetarian;
        existing.DietaryFlags = item.DietaryFlags;
        existing.AllergenFlags = item.AllergenFlags;
        existing.SpiceLevel = item.SpiceLevel;

        existing.IsAvailable = item.IsAvailable;
        existing.IsSoldOut = item.IsSoldOut;
        existing.IsChefSignature = item.IsChefSignature;
        existing.IsRoomServiceEligible = item.IsRoomServiceEligible;
        existing.IsTakeawayEligible = item.IsTakeawayEligible;
        existing.IsBanquetEligible = item.IsBanquetEligible;
        existing.IsDineInEligible = item.IsDineInEligible;

        existing.KitchenStation = string.IsNullOrWhiteSpace(item.KitchenStation) ? "Main Kitchen" : item.KitchenStation.Trim();
        existing.ServingSize = item.ServingSize?.Trim() ?? string.Empty;
        existing.PrepMinutes = item.PrepMinutes;
        existing.SortOrder = item.SortOrder;

        if (!string.IsNullOrWhiteSpace(item.ImagePath))
        {
            existing.ImagePath = item.ImagePath;
        }

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    private async Task<FoodItem?> LoadFoodItemForPropertyAsync(int itemId, int? propertyId)
    {
        if (!propertyId.HasValue)
            return await _db.FoodItems.FindAsync(itemId);

        return await _db.FoodItems.FirstOrDefaultAsync(i =>
            i.Id == itemId &&
            ((i.VenueId.HasValue && _db.DiningVenues.Any(v => v.Id == i.VenueId.Value && v.PropertyId == propertyId.Value)) ||
             (i.MenuId.HasValue && _db.DiningMenus.Any(m => m.Id == i.MenuId.Value && m.Venue != null && m.Venue.PropertyId == propertyId.Value)) ||
             (i.CategoryId.HasValue && _db.MenuCategories.Any(c => c.Id == i.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == propertyId.Value)) ||
             (!i.VenueId.HasValue && !i.MenuId.HasValue && !i.CategoryId.HasValue && propertyId.Value == 1)));
    }

    private async Task<string?> ValidateFoodItemScopeAsync(FoodItem item, int? propertyId)
    {
        if (!propertyId.HasValue)
            return null;

        if (item.VenueId.HasValue)
        {
            var venueAllowed = await _db.DiningVenues.AnyAsync(v => v.Id == item.VenueId.Value && v.PropertyId == propertyId.Value);
            if (!venueAllowed) return "Selected dining venue is not available for this property.";
        }

        if (item.MenuId.HasValue)
        {
            var menuAllowed = await _db.DiningMenus.AnyAsync(m => m.Id == item.MenuId.Value && m.Venue != null && m.Venue.PropertyId == propertyId.Value);
            if (!menuAllowed) return "Selected dining menu is not available for this property.";
        }

        if (item.CategoryId.HasValue)
        {
            var categoryAllowed = await _db.MenuCategories.AnyAsync(c => c.Id == item.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == propertyId.Value);
            if (!categoryAllowed) return "Selected menu category is not available for this property.";
        }

        return null;
    }

    public async Task<bool> QuickUpdatePriceAsync(int itemId, decimal newPrice)
    {
        if (newPrice < 0) return false;
        var item = await _db.FoodItems.FindAsync(itemId);
        if (item == null) return false;

        item.Price = newPrice;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ToggleSoldOutAsync(int itemId, bool isSoldOut)
    {
        var item = await _db.FoodItems.FindAsync(itemId);
        if (item == null) return false;

        item.IsSoldOut = isSoldOut;
        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Menu] Item #{ItemId} ({Name}) 86/SoldOut set to {State}.", item.Id, item.Name, isSoldOut);
        return true;
    }

    public async Task<bool> ToggleAvailabilityAsync(int itemId, bool isAvailable)
    {
        var item = await _db.FoodItems.FindAsync(itemId);
        if (item == null) return false;

        item.IsAvailable = isAvailable;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ArchiveFoodItemAsync(int itemId)
    {
        var item = await _db.FoodItems.FindAsync(itemId);
        if (item == null) return false;

        item.IsArchived = true;
        item.IsAvailable = false; // Archived items cannot be published
        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Menu] Item #{ItemId} ({Name}) archived.", item.Id, item.Name);
        return true;
    }

    public async Task<bool> RestoreFoodItemAsync(int itemId)
    {
        var item = await _db.FoodItems.FindAsync(itemId);
        if (item == null) return false;

        item.IsArchived = false;
        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Menu] Item #{ItemId} ({Name}) restored.", item.Id, item.Name);
        return true;
    }

    public async Task<(string? Error, MenuItemModifierGroup? Group)> AddModifierGroupAsync(MenuItemModifierGroup group)
    {
        if (string.IsNullOrWhiteSpace(group.Title)) return ("Modifier group title is required.", null);
        if (group.MinSelections < 0) return ("Min selections cannot be negative.", null);
        if (group.MaxSelections < group.MinSelections) return ("Max selections cannot be less than min selections.", null);

        var item = await _db.FoodItems.FindAsync(group.FoodItemId);
        if (item == null) return ("Target food item not found.", null);

        group.Title = group.Title.Trim();
        _db.MenuItemModifierGroups.Add(group);
        await _db.SaveChangesAsync();
        return (null, group);
    }

    public async Task<(string? Error, MenuItemModifierOption? Option)> AddModifierOptionAsync(MenuItemModifierOption option)
    {
        if (string.IsNullOrWhiteSpace(option.Name)) return ("Modifier option name is required.", null);
        if (option.PriceDelta < 0) return ("Modifier price delta cannot be negative.", null);

        var group = await _db.MenuItemModifierGroups.FindAsync(option.GroupId);
        if (group == null) return ("Parent modifier group not found.", null);

        option.Name = option.Name.Trim();
        _db.MenuItemModifierOptions.Add(option);
        await _db.SaveChangesAsync();
        return (null, option);
    }

    public async Task<(string? Error, MenuItemModifierGroup? Group)> UpdateModifierGroupAsync(MenuItemModifierGroup group)
    {
        var existing = await _db.MenuItemModifierGroups.FindAsync(group.Id);
        if (existing == null) return ("Modifier group not found.", null);

        if (string.IsNullOrWhiteSpace(group.Title)) return ("Modifier group title is required.", null);
        if (group.MinSelections < 0) return ("Min selections cannot be negative.", null);
        if (group.MaxSelections < group.MinSelections) return ("Max selections cannot be less than min selections.", null);

        existing.Title = group.Title.Trim();
        existing.MinSelections = group.MinSelections;
        existing.MaxSelections = group.MaxSelections;
        existing.IsActive = group.IsActive;
        existing.SortOrder = group.SortOrder;

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    public async Task<bool> DeleteModifierGroupAsync(int groupId)
    {
        var group = await _db.MenuItemModifierGroups.FindAsync(groupId);
        if (group == null) return false;
        _db.MenuItemModifierGroups.Remove(group);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(string? Error, MenuItemModifierOption? Option)> UpdateModifierOptionAsync(MenuItemModifierOption option)
    {
        var existing = await _db.MenuItemModifierOptions.FindAsync(option.Id);
        if (existing == null) return ("Modifier option not found.", null);

        if (string.IsNullOrWhiteSpace(option.Name)) return ("Modifier option name is required.", null);
        if (option.PriceDelta < 0) return ("Modifier price delta cannot be negative.", null);

        existing.Name = option.Name.Trim();
        existing.PriceDelta = option.PriceDelta;
        existing.IsDefault = option.IsDefault;
        existing.IsActive = option.IsActive;
        existing.SortOrder = option.SortOrder;

        await _db.SaveChangesAsync();
        return (null, existing);
    }

    public async Task<bool> DeleteModifierOptionAsync(int optionId)
    {
        var option = await _db.MenuItemModifierOptions.FindAsync(optionId);
        if (option == null) return false;
        _db.MenuItemModifierOptions.Remove(option);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(string? Error, decimal UnitPrice, decimal LineAmount, SelectedModifierSnapshot[] Snapshots)> CalculateItemOrderPriceAsync(
        int foodItemId, int quantity, int[] selectedModifierOptionIds)
    {
        if (quantity <= 0) return ("Quantity must be greater than zero.", 0, 0, Array.Empty<SelectedModifierSnapshot>());

        var item = await _db.FoodItems
            .Include(i => i.ModifierGroups.Where(g => g.IsActive))
                .ThenInclude(g => g.Options.Where(o => o.IsActive))
            .FirstOrDefaultAsync(i => i.Id == foodItemId);

        if (item == null) return ($"Food item #{foodItemId} not found.", 0, 0, Array.Empty<SelectedModifierSnapshot>());
        if (item.IsArchived) return ($"Item '{item.Name}' is archived and no longer available.", 0, 0, Array.Empty<SelectedModifierSnapshot>());
        if (!item.IsAvailable) return ($"Item '{item.Name}' is currently unpublished.", 0, 0, Array.Empty<SelectedModifierSnapshot>());
        if (item.IsSoldOut) return ($"Item '{item.Name}' is currently sold out (86'd).", 0, 0, Array.Empty<SelectedModifierSnapshot>());

        var selectedIds = (selectedModifierOptionIds ?? Array.Empty<int>()).Distinct().ToList();
        var selectedSnapshots = new List<SelectedModifierSnapshot>();
        decimal modifierSum = 0m;

        foreach (var group in item.ModifierGroups)
        {
            var optionsChosenInGroup = group.Options.Where(o => selectedIds.Contains(o.Id)).ToList();

            if (optionsChosenInGroup.Count < group.MinSelections)
            {
                return ($"Please select at least {group.MinSelections} option(s) for '{group.Title}'.", 0, 0, Array.Empty<SelectedModifierSnapshot>());
            }

            if (optionsChosenInGroup.Count > group.MaxSelections)
            {
                return ($"You may select at most {group.MaxSelections} option(s) for '{group.Title}'.", 0, 0, Array.Empty<SelectedModifierSnapshot>());
            }

            foreach (var opt in optionsChosenInGroup)
            {
                modifierSum += opt.PriceDelta;
                selectedSnapshots.Add(new SelectedModifierSnapshot(
                    opt.Id,
                    group.Title,
                    opt.Name,
                    opt.PriceDelta
                ));
            }
        }

        var unitPrice = item.Price + modifierSum;
        var lineAmount = decimal.Round(unitPrice * quantity, 2, MidpointRounding.AwayFromZero);

        return (null, unitPrice, lineAmount, selectedSnapshots.ToArray());
    }
}
