using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
public class PropertySetupController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    UserManager<ApplicationUsers> userManager,
    PropertyReadinessEvaluator readinessEvaluator,
    PropertyConfigurationService configService,
    HotelAuditService auditService,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    IAutomationEngine? automationEngine = null,
    IOptions<CashfreeOptions>? cashfreeOptions = null,
    ILogger<PropertySetupController>? logger = null) : Controller
{
    private async Task<(bool Allowed, HotelProperty? Property, string? Reason)> CanUserConfigurePropertyAsync(int propertyId)
    {
        var property = await db.HotelProperties.Include(p => p.Tenant).FirstOrDefaultAsync(p => p.Id == propertyId);
        if (property == null) return (false, null, "Property not found.");
        var allowed = await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
            .HasAsync(User, HotelPermissions.PropertyConfigure,
                HotelAuthorizationScope.Property(property.TenantId, property.Id), HttpContext.RequestAborted);
        return allowed ? (true, property, null) : (false, null, "Property access denied.");
    }

    private async Task<List<HotelProperty>> GetAuthorizedPropertiesForCallerAsync()
    {
        if (!HotelAuthorizationRules.TryActor(User, out var actor)) return new();
        var snapshot = await HttpContext.RequestServices.GetRequiredService<IHotelAuthorizationSource>().ReadAsync(User, HttpContext.RequestAborted);
        if (snapshot.ActorId != actor) return new();
        var ids = snapshot.Properties.Where(p => HotelAuthorizationRules.Has(snapshot, HotelPermissions.PropertyConfigure,
            HotelAuthorizationScope.Property(p.OrganizationId, p.Id))).Select(p => p.Id).ToArray();
        return await db.HotelProperties.AsNoTracking().Include(p => p.Tenant).Where(p => ids.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync();
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? propertyId, int step = 1)
    {
        if (propertyId.HasValue && propertyId.Value > 0)
        {
            var (isAllowed, prop, _) = await CanUserConfigurePropertyAsync(propertyId.Value);
            if (!isAllowed || prop == null)
            {
                return Forbid();
            }
        }

        var authorizedProps = await GetAuthorizedPropertiesForCallerAsync();
        if (authorizedProps.Count == 0)
        {
            TempData["ErrorMessage"] = "You have no properties assigned to configure.";
            return RedirectToAction("Index", "Dashboard");
        }

        int targetPropertyId;
        if (propertyId.HasValue && propertyId.Value > 0)
        {
            targetPropertyId = propertyId.Value;
        }
        else
        {
            var ctx = await tenantContext.GetCurrentAsync();
            if (ctx.PropertyId > 0 && authorizedProps.Any(p => p.Id == ctx.PropertyId))
            {
                targetPropertyId = ctx.PropertyId;
            }
            else
            {
                targetPropertyId = authorizedProps[0].Id;
            }
        }

        var (allowed, property, reason) = await CanUserConfigurePropertyAsync(targetPropertyId);
        if (!allowed || property == null)
        {
            return Forbid();
        }

        // Ensure baseline profile exists
        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == targetPropertyId);
        if (profile == null)
        {
            profile = new CompanyProfile
            {
                PropertyId = targetPropertyId,
                HotelName = property.Name,
                Address = "Property address pending configuration in setup wizard",
                City = "Pending",
                State = "Pending",
                Country = "India",
                CheckInTime = "14:00",
                CheckOutTime = "11:00",
                InvoicePrefix = "INV"
            };
            db.CompanyProfiles.Add(profile);
            await db.SaveChangesAsync();
        }

        var features = await configService.GetSettingsAsync(targetPropertyId);
        var categories = await db.RoomCategories.Where(c => c.PropertyId == targetPropertyId).OrderBy(c => c.CategoryName).ToListAsync();
        var rooms = await db.Room.Include(r => r.RoomCategory).Where(r => r.PropertyId == targetPropertyId).OrderBy(r => r.Name).ToListAsync();
        var venues = await db.DiningVenues.Where(v => v.PropertyId == targetPropertyId).OrderBy(v => v.SortOrder).ToListAsync();
        var tables = await db.DiningTables.Include(t => t.DiningVenue).Where(t => t.PropertyId == targetPropertyId).OrderBy(t => t.TableCode).ToListAsync();
        var spaRooms = await db.SpaTreatmentRooms.Where(r => r.PropertyId == targetPropertyId).OrderBy(r => r.RoomName).ToListAsync();
        var spaTherapists = await db.SpaTherapists.Where(t => t.PropertyId == targetPropertyId).OrderBy(t => t.Name).ToListAsync();
        var memberships = await db.UserPropertyAccesses.Include(m => m.Property).Where(m => m.PropertyId == targetPropertyId).ToListAsync();
        var availableUsers = await db.Users.Where(u => u.TenantId == property.TenantId && u.status != "0").OrderBy(u => u.UserName).ToListAsync();

        var readiness = await readinessEvaluator.EvaluateAsync(targetPropertyId);

        // Providers status
        var cfOpts = cashfreeOptions?.Value;
        var cfStatus = cfOpts?.Enabled == true
            ? (string.Equals(cfOpts.Environment, "production", StringComparison.OrdinalIgnoreCase) ? "Live Configured" : "Sandbox Configured")
            : "Not Configured (Non-live safe)";

        var emailHost = configuration["Smtp:Host"];
        var emailStatus = !string.IsNullOrWhiteSpace(emailHost) ? "Configured (Platform-managed)" : "Not Configured";

        var waEnabled = string.Equals(configuration["Automation:WhatsApp:Enabled"], "true", StringComparison.OrdinalIgnoreCase);
        var waPhoneId = configuration["Automation:WhatsApp:PhoneNumberId"];
        var waStatus = (waEnabled && !string.IsNullOrWhiteSpace(waPhoneId)) ? "Configured (Meta Cloud API)" : "Not Configured";

        var model = new PropertySetupWizardViewModel
        {
            Property = property,
            Tenant = property.Tenant ?? new Tenant { Name = "Tenant" },
            AuthorizedProperties = authorizedProps,
            ActiveStep = Math.Clamp(step, 1, 13),
            Profile = profile,
            Features = features,
            Categories = categories,
            Rooms = rooms,
            Venues = venues,
            Tables = tables,
            SpaRooms = spaRooms,
            SpaTherapists = spaTherapists,
            StaffMemberships = memberships,
            AvailableTenantUsers = availableUsers,
            Readiness = readiness,
            CashfreeStatus = cfStatus,
            EmailStatus = emailStatus,
            WhatsAppStatus = waStatus
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveIdentity(
        int propertyId,
        string hotelName,
        string? propertyCode,
        string address,
        string? district,
        string? city,
        string? state,
        string? country,
        string? pincode,
        string? contactNo,
        string? email,
        string? web,
        string? timezone,
        string? currency,
        int nextStep = 2)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        hotelName = (hotelName ?? string.Empty).Trim();
        address = (address ?? string.Empty).Trim();
        city = (city ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(hotelName) || string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(city))
        {
            TempData["ErrorMessage"] = "Hotel name, address, and city are mandatory fields.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 1 });
        }

        if (!PropertyWebsiteUrlValidator.TryNormalize(web, out var normalizedWebsiteUrl, out var websiteError))
        {
            TempData["ErrorMessage"] = websiteError;
            return RedirectToAction(nameof(Index), new { propertyId, step = 1 });
        }

        var isSharannFlagship = propertyId == 1
            || string.Equals(property.PropertyCode, "SHARANN-PALACE", StringComparison.OrdinalIgnoreCase);

        if (isSharannFlagship)
        {
            hotelName = "Sharann Luxury Palace";
            propertyCode = "SHARANN-PALACE";
            property.Name = hotelName;
        }
        else
        {
            // Update HotelProperty name if changed
            if (!string.IsNullOrWhiteSpace(hotelName) && property.Name != hotelName)
            {
                property.Name = hotelName;
            }

            if (!string.IsNullOrWhiteSpace(propertyCode))
            {
                propertyCode = propertyCode.Trim().ToUpperInvariant();
                if (property.PropertyCode != propertyCode && !await db.HotelProperties.AnyAsync(p => p.Id != propertyId && p.PropertyCode == propertyCode))
                {
                    property.PropertyCode = propertyCode;
                }
            }
        }

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        if (profile == null)
        {
            profile = new CompanyProfile { PropertyId = propertyId };
            db.CompanyProfiles.Add(profile);
        }

        profile.HotelName = hotelName;
        profile.Address = address;
        profile.District = district?.Trim() ?? string.Empty;
        profile.City = city;
        profile.State = state?.Trim() ?? string.Empty;
        profile.Country = string.IsNullOrWhiteSpace(country) ? "India" : country.Trim();
        profile.Pincode = pincode?.Trim() ?? string.Empty;
        profile.ContactNo = contactNo?.Trim() ?? string.Empty;
        profile.Email = email?.Trim() ?? string.Empty;
        profile.Web = normalizedWebsiteUrl;
        profile.Timezone = string.IsNullOrWhiteSpace(timezone) ? "Asia/Kolkata" : timezone.Trim();
        profile.Currency = string.IsNullOrWhiteSpace(currency) ? "INR" : currency.Trim().ToUpperInvariant();

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HotelProperty),
            propertyId.ToString(),
            HotelAuditActions.PropertyConfigured,
            User.Identity?.Name ?? "Admin",
            new { Step = "Identity", HotelName = hotelName, City = city });

        TempData["SuccessMessage"] = "Property identity updated successfully.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveLegalTax(
        int propertyId,
        string? legalName,
        string? address,
        string? gstNo,
        string? panNo,
        string? regdNo,
        decimal roomStandardRate,
        decimal roomLuxuryRate,
        decimal luxuryThreshold,
        decimal foodRate,
        decimal serviceRate,
        int nextStep = 3)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        if (profile == null)
        {
            profile = new CompanyProfile { PropertyId = propertyId, HotelName = property.Name, Address = address ?? string.Empty };
            db.CompanyProfiles.Add(profile);
        }

        profile.LegalName = legalName?.Trim();
        if (!string.IsNullOrWhiteSpace(address)) profile.Address = address.Trim();
        profile.GstNo = gstNo?.Trim();
        profile.PanNo = panNo?.Trim();
        profile.RegdNo = regdNo?.Trim();

        profile.RoomStandardTaxRate = roomStandardRate >= 0 ? roomStandardRate : 12.0m;
        profile.RoomLuxuryTaxRate = roomLuxuryRate >= 0 ? roomLuxuryRate : 18.0m;
        profile.LuxuryTaxThreshold = luxuryThreshold > 0 ? luxuryThreshold : 7500.0m;
        profile.FoodTaxRate = foodRate >= 0 ? foodRate : 5.0m;
        profile.ServiceTaxRate = serviceRate >= 0 ? serviceRate : 18.0m;

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HotelProperty),
            propertyId.ToString(),
            HotelAuditActions.PropertyConfigured,
            User.Identity?.Name ?? "Admin",
            new { Step = "LegalTax", GstNo = gstNo, PanNo = panNo, RoomStandardTax = roomStandardRate });

        TempData["SuccessMessage"] = "Legal and tax settings saved.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveBranding(int propertyId, string? logoPath, IFormFile? logoFile, int nextStep = 4)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        if (profile == null)
        {
            profile = new CompanyProfile { PropertyId = propertyId, HotelName = property.Name, Address = "Default" };
            db.CompanyProfiles.Add(profile);
        }

        if (logoFile != null && logoFile.Length > 0)
        {
            var ext = Path.GetExtension(logoFile.FileName).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".svg" or ".webp")
            {
                var uploadsDir = Path.Combine(environment.WebRootPath, "uploads", "brand");
                Directory.CreateDirectory(uploadsDir);
                var fileName = $"property_{propertyId}_logo_{DateTime.UtcNow.Ticks}{ext}";
                var filePath = Path.Combine(uploadsDir, fileName);
                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await logoFile.CopyToAsync(stream);
                }
                profile.LogoPath = $"/uploads/brand/{fileName}";
            }
        }
        else if (!string.IsNullOrWhiteSpace(logoPath))
        {
            profile.LogoPath = logoPath.Trim();
        }

        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = "Property branding updated.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveStayPolicies(int propertyId, string checkInTime, string checkOutTime, int nextStep = 5)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        checkInTime = (checkInTime ?? string.Empty).Trim();
        checkOutTime = (checkOutTime ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(checkInTime) || string.IsNullOrWhiteSpace(checkOutTime))
        {
            TempData["ErrorMessage"] = "Check-in and check-out times must be specified.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 4 });
        }

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        if (profile == null)
        {
            profile = new CompanyProfile { PropertyId = propertyId, HotelName = property.Name, Address = "Default" };
            db.CompanyProfiles.Add(profile);
        }

        profile.CheckInTime = checkInTime;
        profile.CheckOutTime = checkOutTime;
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = "Stay policies updated.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateRoomCategory(
        int propertyId,
        string categoryName,
        string shortCode,
        decimal basePrice,
        int standardOccupancy = 2,
        string bedType = "King Bed",
        string description = "")
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        categoryName = (categoryName ?? string.Empty).Trim();
        shortCode = (shortCode ?? string.Empty).Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(categoryName) || string.IsNullOrWhiteSpace(shortCode))
        {
            TempData["ErrorMessage"] = "Category name and short code are required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        if (await db.RoomCategories.AnyAsync(c => c.PropertyId == propertyId && c.ShortCode == shortCode))
        {
            TempData["ErrorMessage"] = $"A room category with code '{shortCode}' already exists for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        var category = new RoomCategory
        {
            PropertyId = propertyId,
            CategoryName = categoryName,
            ShortCode = shortCode,
            BasePrice = basePrice > 0 ? basePrice : 5000m,
            StandardOccupancy = standardOccupancy > 0 ? standardOccupancy : 2,
            BedType = string.IsNullOrWhiteSpace(bedType) ? "King Bed" : bedType.Trim(),
            Description = description?.Trim() ?? string.Empty,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(RoomCategory),
            category.Id.ToString(),
            HotelAuditActions.PropertyInventoryUpdated,
            User.Identity?.Name ?? "Admin",
            new { Category = categoryName, ShortCode = shortCode, PropertyId = propertyId });

        TempData["SuccessMessage"] = $"Room category '{categoryName}' created.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.RoomCategory, "roomCategoryId", ExpectedPropertyArgument = "propertyId")]
    public async Task<IActionResult> CreateRoom(
        int propertyId,
        string roomNumber,
        int roomCategoryId,
        int floor,
        string bedType = "King",
        int price = 5000,
        int extension = 101)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        roomNumber = (roomNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(roomNumber))
        {
            TempData["ErrorMessage"] = "Room number is required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        // Validate category belongs to this property
        var category = await db.RoomCategories.FirstOrDefaultAsync(c => c.Id == roomCategoryId && c.PropertyId == propertyId);
        if (category == null)
        {
            TempData["ErrorMessage"] = "Invalid room category for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        if (await db.Room.AnyAsync(r => r.PropertyId == propertyId && r.Name == roomNumber))
        {
            TempData["ErrorMessage"] = $"Room '{roomNumber}' already exists for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        var room = new Room
        {
            PropertyId = propertyId,
            Name = roomNumber,
            RoomCategoryId = roomCategoryId,
            RoomType = category.CategoryName,
            Floor = floor,
            BedType = string.IsNullOrWhiteSpace(bedType) ? category.BedType : bedType.Trim(),
            Price = price > 0 ? price : (int)category.BasePrice,
            Occupancy = category.StandardOccupancy,
            Adult = category.StandardOccupancy,
            Extension = extension,
            Status = 1, // Active
            QrKeyVersion = 1,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            CreatedBy = User.Identity?.Name ?? "Admin"
        };

        db.Room.Add(room);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(Room),
            room.ID.ToString(),
            HotelAuditActions.PropertyInventoryUpdated,
            User.Identity?.Name ?? "Admin",
            new { RoomNumber = roomNumber, PropertyId = propertyId, Category = category.CategoryName });

        TempData["SuccessMessage"] = $"Room '{roomNumber}' created successfully.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.RoomCategory, "roomCategoryId", ExpectedPropertyArgument = "propertyId")]
    public async Task<IActionResult> BulkCreateRooms(
        int propertyId,
        int roomCategoryId,
        int floor,
        int startNumber,
        int endNumber,
        string? prefix = null,
        string bedType = "King",
        int price = 5000,
        int baseExtension = 100)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var category = await db.RoomCategories.FirstOrDefaultAsync(c => c.Id == roomCategoryId && c.PropertyId == propertyId);
        if (category == null)
        {
            TempData["ErrorMessage"] = "Invalid room category for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        if (startNumber > endNumber || (endNumber - startNumber) > 100)
        {
            TempData["ErrorMessage"] = "Invalid room range. Maximum 100 rooms per bulk batch.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
        }

        var createdCount = 0;
        var skippedCount = 0;

        for (int num = startNumber; num <= endNumber; num++)
        {
            var roomNum = string.IsNullOrWhiteSpace(prefix) ? num.ToString() : $"{prefix.Trim()}{num}";
            if (await db.Room.AnyAsync(r => r.PropertyId == propertyId && r.Name == roomNum))
            {
                skippedCount++;
                continue;
            }

            var room = new Room
            {
                PropertyId = propertyId,
                Name = roomNum,
                RoomCategoryId = roomCategoryId,
                RoomType = category.CategoryName,
                Floor = floor,
                BedType = string.IsNullOrWhiteSpace(bedType) ? category.BedType : bedType.Trim(),
                Price = price > 0 ? price : (int)category.BasePrice,
                Occupancy = category.StandardOccupancy,
                Adult = category.StandardOccupancy,
                Extension = baseExtension + (num - startNumber),
                Status = 1,
                QrKeyVersion = 1,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                CreatedBy = User.Identity?.Name ?? "Admin"
            };

            db.Room.Add(room);
            createdCount++;
        }

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(Room),
            $"{propertyId}-bulk-{startNumber}-{endNumber}",
            HotelAuditActions.PropertyInventoryUpdated,
            User.Identity?.Name ?? "Admin",
            new { BulkRange = $"{startNumber} to {endNumber}", Created = createdCount, Skipped = skippedCount, PropertyId = propertyId });

        TempData["SuccessMessage"] = $"Bulk room creation complete: {createdCount} room(s) added, {skippedCount} skipped (already existed).";
        return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Room, "roomId", ExpectedPropertyArgument = "propertyId")]
    public async Task<IActionResult> ToggleRoomStatus(int propertyId, int roomId)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == roomId && r.PropertyId == propertyId);
        if (room == null) return NotFound();

        room.Status = room.Status == 1 ? 2 : 1; // 1 = Active, 2 = Inactive
        room.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Room {room.Name} status changed to {(room.Status == 1 ? "Active" : "Inactive")}.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 5 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveModules(int propertyId, PropertyFeatureSettings model, int nextStep = 7)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var settings = await configService.GetSettingsAsync(propertyId);
        settings.PropertyName = property.Name;

        // Only update switches displayed in this step. Other capabilities are
        // managed in Property Settings and must survive a wizard save.
        settings.EnableGuestRequests = model.EnableGuestRequests;
        settings.EnableConcierge = model.EnableConcierge;
        settings.EnableBellDesk = model.EnableBellDesk;
        settings.EnableLaundryService = model.EnableLaundryService;
        settings.EnableMinibar = model.EnableMinibar;
        settings.EnableRoomService = model.EnableRoomService;
        settings.EnableRestaurantPos = model.EnableRestaurantPos;
        settings.EnableTransportService = model.EnableTransportService;
        settings.EnableWakeUpCalls = model.EnableWakeUpCalls;
        settings.EnableValetParking = model.EnableValetParking;
        settings.EnableSpaModule = model.EnableSpaModule;
        settings.EnableSalonModule = model.EnableSalonModule;

        await configService.UpdateSettingsAsync(settings, User.Identity?.Name ?? "Admin");

        await auditService.LogAsync(
            nameof(HotelProperty),
            propertyId.ToString(),
            HotelAuditActions.PropertyConfigured,
            User.Identity?.Name ?? "Admin",
            new { Step = "Modules", Dining = settings.EnableRestaurantPos, Spa = settings.EnableSpaModule, Valet = settings.EnableValetParking });

        TempData["SuccessMessage"] = "Property modular capability settings saved.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateDiningVenue(
        int propertyId,
        string name,
        string code,
        DiningVenueType venueType,
        string cuisine = "Multi-Cuisine",
        string openingHours = "06:00 - 23:00",
        string dressCode = "Smart Casual",
        string extension = "")
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        name = (name ?? string.Empty).Trim();
        code = (code ?? string.Empty).Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code))
        {
            TempData["ErrorMessage"] = "Venue name and unique code are required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
        }

        if (await db.DiningVenues.AnyAsync(v => v.PropertyId == propertyId && v.Code == code))
        {
            TempData["ErrorMessage"] = $"A dining venue with code '{code}' already exists for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
        }

        var venue = new DiningVenue
        {
            PropertyId = propertyId,
            Name = name,
            Code = code,
            VenueType = venueType,
            Cuisine = string.IsNullOrWhiteSpace(cuisine) ? "Multi-Cuisine" : cuisine.Trim(),
            OpeningHoursDisplay = string.IsNullOrWhiteSpace(openingHours) ? "06:00 - 23:00" : openingHours.Trim(),
            DressCode = string.IsNullOrWhiteSpace(dressCode) ? "Smart Casual" : dressCode.Trim(),
            Extension = extension?.Trim() ?? string.Empty,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        db.DiningVenues.Add(venue);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Dining venue '{name}' ({code}) created.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> ToggleDiningVenue(int propertyId, int venueId)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var venue = await db.DiningVenues.FirstOrDefaultAsync(v => v.Id == venueId && v.PropertyId == propertyId);
        if (venue == null) return NotFound();

        venue.IsActive = !venue.IsActive;
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Venue '{venue.Name}' is now {(venue.IsActive ? "Active" : "Inactive")}.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateDiningTable(int propertyId, int venueId, string tableCode, string displayName)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var venue = await db.DiningVenues.FirstOrDefaultAsync(v => v.Id == venueId && v.PropertyId == propertyId);
        if (venue == null)
        {
            TempData["ErrorMessage"] = "Dining venue not found for this property.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
        }

        tableCode = (tableCode ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(tableCode))
        {
            TempData["ErrorMessage"] = "Table code is required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
        }

        if (await db.DiningTables.AnyAsync(t => t.PropertyId == propertyId && t.DiningVenueId == venueId && t.TableCode == tableCode))
        {
            TempData["ErrorMessage"] = $"Table '{tableCode}' already exists in venue '{venue.Name}'.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
        }

        var table = new DiningTable
        {
            PropertyId = propertyId,
            DiningVenueId = venueId,
            TableCode = tableCode,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? $"Table {tableCode}" : displayName.Trim(),
            IsEnabled = true,
            QrKeyVersion = 1,
            CreatedAt = DateTime.UtcNow
        };

        db.DiningTables.Add(table);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Table '{table.DisplayName}' added to '{venue.Name}'.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 7 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateSpaRoom(int propertyId, string roomName, int capacity = 1)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        roomName = (roomName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(roomName))
        {
            TempData["ErrorMessage"] = "Spa treatment room name is required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 8 });
        }

        var room = new SpaTreatmentRoom
        {
            PropertyId = propertyId,
            RoomName = roomName,
            Capacity = capacity > 0 ? capacity : 1,
            Status = "Active"
        };

        db.SpaTreatmentRooms.Add(room);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Spa treatment room '{roomName}' created.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 8 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateSpaTherapist(int propertyId, string name, string specialization = "General")
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["ErrorMessage"] = "Therapist name is required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 8 });
        }

        var therapist = new SpaTherapist
        {
            PropertyId = propertyId,
            Name = name,
            Specialization = string.IsNullOrWhiteSpace(specialization) ? "General" : specialization.Trim(),
            IsActive = true
        };

        db.SpaTherapists.Add(therapist);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Spa therapist '{name}' created.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 8 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveFinance(int propertyId, string invoicePrefix, int nextStep = 10)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        invoicePrefix = (invoicePrefix ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(invoicePrefix))
        {
            TempData["ErrorMessage"] = "Invoice prefix is required.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 9 });
        }

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
        if (profile == null)
        {
            profile = new CompanyProfile { PropertyId = propertyId, HotelName = property.Name, Address = "Default" };
            db.CompanyProfiles.Add(profile);
        }

        profile.InvoicePrefix = invoicePrefix;
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(HotelProperty),
            propertyId.ToString(),
            HotelAuditActions.PropertyConfigured,
            User.Identity?.Name ?? "Admin",
            new { Step = "Finance", InvoicePrefix = invoicePrefix });

        TempData["SuccessMessage"] = "Finance and invoice numbering configuration saved.";
        return RedirectToAction(nameof(Index), new { propertyId, step = nextStep });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,Admin,OrganizationAdmin")]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "propertyId")]
    [HotelStaffMutation("userId", null, "accessRole", PropertyArgument = "propertyId", MembershipOnly = true)]
    public async Task<IActionResult> AssignStaff(int propertyId, string userId, string accessRole)
    {
        if (!User.IsInRole("SharannOSSuperAdmin") && !User.IsInRole("ClientAdmin")
            && !User.IsInRole("TenantAdmin") && !User.IsInRole("Admin")) return Forbid();
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var user = await userManager.FindByIdAsync(userId);
        if (user == null)
        {
            TempData["ErrorMessage"] = "User not found.";
            return RedirectToAction(nameof(Index), new { propertyId, step = 11 });
        }

        if (user.TenantId != property.TenantId ||
            (accessRole != UserPropertyAccessRole.Staff && accessRole != UserPropertyAccessRole.PropertyManager
                && accessRole != UserPropertyAccessRole.ClientAdmin))
        {
            return Forbid();
        }

        if (accessRole == UserPropertyAccessRole.ClientAdmin && !User.IsInRole("SharannOSSuperAdmin")
            && !User.IsInRole("ClientAdmin") && !User.IsInRole("TenantAdmin")) return Forbid();

        var normalizedRole = accessRole is UserPropertyAccessRole.ClientAdmin or UserPropertyAccessRole.PropertyManager
            ? accessRole
            : UserPropertyAccessRole.Staff;

        var access = await db.UserPropertyAccesses.FirstOrDefaultAsync(a => a.UserId == userId && a.PropertyId == propertyId);
        if (access == null)
        {
            access = new UserPropertyAccess
            {
                UserId = userId,
                TenantId = property.TenantId,
                PropertyId = propertyId,
                AccessRole = normalizedRole,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.UserPropertyAccesses.Add(access);
        }
        else
        {
            access.AccessRole = normalizedRole;
            access.IsActive = true;
        }

        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"User '{user.UserName}' assigned to '{property.Name}' as {normalizedRole}.";
        return RedirectToAction(nameof(Index), new { propertyId, step = 11 });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.PropertyConfigure, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> ActivateProperty(int propertyId)
    {
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        if (property.Status is not (TenantStatus.Draft or TenantStatus.SetupRequired) ||
            property.Tenant?.Status != TenantStatus.Active)
        {
            return Forbid();
        }

        var readiness = await readinessEvaluator.EvaluateAsync(propertyId);
        if (!readiness.IsReadyForActivation)
        {
            var blockers = readiness.Items.Where(i => i.IsBlocker && i.Status != ReadinessStatus.Ready).Select(i => i.Message);
            TempData["ErrorMessage"] = $"Cannot activate property: {string.Join(" | ", blockers)}";
            return RedirectToAction(nameof(Index), new { propertyId, step = 12 });
        }

        property.Status = TenantStatus.Active;
        await db.SaveChangesAsync();

        // Initialize safe property-scoped default automation rules if not present
        if (automationEngine != null)
        {
            try
            {
                await automationEngine.EnsureDefaultRulesAsync(propertyId);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Default automation rules initialization warning for Property {PropertyId}", propertyId);
            }
        }

        await auditService.LogAsync(
            nameof(HotelProperty),
            propertyId.ToString(),
            HotelAuditActions.PropertyActivated,
            User.Identity?.Name ?? "Admin",
            new { Status = TenantStatus.Active, ActivatedAt = DateTime.UtcNow });

        TempData["SuccessMessage"] = $"Property '{property.Name}' is now ACTIVE and operational!";
        return RedirectToAction(nameof(Index), new { propertyId, step = 13 });
    }
}
