using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models.Room;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
[HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.CurrentProperty)]
public class RoomCategoriesController(
    ApplicationDbContext context,
    IWebHostEnvironment env,
    ILogger<RoomCategoriesController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    private readonly ILogger<RoomCategoriesController> _logger = logger;

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext != null)
        {
            var current = await tenantContext.GetCurrentAsync();
            if (current != null && current.PropertyId > 0) return current.PropertyId;
        }
        throw new HotelScopeUnavailableException();
    }

    private async Task<bool> CanAccessPropertyAsync(int propertyId)
    {
        if (tenantContext == null) return false;
        return await tenantContext.CanAccessPropertyAsync(propertyId);
    }

    public async Task<IActionResult> Index()
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var categories = await context.RoomCategories
            .Where(c => c.PropertyId == propertyId)
            .Include(c => c.Rooms.Where(r => r.Status != 3))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.UpgradeRank)
            .ToListAsync();

        return View(categories);
    }

    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> Details(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .Include(c => c.Rooms.Where(r => r.Status != 3))
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        return View(category);
    }

    [HotelScopedEndpoint(HotelPermissions.RoomsRead, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> Rooms(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .Include(c => c.Rooms.Where(r => r.Status != 3))
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        // Load operational states for rooms
        var roomIds = category.Rooms.Select(r => r.ID).ToList();
        var operations = await context.RoomOperations
            .Where(o => roomIds.Contains(o.RoomId))
            .ToDictionaryAsync(o => o.RoomId);

        ViewBag.Operations = operations;
        return View(category);
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> Create()
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var model = new RoomCategory
        {
            PropertyId = propertyId,
            BasePrice = 45000m,
            AreaSqFt = 500,
            AreaSqM = 46,
            StandardOccupancy = 2,
            MaxAdults = 3,
            MaxChildren = 2,
            ViewType = "Palace Gardens",
            BedType = "King Bed",
            SmokingPolicy = "Non-Smoking",
            UpgradeRank = 1,
            IsActive = true
        };
        return View(model);
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> Create(RoomCategory model, IFormFile? HeroImageFile)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        ModelState.Remove(nameof(model.HeroImage));
        ModelState.Remove(nameof(model.BedroomImage));
        ModelState.Remove(nameof(model.BathroomImage));
        ModelState.Remove(nameof(model.ViewImage));
        ModelState.Remove(nameof(model.LivingImage));
        ModelState.Remove(nameof(model.FloorPlanImage));
        ModelState.Remove(nameof(model.Rooms));
        ModelState.Remove(nameof(model.AccessibilityNotes));
        ModelState.Remove(nameof(model.Description));

        if (context.RoomCategories.Any(c => c.PropertyId == propertyId && c.ShortCode.ToUpper() == model.ShortCode.ToUpper()))
        {
            ModelState.AddModelError("ShortCode", $"A category with code '{model.ShortCode}' already exists for this property.");
        }

        if (!ModelState.IsValid) return View(model);

        model.PropertyId = propertyId;
        model.ShortCode = model.ShortCode.ToUpperInvariant().Trim();
        model.CategoryName = model.CategoryName.Trim();
        model.Description ??= string.Empty;
        model.BedType ??= "King Bed";
        model.ViewType ??= "Courtyard";
        model.SmokingPolicy ??= "Non-Smoking";
        model.AccessibilityNotes ??= string.Empty;
        model.HeroImage ??= string.Empty;
        model.BedroomImage ??= string.Empty;
        model.BathroomImage ??= string.Empty;
        model.ViewImage ??= string.Empty;
        model.LivingImage ??= string.Empty;
        model.FloorPlanImage ??= string.Empty;
        model.CreatedAt = DateTime.UtcNow;
        model.UpdatedAt = DateTime.UtcNow;

        if (HeroImageFile != null && HeroImageFile.Length > 0)
        {
            var savedPath = await SaveImageFileAsync(HeroImageFile, model.ShortCode, "hero");
            if (!string.IsNullOrEmpty(savedPath))
            {
                model.HeroImage = savedPath;
            }
        }

        context.RoomCategories.Add(model);
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room Category '{model.CategoryName}' created successfully.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> Edit(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        return View(category);
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> Edit(int id, RoomCategory model, IFormFile? HeroImageFile)
    {
        if (id != model.Id) return BadRequest();
        var propertyId = await GetCurrentPropertyIdAsync();

        var existing = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (existing == null) return NotFound();

        ModelState.Remove(nameof(model.HeroImage));
        ModelState.Remove(nameof(model.BedroomImage));
        ModelState.Remove(nameof(model.BathroomImage));
        ModelState.Remove(nameof(model.ViewImage));
        ModelState.Remove(nameof(model.LivingImage));
        ModelState.Remove(nameof(model.FloorPlanImage));
        ModelState.Remove(nameof(model.Rooms));
        ModelState.Remove(nameof(model.AccessibilityNotes));
        ModelState.Remove(nameof(model.Description));

        if (context.RoomCategories.Any(c => c.PropertyId == propertyId && c.ShortCode.ToUpper() == model.ShortCode.ToUpper() && c.Id != id))
        {
            ModelState.AddModelError("ShortCode", $"Another category with code '{model.ShortCode}' already exists for this property.");
        }

        if (!ModelState.IsValid) return View(model);

        existing.CategoryName = model.CategoryName.Trim();
        existing.ShortCode = model.ShortCode.ToUpperInvariant().Trim();
        existing.Description = model.Description ?? string.Empty;
        existing.BedType = model.BedType ?? "King Bed";
        existing.BasePrice = model.BasePrice;
        existing.StandardOccupancy = model.StandardOccupancy;
        existing.MaxAdults = model.MaxAdults;
        existing.MaxChildren = model.MaxChildren;
        existing.AreaSqFt = model.AreaSqFt;
        existing.AreaSqM = model.AreaSqM;
        existing.ViewType = model.ViewType ?? "Courtyard";
        existing.SmokingPolicy = model.SmokingPolicy ?? "Non-Smoking";
        existing.AccessibilityNotes = model.AccessibilityNotes ?? string.Empty;
        existing.ClubEligible = model.ClubEligible;
        existing.UpgradeRank = model.UpgradeRank;
        existing.SortOrder = model.SortOrder;
        existing.IsActive = model.IsActive;
        existing.UpdatedAt = DateTime.UtcNow;

        if (HeroImageFile != null && HeroImageFile.Length > 0)
        {
            var savedPath = await SaveImageFileAsync(HeroImageFile, existing.ShortCode, "hero");
            if (!string.IsNullOrEmpty(savedPath))
            {
                existing.HeroImage = savedPath;
            }
        }

        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room Category '{existing.CategoryName}' updated successfully.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> UploadMedia(int id, string slot, IFormFile? file)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Please select an image to upload.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = new[] { ".jpg", ".jpeg", ".png", ".webp" };
        if (!allowed.Contains(ext))
        {
            TempData["ErrorMessage"] = "Only JPG, PNG, or WEBP images are permitted.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (file.Length > 5 * 1024 * 1024)
        {
            TempData["ErrorMessage"] = "Image file must be under 5MB.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var relativePath = await SaveImageFileAsync(file, category.ShortCode, slot);
        if (string.IsNullOrEmpty(relativePath))
        {
            TempData["ErrorMessage"] = "Failed to save the image.";
            return RedirectToAction(nameof(Details), new { id });
        }

        SetSlotImage(category, slot, relativePath);
        category.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Category photo ({slot}) updated successfully.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> UploadMultipleMedia(int id, List<IFormFile>? files)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        if (files == null || files.Count == 0)
        {
            TempData["ErrorMessage"] = "No images were selected for batch upload.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var slots = new[] { "hero", "bedroom", "bathroom", "view", "living", "floorplan" };
        int savedCount = 0;

        foreach (var file in files)
        {
            if (file.Length == 0) continue;
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!new[] { ".jpg", ".jpeg", ".png", ".webp" }.Contains(ext)) continue;

            // Find first empty slot, or replace in order
            string? targetSlot = slots.FirstOrDefault(s => string.IsNullOrWhiteSpace(GetSlotImage(category, s)));
            targetSlot ??= slots[savedCount % slots.Length];

            var path = await SaveImageFileAsync(file, category.ShortCode, targetSlot);
            if (!string.IsNullOrEmpty(path))
            {
                SetSlotImage(category, targetSlot, path);
                savedCount++;
            }
        }

        category.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Successfully uploaded {savedCount} image(s) to the category gallery.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> SetHeroImage(int id, string slot)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        var sourceImage = GetSlotImage(category, slot);
        if (string.IsNullOrWhiteSpace(sourceImage))
        {
            TempData["ErrorMessage"] = $"No image present in slot '{slot}'.";
            return RedirectToAction(nameof(Details), new { id });
        }

        category.HeroImage = sourceImage;
        category.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Hero Image updated to use {slot} photograph.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> RemoveMedia(int id, string slot)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        SetSlotImage(category, slot, string.Empty);
        category.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Removed {slot} photograph from gallery.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "categoryId", RequireCurrentProperty = true)]
    public async Task<IActionResult> AddPhysicalRoom(
        int categoryId,
        string? roomName,
        string? roomNumber,
        int floor,
        int? extension,
        string? bedType,
        decimal? price,
        int? occupancy,
        int? adult,
        int? children,
        int? extraAdult,
        string? returnUrl,
        string? returnTo)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId);
        if (category == null)
        {
            TempData["ErrorMessage"] = "Specified Room Category not found.";
            return RedirectToAction(nameof(Index));
        }

        var effectiveName = !string.IsNullOrWhiteSpace(roomName) ? roomName : roomNumber;
        var destinationUrl = returnUrl ?? (returnTo == "index" ? Url.Action(nameof(Index)) : (returnTo == "details" ? Url.Action(nameof(Details), new { id = categoryId }) : Url.Action(nameof(Rooms), new { id = categoryId })))!;

        if (string.IsNullOrWhiteSpace(effectiveName))
        {
            TempData["ErrorMessage"] = "Room number/identifier is required.";
            return Redirect(destinationUrl);
        }

        var trimmedName = effectiveName.Trim();
        if (await context.Room.AnyAsync(r => r.PropertyId == propertyId && r.Name.ToLower() == trimmedName.ToLower() && r.Status != 3))
        {
            TempData["ErrorMessage"] = $"A room with number '{trimmedName}' already exists in active inventory.";
            return Redirect(destinationUrl);
        }

        var actor = User.Identity?.Name ?? "Admin";
        var room = new Room
        {
            PropertyId = propertyId,
            RoomCategoryId = category.Id,
            Name = trimmedName,
            Floor = floor > 0 ? floor : 1,
            RoomType = category.CategoryName,
            BedType = !string.IsNullOrWhiteSpace(bedType) ? bedType : category.BedType,
            Price = (int)(price ?? category.BasePrice),
            Occupancy = occupancy ?? category.StandardOccupancy,
            Adult = adult ?? category.MaxAdults,
            Children = children ?? category.MaxChildren,
            ExtraAdult = extraAdult ?? 0,
            Extension = extension ?? (int.TryParse(trimmedName, out var num) ? num : 100 + floor),
            Amenity = "Wi-Fi, Air Conditioning, Safe, Mini-Bar, Luxury Robes",
            Status = 1,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
            CreatedBy = actor
        };

        context.Room.Add(room);
        await context.SaveChangesAsync();

        // Immediately initialize operational record with Clean state so it is live across all modules
        var roomOp = new RoomOperation
        {
            RoomId = room.ID,
            CleaningStatus = CleaningStatus.Clean,
            Notes = $"Initial setup under {category.CategoryName}",
            UpdatedAt = DateTime.UtcNow,
            UpdatedBy = actor
        };
        context.RoomOperations.Add(roomOp);
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room #{room.Name} successfully added to category '{category.CategoryName}' and is ready for occupancy.";
        return Redirect(destinationUrl);
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "categoryId", RequireCurrentProperty = true)]
    public async Task<IActionResult> BulkAddRooms(
        int categoryId,
        int floor,
        int? startRoomNumber,
        int? endRoomNumber,
        string? roomNumbersList,
        string? roomPattern,
        string? prefix,
        decimal? price,
        string? bedType,
        int? occupancy,
        int? adult,
        int? children,
        string? returnUrl,
        string? returnTo)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId);
        if (category == null)
        {
            TempData["ErrorMessage"] = "Specified Room Category not found.";
            return RedirectToAction(nameof(Index));
        }

        var destinationUrl = returnUrl ?? (returnTo == "index" ? Url.Action(nameof(Index)) : Url.Action(nameof(Rooms), new { id = categoryId }))!;
        var effectiveList = !string.IsNullOrWhiteSpace(roomNumbersList) ? roomNumbersList : roomPattern;

        var numbersToCreate = new List<string>();

        // 1. Parse from numeric range if provided
        if (startRoomNumber.HasValue && endRoomNumber.HasValue)
        {
            if (startRoomNumber.Value > endRoomNumber.Value)
            {
                TempData["ErrorMessage"] = "Start room number cannot be greater than end room number.";
                return Redirect(destinationUrl);
            }

            var rangeCount = endRoomNumber.Value - startRoomNumber.Value + 1;
            if (rangeCount > 100)
            {
                TempData["ErrorMessage"] = "Bulk creation is limited to a maximum of 100 rooms per batch.";
                return Redirect(destinationUrl);
            }

            for (int n = startRoomNumber.Value; n <= endRoomNumber.Value; n++)
            {
                var numStr = string.IsNullOrWhiteSpace(prefix) ? n.ToString() : $"{prefix.Trim()}{n}";
                numbersToCreate.Add(numStr);
            }
        }

        // 2. Parse additional/individual numbers from comma-separated list or pattern
        if (!string.IsNullOrWhiteSpace(effectiveList))
        {
            var parts = effectiveList.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                // Support sub-ranges like "201-205"
                if (trimmed.Contains('-'))
                {
                    var rangeParts = trimmed.Split('-');
                    if (rangeParts.Length == 2 && int.TryParse(rangeParts[0].Trim(), out var s) && int.TryParse(rangeParts[1].Trim(), out var e) && s <= e && (e - s <= 100))
                    {
                        for (int k = s; k <= e; k++)
                        {
                            var numStr = string.IsNullOrWhiteSpace(prefix) ? k.ToString() : $"{prefix.Trim()}{k}";
                            if (!numbersToCreate.Contains(numStr)) numbersToCreate.Add(numStr);
                        }
                        continue;
                    }
                }

                var finalName = string.IsNullOrWhiteSpace(prefix) ? trimmed : $"{prefix.Trim()}{trimmed}";
                if (!numbersToCreate.Contains(finalName))
                {
                    numbersToCreate.Add(finalName);
                }
            }
        }

        if (numbersToCreate.Count == 0)
        {
            TempData["ErrorMessage"] = "Please specify a valid room range (e.g. 201 to 210) or a comma-separated list of room numbers.";
            return Redirect(returnUrl ?? Url.Action(nameof(Rooms), new { id = categoryId })!);
        }

        if (numbersToCreate.Count > 100)
        {
            TempData["ErrorMessage"] = $"Requested batch size ({numbersToCreate.Count}) exceeds the 100 room limit. Please create in smaller batches.";
            return Redirect(returnUrl ?? Url.Action(nameof(Rooms), new { id = categoryId })!);
        }

        // Check for existing room numbers within this property
        var existingNames = await context.Room
            .Where(r => r.PropertyId == propertyId && r.Status != 3)
            .Select(r => r.Name.ToLower())
            .ToListAsync();

        var actor = User.Identity?.Name ?? "Admin";
        int createdCount = 0;
        int skippedCount = 0;

        foreach (var roomName in numbersToCreate)
        {
            if (existingNames.Contains(roomName.ToLower()))
            {
                skippedCount++;
                continue;
            }

            var room = new Room
            {
                PropertyId = propertyId,
                RoomCategoryId = category.Id,
                Name = roomName,
                Floor = floor > 0 ? floor : 1,
                RoomType = category.CategoryName,
                BedType = !string.IsNullOrWhiteSpace(bedType) ? bedType : category.BedType,
                Price = (int)(price ?? category.BasePrice),
                Occupancy = occupancy ?? category.StandardOccupancy,
                Adult = adult ?? category.MaxAdults,
                Children = children ?? category.MaxChildren,
                ExtraAdult = 0,
                Extension = int.TryParse(roomName, out var extNum) ? extNum : 100 + floor,
                Amenity = "Wi-Fi, Air Conditioning, Safe, Mini-Bar, Luxury Robes",
                Status = 1,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now,
                CreatedBy = actor
            };

            context.Room.Add(room);
            await context.SaveChangesAsync();

            var roomOp = new RoomOperation
            {
                RoomId = room.ID,
                CleaningStatus = CleaningStatus.Clean,
                Notes = $"Bulk setup under {category.CategoryName}",
                UpdatedAt = DateTime.UtcNow,
                UpdatedBy = actor
            };
            context.RoomOperations.Add(roomOp);
            await context.SaveChangesAsync();

            existingNames.Add(roomName.ToLower());
            createdCount++;
        }

        if (createdCount > 0)
        {
            var skipMsg = skippedCount > 0 ? $" ({skippedCount} existing room(s) skipped as duplicates)" : "";
            TempData["SuccessMessage"] = $"Bulk Creation Complete: Successfully added {createdCount} physical room(s) to '{category.CategoryName}' on Floor {floor}{skipMsg}.";
        }
        else
        {
            TempData["ErrorMessage"] = $"No rooms were created. All {skippedCount} specified room numbers already exist in inventory.";
        }

        return Redirect(destinationUrl);
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> Delete(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .Include(c => c.Rooms.Where(r => r.Status != 3))
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        var activeRoomsCount = category.Rooms.Count;
        if (activeRoomsCount > 0)
        {
            TempData["ErrorMessage"] = $"Cannot delete category '{category.CategoryName}' because {activeRoomsCount} physical room(s) are currently mapped to it. Please reassign or delete the physical rooms first, or archive this category instead.";
            return RedirectToAction(nameof(Index));
        }

        context.RoomCategories.Remove(category);
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room Category '{category.CategoryName}' deleted successfully.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Admin,OrganizationAdmin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.RoomsConfigure, HotelEndpointTarget.RoomCategory, "id", RequireCurrentProperty = true)]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var category = await context.RoomCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId);

        if (category == null) return NotFound();

        category.IsActive = !category.IsActive;
        category.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();

        var statusText = category.IsActive ? "Activated" : "Archived";
        TempData["SuccessMessage"] = $"Room Category '{category.CategoryName}' {statusText} successfully.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<string?> SaveImageFileAsync(IFormFile file, string prefix, string slot)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var uploadDir = Path.Combine(env.WebRootPath, "uploads", "rooms", "categories");
        if (!Directory.Exists(uploadDir)) Directory.CreateDirectory(uploadDir);

        var filename = $"{prefix.ToLowerInvariant()}-{slot.ToLowerInvariant()}-{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(uploadDir, filename);

        await using (var stream = new FileStream(fullPath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        return $"/uploads/rooms/categories/{filename}";
    }

    private static string GetSlotImage(RoomCategory category, string slot) => slot.ToLowerInvariant() switch
    {
        "hero" => category.HeroImage,
        "bedroom" => category.BedroomImage,
        "bathroom" => category.BathroomImage,
        "view" => category.ViewImage,
        "living" => category.LivingImage,
        "floorplan" => category.FloorPlanImage,
        _ => string.Empty
    };

    private static void SetSlotImage(RoomCategory category, string slot, string path)
    {
        switch (slot.ToLowerInvariant())
        {
            case "hero": category.HeroImage = path; break;
            case "bedroom": category.BedroomImage = path; break;
            case "bathroom": category.BathroomImage = path; break;
            case "view": category.ViewImage = path; break;
            case "living": category.LivingImage = path; break;
            case "floorplan": category.FloorPlanImage = path; break;
            default: category.HeroImage = path; break;
        }
    }
}
