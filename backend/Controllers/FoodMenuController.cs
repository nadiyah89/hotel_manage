using Dotnetdashboard.Application.Authorization;
using System.Security.Claims;
using System.Text.Json;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.Application.Helpers;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FnbService,KitchenChef,OrganizationAdmin,HotelManager")]
    public class FoodMenuController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IMenuManagementService _menuService;
        private readonly HotelAuditService _auditService;
        private readonly IAuthorizationService _authorizationService;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly ILogger<FoodMenuController> _logger;
        private readonly IDataProtector _guestPortalProtector;
        private readonly GuestPortalLinkOptions _guestPortalOptions;
        private readonly ITenantContext? _tenantContext;

        public FoodMenuController(
            ApplicationDbContext context,
            IMenuManagementService menuService,
            HotelAuditService auditService,
            IAuthorizationService authorizationService,
            IWebHostEnvironment webHostEnvironment,
            ILogger<FoodMenuController> logger,
            IDataProtectionProvider? dataProtectionProvider = null,
            IOptions<GuestPortalLinkOptions>? guestPortalOptions = null,
            ITenantContext? tenantContext = null)
        {
            _context = context;
            _menuService = menuService;
            _auditService = auditService;
            _authorizationService = authorizationService;
            _webHostEnvironment = webHostEnvironment;
            _logger = logger;
            _guestPortalProtector = (dataProtectionProvider ?? new EphemeralDataProtectionProvider()).CreateProtector("SharannOS.GuestPortal.AccessToken.v1");
            _guestPortalOptions = guestPortalOptions?.Value ?? new GuestPortalLinkOptions();
            _tenantContext = tenantContext;
        }

        // ==========================================
        // 1. WORKSPACE INDEX VIEW
        // ==========================================
        [HttpGet]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> Index(
            int? venueId, 
            int? menuId, 
            string? search, 
            string? category, 
            string? type, 
            string? dietary, 
            string? status, 
            string? section,
            string? mealPeriod,
            string? cuisine,
            string? course,
            string? beverageType,
            string? availability,
            string? viewMode = "cards")
        {
            var user = HttpContext.User;
            var canManageVenues = (await _authorizationService.AuthorizeAsync(user, "Dining.Venue.Manage")).Succeeded;
            var canManageMenus = (await _authorizationService.AuthorizeAsync(user, "Dining.Menu.Manage")).Succeeded;
            var canEditItems = (await _authorizationService.AuthorizeAsync(user, "Dining.Item.Edit")).Succeeded;
            var canEditPrices = (await _authorizationService.AuthorizeAsync(user, "Dining.Price.Edit")).Succeeded;
            var canToggle86 = (await _authorizationService.AuthorizeAsync(user, "Dining.Item.86")).Succeeded;

            var propertyId = await GetCurrentPropertyIdAsync();
            var allVenues = await _menuService.GetVenuesAsync(propertyId: propertyId, includeInactive: canManageVenues);
            var venueViewModels = new List<DiningVenueViewModel>();

            foreach (var v in allVenues)
            {
                var dishesCount = await _context.FoodItems.CountAsync(i => i.VenueId == v.Id && !i.IsArchived);
                venueViewModels.Add(new DiningVenueViewModel
                {
                    Venue = v,
                    Schedules = v.Schedules.OrderBy(s => s.DayOfWeek).ToList(),
                    MenusCount = v.Menus.Count,
                    DishesCount = dishesCount
                });
            }

            // Select active venue
            var activeVenue = venueId.HasValue 
                ? allVenues.FirstOrDefault(v => v.Id == venueId.Value) 
                : allVenues.FirstOrDefault(v => v.Code == "ALLDAY") ?? allVenues.FirstOrDefault();

            var activeVenueId = activeVenue?.Id;

            // Load menus for selected venue
            var menus = activeVenueId.HasValue 
                ? await _menuService.GetMenusForVenueAsync(activeVenueId.Value)
                : new List<DiningMenu>();

            // Select active menu
            var activeMenu = menuId.HasValue 
                ? menus.FirstOrDefault(m => m.Id == menuId.Value) 
                : menus.FirstOrDefault(m => m.Name == "Luxury Taxonomy Master Menu") ?? menus.FirstOrDefault();

            var activeMenuId = activeMenu?.Id;

            // Load categories for active menu
            var categoryViewModels = new List<MenuCategoryViewModel>();
            if (activeMenuId.HasValue)
            {
                var categories = await _context.MenuCategories
                    .Include(c => c.Items)
                        .ThenInclude(i => i.ModifierGroups.Where(g => g.IsActive))
                            .ThenInclude(g => g.Options.Where(o => o.IsActive))
                    .Where(c => c.MenuId == activeMenuId.Value && (canManageMenus || c.IsActive))
                    .OrderBy(c => c.SortOrder)
                    .ToListAsync();

                foreach (var cat in categories)
                {
                    var dishQuery = cat.Items.AsQueryable();

                    // Filters
                    if (!string.IsNullOrWhiteSpace(search))
                    {
                        var s = search.Trim().ToLower();
                        dishQuery = dishQuery.Where(d =>
                            d.Name.ToLower().Contains(s) ||
                            d.Description.ToLower().Contains(s) ||
                            d.Category.ToLower().Contains(s) ||
                            cat.Name.ToLower().Contains(s) ||
                            d.KitchenStation.ToLower().Contains(s));
                    }

                    if (!string.IsNullOrWhiteSpace(category) && !category.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        dishQuery = dishQuery.Where(d => d.CategoryId.ToString() == category);
                    }

                    if (!string.IsNullOrWhiteSpace(type) && !type.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        if (Enum.TryParse<BaseFoodType>(type, true, out var parsedType))
                        {
                            dishQuery = dishQuery.Where(d => d.BaseFoodType == parsedType);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(dietary) && !dietary.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        if (Enum.TryParse<DietaryFlags>(dietary, true, out var parsedDietary))
                        {
                            dishQuery = dishQuery.Where(d => (d.DietaryFlags & parsedDietary) == parsedDietary);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(section) && !section.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        var sec = section.Trim();
                        if (sec.Equals("Food", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => !d.MealPeriod.Contains("Beverage") && !d.MealPeriod.Contains("Dessert") && !d.MealPeriod.Contains("Alcohol"));
                        }
                        else if (sec.Equals("Beverages", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.MealPeriod.Contains("Beverage") || cat.Name.Contains("Juice") || cat.Name.Contains("Mocktail") || cat.Name.Contains("Coffee") || cat.Name.Contains("Tea") || cat.Name.Contains("Water") || cat.Name.Contains("Drink"));
                        }
                        else if (sec.Equals("Desserts", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.MealPeriod.Contains("Dessert") || cat.Name.Contains("Dessert") || cat.Name.Contains("Ice Cream") || cat.Name.Contains("Pastr") || cat.Name.Contains("Cake") || cat.Name.Contains("Kulfi"));
                        }
                        else if (sec.Equals("Alcoholic", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.MealPeriod.Contains("Alcohol") || cat.Name.Contains("Beer") || cat.Name.Contains("Wine") || cat.Name.Contains("Whisky") || cat.Name.Contains("Vodka") || cat.Name.Contains("Gin") || cat.Name.Contains("Rum") || cat.Name.Contains("Cocktail"));
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(mealPeriod) && !mealPeriod.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        dishQuery = dishQuery.Where(d => d.MealPeriod.Equals(mealPeriod.Trim(), StringComparison.OrdinalIgnoreCase));
                    }

                    if (!string.IsNullOrWhiteSpace(cuisine) && !cuisine.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        dishQuery = dishQuery.Where(d => d.Category.Equals(cuisine.Trim(), StringComparison.OrdinalIgnoreCase));
                    }

                    if (!string.IsNullOrWhiteSpace(course) && !course.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        dishQuery = dishQuery.Where(d => cat.Name.Equals(course.Trim(), StringComparison.OrdinalIgnoreCase));
                    }

                    if (!string.IsNullOrWhiteSpace(beverageType) && !beverageType.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        dishQuery = dishQuery.Where(d => cat.Name.Equals(beverageType.Trim(), StringComparison.OrdinalIgnoreCase));
                    }

                    var availabilityFilter = availability ?? status;

                    if (!string.IsNullOrWhiteSpace(availabilityFilter) && !availabilityFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        if (availabilityFilter.Equals("soldout", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.IsSoldOut && !d.IsArchived);
                        }
                        else if (availabilityFilter.Equals("archived", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.IsArchived);
                        }
                        else if (availabilityFilter.Equals("available", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.IsAvailable && !d.IsSoldOut && !d.IsArchived);
                        }
                        else if (availabilityFilter.Equals("unavailable", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => !d.IsAvailable && !d.IsArchived);
                        }
                        else if (availabilityFilter.Equals("featured", StringComparison.OrdinalIgnoreCase))
                        {
                            dishQuery = dishQuery.Where(d => d.IsFeatured && !d.IsArchived);
                        }
                    }
                    else
                    {
                        // Default view hides archived items unless explicitly requested
                        dishQuery = dishQuery.Where(d => !d.IsArchived);
                    }

                    var dishes = dishQuery.OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToList();
                    categoryViewModels.Add(new MenuCategoryViewModel
                    {
                        Category = cat,
                        Dishes = dishes
                    });
                }
            }

            // Summary metrics for the active venue
            var venueDishesQuery = _context.FoodItems.Where(i => i.VenueId == activeVenueId);
            var totalDishes = await venueDishesQuery.CountAsync(i => !i.IsArchived);
            var vegCount = await venueDishesQuery.CountAsync(i => !i.IsArchived && i.BaseFoodType == BaseFoodType.Vegetarian);
            var nonVegCount = await venueDishesQuery.CountAsync(i => !i.IsArchived && i.BaseFoodType == BaseFoodType.NonVegetarian);
            var eggCount = await venueDishesQuery.CountAsync(i => !i.IsArchived && i.BaseFoodType == BaseFoodType.ContainsEgg);
            var soldOutCount = await venueDishesQuery.CountAsync(i => !i.IsArchived && i.IsSoldOut);
            var archivedCount = await venueDishesQuery.CountAsync(i => i.IsArchived);
            var activeDishes = await _context.FoodItems
                .AsNoTracking()
                .Where(i => !i.IsArchived && i.IsAvailable &&
                            ((!i.VenueId.HasValue && !i.MenuId.HasValue && !i.CategoryId.HasValue && propertyId == 1) || _context.DiningVenues.Any(v => v.Id == i.VenueId && v.PropertyId == propertyId)))
                .ToListAsync();
            var realPhotoCount = activeDishes.Count(i => IsRealDishPhoto(i.ImagePath));
            var fallbackCount = activeDishes.Count(i => IsFallbackImage(i.ImagePath));
            var missingPhotoCount = activeDishes.Count - realPhotoCount - fallbackCount;
            var venuesWithCover = allVenues.Count(v => IsRealDishPhoto(v.ImagePath));
            var venueTables = activeVenueId.HasValue
                ? await _context.DiningTables
                    .AsNoTracking()
                    .Where(t => t.DiningVenueId == activeVenueId.Value && t.PropertyId == propertyId && t.IsEnabled)
                    .OrderBy(t => t.TableCode)
                    .ToListAsync()
                : new List<DiningTable>();

            var selectedVenueAccessUrl = activeVenueId.HasValue
                ? CreateGuestPortalScopedUrl(GuestServiceQrRegistry.Venue, propertyId, venueId: activeVenueId.Value)
                : null;

            var model = new FoodMenuWorkspaceViewModel
            {
                PropertyId = propertyId,
                Venues = venueViewModels,
                SelectedVenueId = activeVenueId,
                SelectedVenue = activeVenue,
                Menus = menus,
                SelectedMenuId = activeMenuId,
                SelectedMenu = activeMenu,
                Categories = categoryViewModels,
                TotalDishes = totalDishes,
                ActiveVenuesCount = allVenues.Count(v => v.IsActive),
                ActiveMenusCount = await _context.DiningMenus.CountAsync(m => m.IsActive),
                VegCount = vegCount,
                NonVegCount = nonVegCount,
                EggCount = eggCount,
                SoldOutCount = soldOutCount,
                ArchivedCount = archivedCount,
                ActiveDishesCount = activeDishes.Count,
                RealDishPhotographsCount = realPhotoCount,
                PropertyOwnedPhotographsCount = realPhotoCount,
                FallbackImagesCount = fallbackCount,
                MissingPhotographsCount = missingPhotoCount,
                VenuesWithCoverImageCount = venuesWithCover,
                VenuesMissingCoverImageCount = Math.Max(0, allVenues.Count - venuesWithCover),
                SelectedVenueGuestMenuUrl = selectedVenueAccessUrl,
                SelectedVenueQrUrl = selectedVenueAccessUrl,
                SelectedVenueTables = venueTables.Select(t => new DiningTableQrActionViewModel
                {
                    TableId = t.Id,
                    TableCode = t.TableCode,
                    DisplayName = string.IsNullOrWhiteSpace(t.DisplayName) ? t.TableCode : t.DisplayName,
                    QrKeyVersion = t.QrKeyVersion,
                    AccessUrl = CreateGuestPortalScopedUrl(GuestServiceQrRegistry.Table, propertyId, venueId: t.DiningVenueId, tableId: t.Id, qrKeyVersion: t.QrKeyVersion)
                }).ToList(),
                SearchQuery = search,
                CategoryFilter = category,
                TypeFilter = type,
                DietaryFilter = dietary,
                StatusFilter = status,
                SectionFilter = section,
                MealPeriodFilter = mealPeriod,
                CuisineFilter = cuisine,
                CourseFilter = course,
                BeverageTypeFilter = beverageType,
                AvailabilityFilter = availability,
                ResultCount = categoryViewModels.Sum(c => c.Dishes.Count),
                ViewMode = string.Equals(viewMode, "table", StringComparison.OrdinalIgnoreCase) ? "table" : "cards",
                CanManageVenues = canManageVenues,
                CanManageMenus = canManageMenus,
                CanEditItems = canEditItems,
                CanEditPrices = canEditPrices,
                CanToggle86 = canToggle86
            };

            return View(model);
        }

        private string CreateGuestPortalScopedUrl(string context, int propertyId, int? venueId = null, int? tableId = null, int? qrKeyVersion = null)
        {
            var token = _guestPortalProtector.Protect(JsonSerializer.Serialize(new GuestAccessTokenPayload
            {
                PropertyId = propertyId,
                Context = context,
                VenueId = venueId,
                TableId = tableId,
                QrKeyVersion = qrKeyVersion ?? 1,
                Mode = GuestPortalQrModes.TentCard,
                TokenVersion = 2,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(Math.Max(1, _guestPortalOptions.TentCardTokenDays))
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

            return $"{ResolveGuestPortalBaseUrl().TrimEnd('/')}/GuestPortal/Access/{token}";
        }

        private string ResolveGuestPortalBaseUrl()
        {
            if (!string.IsNullOrWhiteSpace(_guestPortalOptions.PublicBaseUrl))
            {
                return NormalizeGuestPortalBaseUrl(_guestPortalOptions.PublicBaseUrl);
            }

            var request = HttpContext.Request;
            var isLoopback = request == null ||
                request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);

            if (isLoopback && _guestPortalOptions.AllowDevelopmentLanFallback)
            {
                var lanIp = GetLanIpv4Address();
                if (!string.IsNullOrWhiteSpace(lanIp))
                {
                    var port = request?.Host.Port ?? 5068;
                    var scheme = request?.Scheme ?? "http";
                    return $"{scheme}://{lanIp}:{port}";
                }
            }

            if (request != null)
            {
                return NormalizeGuestPortalBaseUrl($"{request.Scheme}://{request.Host}{request.PathBase}");
            }

            return "http://localhost:5068";
        }

        private static string NormalizeGuestPortalBaseUrl(string value)
        {
            var clean = value.Trim().TrimEnd('/');
            if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new InvalidOperationException("GuestPortal:PublicBaseUrl must be an absolute URL such as https://hotel.example.com.");
            }

            return uri.GetLeftPart(UriPartial.Authority);
        }

        private static string? GetLanIpv4Address()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                        && !IPAddress.IsLoopback(a.Address)
                        && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    .Select(a => a.Address.ToString())
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static bool IsRealDishPhoto(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath)) return false;
            if (imagePath.Contains("/fallbacks/", StringComparison.OrdinalIgnoreCase)) return false;
            if (imagePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return false;
            return imagePath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                || imagePath.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                || imagePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || imagePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFallbackImage(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath)) return false;
            return imagePath.Contains("/fallbacks/", StringComparison.OrdinalIgnoreCase)
                || imagePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        }

        // ==========================================
        // 2. DISH DETAILS FOR SLIDE-OUT DRAWER (JSON)
        // ==========================================
        [HttpGet]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> GetDishDetails(int id)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var item = await _context.FoodItems
                .Include(i => i.ModifierGroups)
                    .ThenInclude(g => g.Options)
                .FirstOrDefaultAsync(i => i.Id == id && ((!i.VenueId.HasValue && !i.MenuId.HasValue && !i.CategoryId.HasValue && currentPropertyId == 1) || (i.VenueId.HasValue && _context.DiningVenues.Any(v => v.Id == i.VenueId && v.PropertyId == currentPropertyId)) || (i.MenuId.HasValue && _context.DiningMenus.Any(m => m.Id == i.MenuId && m.Venue != null && m.Venue.PropertyId == currentPropertyId)) || (i.CategoryId.HasValue && _context.MenuCategories.Any(c => c.Id == i.CategoryId && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == currentPropertyId))));

            if (item == null) return NotFound(new { error = "Dish not found" });

            var dto = new FoodItemUpsertViewModel
            {
                Id = item.Id,
                VenueId = item.VenueId,
                MenuId = item.MenuId,
                CategoryId = item.CategoryId,
                Name = item.Name,
                Description = item.Description,
                Cuisine = item.Category,
                Price = item.Price,
                ServingSize = item.ServingSize,
                PrepMinutes = item.PrepMinutes,
                KitchenStation = item.KitchenStation,
                ImagePath = item.ImagePath,
                BaseFoodType = item.BaseFoodType,
                DietaryFlags = item.DietaryFlags,
                AllergenFlags = item.AllergenFlags,
                SpiceLevel = item.SpiceLevel,
                IsSoldOut = item.IsSoldOut,
                IsArchived = item.IsArchived,
                IsAvailable = item.IsAvailable,
                IsFeatured = item.IsFeatured,
                IsRoomServiceEligible = item.IsRoomServiceEligible,
                IsDineInEligible = item.IsDineInEligible,
                IsTakeawayEligible = item.IsTakeawayEligible,
                IsBanquetEligible = item.IsBanquetEligible,
                ModifierGroups = item.ModifierGroups.Select(g => new MenuItemModifierGroupUpsertDto
                {
                    Id = g.Id,
                    Title = g.Title,
                    MinSelections = g.MinSelections,
                    MaxSelections = g.MaxSelections,
                    IsRequired = g.MinSelections >= 1,
                    SortOrder = g.SortOrder,
                    Options = g.Options.Select(o => new MenuItemModifierOptionUpsertDto
                    {
                        Id = o.Id,
                        Name = o.Name,
                        PriceDelta = o.PriceDelta,
                        IsDefault = o.IsDefault,
                        IsAvailable = o.IsActive,
                        SortOrder = o.SortOrder
                    }).ToList()
                }).ToList()
            };

            return Json(dto);
        }

        [HttpGet]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> GetVenueDetails(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var venue = await _context.DiningVenues.FirstOrDefaultAsync(v => v.Id == id && v.PropertyId == propertyId);
            if (venue == null) return NotFound(new { error = "Venue not found" });

            return Json(new
            {
                id = venue.Id,
                propertyId = venue.PropertyId,
                name = venue.Name,
                code = venue.Code,
                venueType = (int)venue.VenueType,
                cuisine = venue.Cuisine,
                description = venue.Description,
                openingHoursDisplay = venue.OpeningHoursDisplay,
                dressCode = venue.DressCode,
                extension = venue.Extension,
                imagePath = venue.ImagePath,
                isActive = venue.IsActive,
                sortOrder = venue.SortOrder
            });
        }

        // ==========================================
        // 3. DISH SAVE / UPSERT (DRAWER POST)
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> SaveDish([FromForm] FoodItemUpsertViewModel model)
        {
            var user = HttpContext.User;
            var isNew = model.Id == 0;
            var propertyId = await GetCurrentPropertyIdAsync();

            // Authorization: Dining.Item.Edit required
            var editAuth = await _authorizationService.AuthorizeAsync(user, "Dining.Item.Edit");
            if (!editAuth.Succeeded)
            {
                return Forbid();
            }

            // If existing dish price is changed, Dining.Price.Edit is required
            if (!isNew)
            {
                var existingItemForPrice = await LoadFoodItemForCurrentPropertyAsync(model.Id);
                if (existingItemForPrice == null) return NotFound(new { error = "Dish not found." });
                var existingPrice = existingItemForPrice.Price;

                if (existingPrice != model.Price)
                {
                    var priceAuth = await _authorizationService.AuthorizeAsync(user, "Dining.Price.Edit");
                    if (!priceAuth.Succeeded)
                    {
                        return StatusCode(403, new { error = "You do not have permission to modify dish pricing (Dining.Price.Edit required)." });
                    }
                }
            }

            // Image validation
            var imageError = FileUploadValidator.ValidateImage(model.ImageFile);
            if (imageError != null)
            {
                ModelState.AddModelError(nameof(model.ImageFile), imageError);
                return BadRequest(new { error = imageError });
            }

            if (!ModelState.IsValid)
            {
                var errors = ModelState
                    .Where(entry => entry.Value?.Errors.Count > 0)
                    .ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value!.Errors.Select(error => error.ErrorMessage).ToArray());
                return BadRequest(new { error = "Validation failed. Please verify required fields.", errors });
            }

            List<MenuItemModifierGroupUpsertDto>? checkedGroups = null;
            if (Request.HasFormContentType && !string.IsNullOrWhiteSpace(Request.Form["ModifierGroupsJson"]))
            {
                try { checkedGroups = JsonSerializer.Deserialize<List<MenuItemModifierGroupUpsertDto>>(Request.Form["ModifierGroupsJson"].ToString(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
                catch (JsonException) { return BadRequest(new { error = "Invalid modifier groups." }); }
                if (checkedGroups == null) return BadRequest(new { error = "Invalid modifier groups." });
                var storedGroups = isNew ? new List<MenuItemModifierGroup>() : await _context.MenuItemModifierGroups.Include(g => g.Options).Where(g => g.FoodItemId == model.Id).ToListAsync();
                var modifierCheck = HotelModifierRules.Evaluate(storedGroups, checkedGroups);
                if (!modifierCheck.Valid) return BadRequest(new { error = "Modifier ownership is invalid." });
                if (modifierCheck.ChangesPrice && !(await _authorizationService.AuthorizeAsync(User, "Dining.Price.Edit")).Succeeded) return Forbid();
            }
            if (isNew && model.Price != 0 && !(await _authorizationService.AuthorizeAsync(User, "Dining.Price.Edit")).Succeeded) return Forbid();

            string? uploadedImagePath = null;
            if (model.ImageFile != null && model.ImageFile.Length > 0)
            {
                uploadedImagePath = UploadImage(model.ImageFile);
            }

            // Category & Menu names for legacy synchronization
            string legacyCategoryName = "Food";
            string legacyMealPeriod = "All Day";

            if (model.CategoryId.HasValue && model.CategoryId.Value > 0)
            {
                var cat = await _context.MenuCategories
                    .Include(c => c.Menu)
                        .ThenInclude(m => m!.Venue)
                    .FirstOrDefaultAsync(c => c.Id == model.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == propertyId);
                if (cat != null)
                {
                    legacyCategoryName = cat.Name;
                    if (!model.MenuId.HasValue || model.MenuId.Value <= 0)
                    {
                        model.MenuId = cat.MenuId;
                    }
                }
            }
            if (model.MenuId.HasValue && model.MenuId.Value > 0)
            {
                var m = await _context.DiningMenus
                    .Include(menu => menu.Venue)
                    .FirstOrDefaultAsync(menu => menu.Id == model.MenuId.Value && menu.Venue != null && menu.Venue.PropertyId == propertyId);
                if (m != null)
                {
                    legacyMealPeriod = m.MealPeriod;
                    if (!model.VenueId.HasValue || model.VenueId.Value <= 0)
                    {
                        model.VenueId = m.VenueId;
                    }
                }
            }

            var cuisineName = string.IsNullOrWhiteSpace(model.Cuisine)
                ? legacyCategoryName
                : model.Cuisine.Trim();

            FoodItem foodItem;
            if (isNew)
            {
                foodItem = new FoodItem
                {
                    Name = model.Name.Trim(),
                    Description = model.Description?.Trim() ?? string.Empty,
                    Price = model.Price,
                    Category = cuisineName,
                    MealPeriod = legacyMealPeriod,
                    VenueId = model.VenueId,
                    MenuId = model.MenuId,
                    CategoryId = model.CategoryId,
                    BaseFoodType = model.BaseFoodType,
                    IsVegetarian = model.BaseFoodType == BaseFoodType.Vegetarian,
                    DietaryFlags = model.DietaryFlags,
                    AllergenFlags = model.AllergenFlags,
                    SpiceLevel = model.SpiceLevel,
                    ServingSize = model.ServingSize?.Trim() ?? string.Empty,
                    PrepMinutes = model.PrepMinutes,
                    KitchenStation = string.IsNullOrWhiteSpace(model.KitchenStation) ? "Main Kitchen" : model.KitchenStation.Trim(),
                    ImagePath = model.RemoveImage ? string.Empty : (uploadedImagePath ?? (!string.IsNullOrWhiteSpace(model.ImagePath) ? model.ImagePath : string.Empty)),
                    IsSoldOut = model.IsSoldOut,
                    IsArchived = model.IsArchived,
                    IsAvailable = model.IsAvailable && !model.IsArchived,
                    IsFeatured = model.IsFeatured,
                    IsRoomServiceEligible = model.IsRoomServiceEligible,
                    IsDineInEligible = model.IsDineInEligible,
                    IsTakeawayEligible = model.IsTakeawayEligible,
                    IsBanquetEligible = model.IsBanquetEligible,
                    CreatedAt = DateTime.UtcNow
                };

                var (err, created) = await _menuService.CreateFoodItemAsync(foodItem, propertyId);
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("FoodItem", created!.Id.ToString(), "Created", user.Identity?.Name ?? "Admin",
                    new { created.Name, created.Price, created.BaseFoodType });

                foodItem = created;
            }
            else
            {
                var existing = await LoadFoodItemForCurrentPropertyAsync(model.Id);

                if (existing == null) return NotFound(new { error = "Dish not found." });
                await _context.Entry(existing)
                    .Collection(i => i.ModifierGroups)
                    .Query()
                    .Include(g => g.Options)
                    .LoadAsync();

                var oldPrice = existing.Price;

                existing.Name = model.Name.Trim();
                existing.Description = model.Description?.Trim() ?? string.Empty;
                existing.Price = model.Price;
                existing.Category = cuisineName;
                existing.MealPeriod = legacyMealPeriod;
                existing.VenueId = model.VenueId;
                existing.MenuId = model.MenuId;
                existing.CategoryId = model.CategoryId;
                existing.BaseFoodType = model.BaseFoodType;
                existing.IsVegetarian = model.BaseFoodType == BaseFoodType.Vegetarian;
                existing.DietaryFlags = model.DietaryFlags;
                existing.AllergenFlags = model.AllergenFlags;
                existing.SpiceLevel = model.SpiceLevel;
                existing.ServingSize = model.ServingSize?.Trim() ?? string.Empty;
                existing.PrepMinutes = model.PrepMinutes;
                existing.KitchenStation = string.IsNullOrWhiteSpace(model.KitchenStation) ? "Main Kitchen" : model.KitchenStation.Trim();
                existing.IsSoldOut = model.IsSoldOut;
                existing.IsArchived = model.IsArchived;
                existing.IsAvailable = model.IsAvailable && !model.IsArchived;
                existing.IsFeatured = model.IsFeatured;
                existing.IsRoomServiceEligible = model.IsRoomServiceEligible;
                existing.IsDineInEligible = model.IsDineInEligible;
                existing.IsTakeawayEligible = model.IsTakeawayEligible;
                existing.IsBanquetEligible = model.IsBanquetEligible;

                if (model.RemoveImage)
                {
                    existing.ImagePath = string.Empty;
                }
                else if (!string.IsNullOrWhiteSpace(uploadedImagePath))
                {
                    existing.ImagePath = uploadedImagePath;
                }
                else if (!string.IsNullOrWhiteSpace(model.ImagePath))
                {
                    existing.ImagePath = model.ImagePath;
                }

                var (err, updated) = await _menuService.UpdateFoodItemAsync(existing, propertyId);
                if (err != null) return BadRequest(new { error = err });
                existing = updated!;

                if (oldPrice != existing.Price)
                {
                    await _auditService.LogAsync("FoodItem", existing.Id.ToString(), "PriceChanged", user.Identity?.Name ?? "Admin",
                        new { OldPrice = oldPrice, NewPrice = existing.Price, DishName = existing.Name });
                }

                await _auditService.LogAsync("FoodItem", existing.Id.ToString(), "Updated", user.Identity?.Name ?? "Admin",
                    new { existing.Name, existing.Price, existing.BaseFoodType });

                foodItem = existing;
            }

            // Sync modifier groups and options if submitted via JSON or form
            string? groupsJson = null;
            if (Request.HasFormContentType && Request.Form.ContainsKey("ModifierGroupsJson"))
            {
                groupsJson = Request.Form["ModifierGroupsJson"].ToString();
            }
            if (!string.IsNullOrWhiteSpace(groupsJson))
            {
                try
                {
                    var submittedGroups = JsonSerializer.Deserialize<List<MenuItemModifierGroupUpsertDto>>(groupsJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (submittedGroups != null)
                    {
                        await SyncDishModifiersAsync(foodItem.Id, submittedGroups);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed parsing submitted modifier groups JSON for dish #{Id}", foodItem.Id);
                }
            }

            return Json(new { success = true, dishId = foodItem.Id, message = $"Dish '{foodItem.Name}' saved successfully." });
        }

        private async Task SyncDishModifiersAsync(int foodItemId, List<MenuItemModifierGroupUpsertDto> submittedGroups)
        {
            var existingGroups = await _context.MenuItemModifierGroups
                .Include(g => g.Options)
                .Where(g => g.FoodItemId == foodItemId)
                .ToListAsync();

            var submittedGroupIds = submittedGroups.Where(g => g.Id > 0).Select(g => g.Id).ToList();

            // Remove groups that were deleted
            foreach (var eg in existingGroups.Where(g => !submittedGroupIds.Contains(g.Id)))
            {
                _context.MenuItemModifierGroups.Remove(eg);
            }

            foreach (var sg in submittedGroups)
            {
                MenuItemModifierGroup groupEntity;
                if (sg.Id == 0)
                {
                    groupEntity = new MenuItemModifierGroup
                    {
                        FoodItemId = foodItemId,
                        Title = sg.Title.Trim(),
                        MinSelections = sg.MinSelections,
                        MaxSelections = Math.Max(sg.MinSelections, sg.MaxSelections),
                        SortOrder = sg.SortOrder,
                        IsActive = true
                    };
                    _context.MenuItemModifierGroups.Add(groupEntity);
                    await _context.SaveChangesAsync();
                }
                else
                {
                    groupEntity = existingGroups.First(g => g.Id == sg.Id);
                    groupEntity.Title = sg.Title.Trim();
                    groupEntity.MinSelections = sg.MinSelections;
                    groupEntity.MaxSelections = Math.Max(sg.MinSelections, sg.MaxSelections);
                    groupEntity.SortOrder = sg.SortOrder;
                }

                // Sync options inside group
                var existingOptions = groupEntity.Options?.ToList() ?? new List<MenuItemModifierOption>();
                var submittedOptIds = sg.Options.Where(o => o.Id > 0).Select(o => o.Id).ToList();

                foreach (var eo in existingOptions.Where(o => !submittedOptIds.Contains(o.Id)))
                {
                    _context.MenuItemModifierOptions.Remove(eo);
                }

                foreach (var so in sg.Options)
                {
                    if (so.Id == 0)
                    {
                        var optEntity = new MenuItemModifierOption
                        {
                            GroupId = groupEntity.Id,
                            Name = so.Name.Trim(),
                            PriceDelta = so.PriceDelta,
                            IsDefault = so.IsDefault,
                            IsActive = so.IsAvailable,
                            SortOrder = so.SortOrder
                        };
                        _context.MenuItemModifierOptions.Add(optEntity);
                    }
                    else
                    {
                        var optEntity = existingOptions.FirstOrDefault(o => o.Id == so.Id);
                        if (optEntity != null)
                        {
                            optEntity.Name = so.Name.Trim();
                            optEntity.PriceDelta = so.PriceDelta;
                            optEntity.IsDefault = so.IsDefault;
                            optEntity.IsActive = so.IsAvailable;
                            optEntity.SortOrder = so.SortOrder;
                        }
                    }
                }
            }

            await _context.SaveChangesAsync();
        }

        // ==========================================
        // 4. QUICK TOGGLES & PRICE EDIT
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> QuickUpdatePrice(int id, decimal newPrice)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Price.Edit");
            if (!auth.Succeeded)
            {
                return StatusCode(403, new { error = "Unauthorized: Dining.Price.Edit policy required." });
            }

            if (newPrice < 0) return BadRequest(new { error = "Price cannot be negative." });

            var item = await LoadFoodItemForCurrentPropertyAsync(id);
            if (item == null) return NotFound(new { error = "Dish not found." });

            var oldPrice = item.Price;
            item.Price = newPrice;
            await _context.SaveChangesAsync();

            await _auditService.LogAsync("FoodItem", item.Id.ToString(), "QuickPriceUpdate", User.Identity?.Name ?? "Admin",
                new { OldPrice = oldPrice, NewPrice = newPrice, DishName = item.Name });

            return Json(new { success = true, newPrice = item.Price, message = $"Price for '{item.Name}' updated to ₹{item.Price:N2}." });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleSoldOut(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Item.86");
            if (!auth.Succeeded)
            {
                return StatusCode(403, new { error = "Unauthorized: Dining.Item.86 policy required." });
            }

            var item = await LoadFoodItemForCurrentPropertyAsync(id);
            if (item == null) return NotFound(new { error = "Dish not found." });

            item.IsSoldOut = !item.IsSoldOut;
            await _context.SaveChangesAsync();

            var actionName = item.IsSoldOut ? "86d_SoldOut" : "Restored_From_86";
            await _auditService.LogAsync("FoodItem", item.Id.ToString(), actionName, User.Identity?.Name ?? "Admin",
                new { item.Name, IsSoldOut = item.IsSoldOut });

            return Json(new { 
                success = true, 
                isSoldOut = item.IsSoldOut, 
                message = item.IsSoldOut ? $"'{item.Name}' marked 86 / Sold Out." : $"'{item.Name}' restored to active kitchen inventory." 
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleAvailable(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Item.Edit");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Item.Edit policy required." });

            var item = await LoadFoodItemForCurrentPropertyAsync(id);
            if (item == null) return NotFound(new { error = "Dish not found." });

            item.IsAvailable = !item.IsAvailable;
            await _context.SaveChangesAsync();

            await _auditService.LogAsync("FoodItem", item.Id.ToString(), "AvailabilityToggled", User.Identity?.Name ?? "Admin",
                new { item.Name, item.IsAvailable });

            return Json(new { success = true, isAvailable = item.IsAvailable });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleArchived(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Item.Edit");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Item.Edit policy required." });

            var item = await LoadFoodItemForCurrentPropertyAsync(id);
            if (item == null) return NotFound(new { error = "Dish not found." });

            item.IsArchived = !item.IsArchived;
            if (item.IsArchived)
            {
                item.IsAvailable = false; // Archived items cannot be published
            }
            await _context.SaveChangesAsync();

            var actionName = item.IsArchived ? "Archived" : "Restored";
            await _auditService.LogAsync("FoodItem", item.Id.ToString(), actionName, User.Identity?.Name ?? "Admin",
                new { item.Name, item.IsArchived });

            return Json(new { success = true, isArchived = item.IsArchived, message = item.IsArchived ? $"'{item.Name}' archived." : $"'{item.Name}' restored to catalog." });
        }

        // ==========================================
        // 5. VENUE & SCHEDULE MANAGEMENT
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> SaveVenue(VenueUpsertDto? dto = null)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Venue.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Venue.Manage policy required." });

            if (dto == null)
            {
                if (Request?.HasFormContentType == true)
                {
                    var form = Request.Form;
                    dto = new VenueUpsertDto
                    {
                        Id = int.TryParse(form["Id"], out var id) ? id : 0,
                        PropertyId = int.TryParse(form["PropertyId"], out var pid) ? pid : 1,
                        Name = form["Name"].ToString(),
                        Code = form["Code"].ToString(),
                        VenueType = Enum.TryParse<DiningVenueType>(form["VenueType"], out var vt) ? vt : DiningVenueType.AllDayDining,
                        Cuisine = form["Cuisine"].ToString(),
                        Description = form["Description"].ToString(),
                        OpeningHoursDisplay = form["OpeningHoursDisplay"].ToString(),
                        DressCode = form["DressCode"].ToString(),
                        Extension = form["Extension"].ToString(),
                        ImagePath = form["ImagePath"].ToString(),
                        RemoveImage = bool.TryParse(form["RemoveImage"], out var rm) && rm,
                        IsActive = !bool.TryParse(form["IsActive"], out var act) || act,
                        SortOrder = int.TryParse(form["SortOrder"], out var so) ? so : 1,
                        ImageFile = Request.Form.Files["ImageFile"]
                    };
                }
                else if (Request?.Body != null)
                {
                    using var reader = new StreamReader(Request.Body);
                    var body = await reader.ReadToEndAsync();
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        dto = JsonSerializer.Deserialize<VenueUpsertDto>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }
                }
            }

            if (dto == null || string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Code))
            {
                return BadRequest(new { error = "Venue name and code are required." });
            }

            var ownedPropertyId = await GetCurrentPropertyIdAsync();
            var ownedProperty = await _context.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == ownedPropertyId);
            if (ownedProperty == null || (dto.Id > 0 && !await HttpContext.RequestServices.GetRequiredService<HotelOwnedResources>()
                .ValidateAsync([new("DiningVenue", dto.Id)], HotelAuthorizationScope.Property(ownedProperty.TenantId, ownedProperty.Id)))) return NotFound();

            string? uploadedVenueImage = null;
            if (dto.ImageFile != null && dto.ImageFile.Length > 0)
            {
                try
                {
                    uploadedVenueImage = UploadImage(dto.ImageFile, "venues");
                }
                catch (Exception ex)
                {
                    return BadRequest(new { error = ex.Message });
                }
            }

            string? targetImagePath = null;
            if (dto.RemoveImage)
            {
                targetImagePath = null;
            }
            else if (!string.IsNullOrWhiteSpace(uploadedVenueImage))
            {
                targetImagePath = uploadedVenueImage;
            }
            else if (!string.IsNullOrWhiteSpace(dto.ImagePath))
            {
                targetImagePath = dto.ImagePath.Trim();
            }

            if (dto.Id == 0)
            {
                var venue = new DiningVenue
                {
                    PropertyId = await GetCurrentPropertyIdAsync(),
                    Name = dto.Name.Trim(),
                    Code = dto.Code.Trim().ToUpperInvariant(),
                    VenueType = dto.VenueType,
                    Cuisine = string.IsNullOrWhiteSpace(dto.Cuisine) ? "Multi-Cuisine" : dto.Cuisine.Trim(),
                    Description = dto.Description?.Trim() ?? string.Empty,
                    OpeningHoursDisplay = dto.OpeningHoursDisplay?.Trim() ?? "07:00 - 23:00",
                    DressCode = dto.DressCode?.Trim() ?? "Smart Casual",
                    Extension = dto.Extension?.Trim() ?? string.Empty,
                    ImagePath = targetImagePath,
                    IsActive = dto.IsActive,
                    SortOrder = dto.SortOrder
                };

                var (err, created) = await _menuService.CreateVenueAsync(venue);
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("DiningVenue", created!.Id.ToString(), "Created", User.Identity?.Name ?? "Admin", created);
                return Json(new { success = true, venueId = created.Id, imagePath = created.ImagePath });
            }
            else
            {
                var venue = new DiningVenue
                {
                    Id = dto.Id,
                    PropertyId = await GetCurrentPropertyIdAsync(),
                    Name = dto.Name.Trim(),
                    Code = dto.Code.Trim().ToUpperInvariant(),
                    VenueType = dto.VenueType,
                    Cuisine = string.IsNullOrWhiteSpace(dto.Cuisine) ? "Multi-Cuisine" : dto.Cuisine.Trim(),
                    Description = dto.Description?.Trim() ?? string.Empty,
                    OpeningHoursDisplay = dto.OpeningHoursDisplay?.Trim() ?? "07:00 - 23:00",
                    DressCode = dto.DressCode?.Trim() ?? "Smart Casual",
                    Extension = dto.Extension?.Trim() ?? string.Empty,
                    ImagePath = targetImagePath,
                    IsActive = dto.IsActive,
                    SortOrder = dto.SortOrder
                };

                var (err, updated) = await _menuService.UpdateVenueAsync(venue, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("DiningVenue", updated!.Id.ToString(), "Updated", User.Identity?.Name ?? "Admin", updated);
                return Json(new { success = true, venueId = updated.Id, imagePath = updated.ImagePath });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleVenueActive(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Venue.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Venue.Manage policy required." });

            var success = await _menuService.ToggleVenueActiveAsync(id, await GetCurrentPropertyIdAsync());
            return Json(new { success });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> SaveVenueSchedule([FromBody] VenueScheduleUpsertDto dto)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Venue.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Venue.Manage policy required." });

            var schedule = new VenueOperatingSchedule
            {
                Id = dto.Id,
                VenueId = dto.VenueId,
                DayOfWeek = dto.DayOfWeek,
                OpeningTime = dto.OpeningTime,
                ClosingTime = dto.ClosingTime,
                LastOrderTime = dto.LastOrderTime,
                Is24Hours = dto.Is24Hours,
                IsClosed = dto.IsClosed,
                TemporaryClosureReason = dto.TemporaryClosureReason?.Trim() ?? string.Empty
            };

            var (err, saved) = await _menuService.SaveVenueScheduleAsync(schedule, await GetCurrentPropertyIdAsync());
            if (err != null) return BadRequest(new { error = err });

            await _auditService.LogAsync("VenueOperatingSchedule", saved!.Id.ToString(), "Saved", User.Identity?.Name ?? "Admin", saved);
            return Json(new { success = true, scheduleId = saved.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> DeleteVenueSchedule(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Venue.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Venue.Manage policy required." });

            var success = await _menuService.DeleteVenueScheduleAsync(id, await GetCurrentPropertyIdAsync());
            return Json(new { success });
        }

        // ==========================================
        // 6. MENU & CATEGORY MANAGEMENT
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> SaveMenu([FromBody] MenuUpsertDto dto)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Menu.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Menu.Manage policy required." });

            if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest(new { error = "Menu name is required." });

            if (dto.Id == 0)
            {
                var menu = new DiningMenu
                {
                    VenueId = dto.VenueId,
                    Name = dto.Name.Trim(),
                    MealPeriod = string.IsNullOrWhiteSpace(dto.MealPeriod) ? "All Day" : dto.MealPeriod.Trim(),
                    IsActive = dto.IsActive,
                    SortOrder = dto.SortOrder
                };

                var (err, created) = await _menuService.CreateMenuAsync(menu, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("DiningMenu", created!.Id.ToString(), "Created", User.Identity?.Name ?? "Admin", created);
                return Json(new { success = true, menuId = created.Id });
            }
            else
            {
                var menu = new DiningMenu
                {
                    Id = dto.Id,
                    VenueId = dto.VenueId,
                    Name = dto.Name.Trim(),
                    MealPeriod = string.IsNullOrWhiteSpace(dto.MealPeriod) ? "All Day" : dto.MealPeriod.Trim(),
                    IsActive = dto.IsActive,
                    SortOrder = dto.SortOrder
                };

                var (err, updated) = await _menuService.UpdateMenuAsync(menu, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("DiningMenu", updated!.Id.ToString(), "Updated", User.Identity?.Name ?? "Admin", updated);
                return Json(new { success = true, menuId = updated.Id });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleMenuActive(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Menu.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Menu.Manage policy required." });

            var success = await _menuService.ToggleMenuActiveAsync(id, await GetCurrentPropertyIdAsync());
            return Json(new { success });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> SaveCategory([FromBody] CategoryUpsertDto dto)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Menu.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Menu.Manage policy required." });

            if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest(new { error = "Category name is required." });

            if (dto.Id == 0)
            {
                var category = new MenuCategory
                {
                    MenuId = dto.MenuId,
                    Name = dto.Name.Trim(),
                    Description = dto.Description?.Trim() ?? string.Empty,
                    SortOrder = dto.SortOrder,
                    IsActive = dto.IsActive
                };

                var (err, created) = await _menuService.CreateCategoryAsync(category, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("MenuCategory", created!.Id.ToString(), "Created", User.Identity?.Name ?? "Admin", created);
                return Json(new { success = true, categoryId = created.Id });
            }
            else
            {
                var category = new MenuCategory
                {
                    Id = dto.Id,
                    MenuId = dto.MenuId,
                    Name = dto.Name.Trim(),
                    Description = dto.Description?.Trim() ?? string.Empty,
                    SortOrder = dto.SortOrder,
                    IsActive = dto.IsActive
                };

                var (err, updated) = await _menuService.UpdateCategoryAsync(category, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });

                await _auditService.LogAsync("MenuCategory", updated!.Id.ToString(), "Updated", User.Identity?.Name ?? "Admin", updated);
                return Json(new { success = true, categoryId = updated.Id });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ToggleCategoryActive(int id)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Menu.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Menu.Manage policy required." });

            var success = await _menuService.ToggleCategoryActiveAsync(id, await GetCurrentPropertyIdAsync());
            return Json(new { success });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> ReorderCategories(int menuId, [FromBody] List<int> categoryIds)
        {
            var auth = await _authorizationService.AuthorizeAsync(User, "Dining.Menu.Manage");
            if (!auth.Succeeded) return StatusCode(403, new { error = "Unauthorized: Dining.Menu.Manage policy required." });

            if (categoryIds == null || !categoryIds.Any()) return BadRequest(new { error = "No category sequence provided." });

            var success = await _menuService.ReorderCategoriesAsync(menuId, categoryIds.ToArray(), await GetCurrentPropertyIdAsync());
            return Json(new { success });
        }

        // ==========================================
        // 7. IMAGE UPLOAD HELPER
        // ==========================================
        private string UploadImage(IFormFile? file, string subfolder = "food")
        {
            if (file == null || file.Length == 0) return string.Empty;

            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
            {
                throw new InvalidOperationException("Invalid image format. Permitted formats: JPG, JPEG, PNG, WEBP.");
            }

            if (file.Length > 10 * 1024 * 1024)
            {
                throw new InvalidOperationException("Image file size exceeds maximum permitted limit of 10MB.");
            }

            var safeSubfolder = subfolder.Equals("venues", StringComparison.OrdinalIgnoreCase) ? "venues" : "food";
            var uploadFolder = Path.Combine(_webHostEnvironment.WebRootPath, "uploads", safeSubfolder);
            Directory.CreateDirectory(uploadFolder);

            var fileName = $"{Guid.NewGuid():N}{extension}";
            var filePath = Path.Combine(uploadFolder, fileName);

            using var stream = new FileStream(filePath, FileMode.Create);
            file.CopyTo(stream);

            return $"/uploads/{safeSubfolder}/{fileName}";
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext == null)
            {
                throw new HotelScopeUnavailableException();
            }

            var context = await _tenantContext.GetCurrentAsync();
            return context.PropertyId;
        }

        private async Task<FoodItem?> LoadFoodItemForCurrentPropertyAsync(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            return await _context.FoodItems.FirstOrDefaultAsync(i =>
                i.Id == id &&
                ((!i.VenueId.HasValue && !i.MenuId.HasValue && !i.CategoryId.HasValue && propertyId == 1) ||
                 (i.VenueId.HasValue && _context.DiningVenues.Any(v => v.Id == i.VenueId.Value && v.PropertyId == propertyId)) ||
                 (i.MenuId.HasValue && _context.DiningMenus.Any(m => m.Id == i.MenuId.Value && m.Venue != null && m.Venue.PropertyId == propertyId)) ||
                 (i.CategoryId.HasValue && _context.MenuCategories.Any(c => c.Id == i.CategoryId.Value && c.Menu != null && c.Menu.Venue != null && c.Menu.Venue.PropertyId == propertyId))));
        }

        // ==========================================
        // 8. BACKWARD COMPATIBLE LEGACY ROUTES
        // ==========================================
        [HttpGet]
        public IActionResult Create() => RedirectToAction(nameof(Index), new { action = "new" });

        [HttpGet]
        public IActionResult Edit(int id) => RedirectToAction(nameof(Index), new { editId = id });
    }
}
