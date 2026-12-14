using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin")]
[HotelScopedEndpoint(HotelPermissions.PlatformManage, HotelEndpointTarget.Platform)]
public class SharannOSSuperAdminController(
    ApplicationDbContext db,
    UserManager<ApplicationUsers> userManager,
    RoleManager<IdentityRole>? roleManager = null) : Controller
{
    public async Task<IActionResult> Index()
    {
        var tenants = await db.Tenants.AsNoTracking()
            .OrderBy(t => t.Name)
            .ToListAsync();

        var properties = await db.HotelProperties.AsNoTracking()
            .Include(p => p.Tenant)
            .OrderBy(p => p.Tenant!.Name)
            .ThenBy(p => p.Name)
            .ToListAsync();

        var clientAdmins = await db.Users.AsNoTracking()
            .Where(u => u.TenantId.HasValue)
            .OrderBy(u => u.UserName)
            .ToListAsync();

        var summaryItems = tenants.Select(t => new TenantSummaryItem
        {
            Tenant = t,
            PropertyCount = properties.Count(p => p.TenantId == t.Id),
            Properties = properties.Where(p => p.TenantId == t.Id).ToList(),
            ClientAdmins = clientAdmins.Where(u => u.TenantId == t.Id).ToList()
        }).ToList();

        ViewBag.Properties = properties;
        ViewBag.ClientAdmins = clientAdmins;
        ViewBag.TenantSummaries = summaryItems;

        return View(tenants);
    }

    public async Task<IActionResult> Details(int id)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null)
        {
            return NotFound();
        }

        var properties = await db.HotelProperties.AsNoTracking()
            .Where(p => p.TenantId == id)
            .OrderBy(p => p.Name)
            .ToListAsync();

        var clientAdmins = await db.Users.AsNoTracking()
            .Where(u => u.TenantId == id)
            .OrderBy(u => u.UserName)
            .ToListAsync();

        var memberships = await db.UserPropertyAccesses.AsNoTracking()
            .Include(a => a.Property)
            .Where(a => a.TenantId == id)
            .ToListAsync();

        var availableUsers = await db.Users.AsNoTracking()
            .Where(u => !u.TenantId.HasValue || u.TenantId == id)
            .OrderBy(u => u.UserName)
            .ToListAsync();

        var model = new TenantDetailsViewModel
        {
            Tenant = tenant,
            Properties = properties,
            ClientAdmins = clientAdmins,
            Memberships = memberships,
            AvailableUsers = availableUsers
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTenant(string tenantCode, string name, string? legalName, string? status = null, string? returnUrl = null)
    {
        tenantCode = (tenantCode ?? string.Empty).Trim().ToUpperInvariant();
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(tenantCode) || string.IsNullOrWhiteSpace(name))
        {
            TempData["ErrorMessage"] = "Tenant code and name are required.";
            return RedirectToAction(nameof(Index));
        }

        if (await db.Tenants.AnyAsync(t => t.TenantCode == tenantCode))
        {
            TempData["ErrorMessage"] = $"Tenant code '{tenantCode}' already exists.";
            return RedirectToAction(nameof(Index));
        }

        var initialStatus = status switch
        {
            TenantStatus.Draft => TenantStatus.Draft,
            TenantStatus.Suspended => TenantStatus.Suspended,
            TenantStatus.Inactive => TenantStatus.Inactive,
            _ => TenantStatus.Active
        };

        var tenant = new Tenant
        {
            TenantCode = tenantCode,
            Name = name,
            LegalName = legalName?.Trim() ?? string.Empty,
            Status = initialStatus,
            CreatedAt = DateTime.UtcNow
        };

        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Client tenant '{tenant.Name}' ({tenant.TenantCode}) created successfully.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditTenant(int tenantId, string name, string? legalName, string status)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant == null)
        {
            return NotFound();
        }

        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["ErrorMessage"] = "Client name cannot be empty.";
            return RedirectToAction(nameof(Details), new { id = tenantId });
        }

        tenant.Name = name;
        tenant.LegalName = legalName?.Trim() ?? string.Empty;
        tenant.Status = status switch
        {
            TenantStatus.Draft => TenantStatus.Draft,
            TenantStatus.Suspended => TenantStatus.Suspended,
            TenantStatus.Inactive => TenantStatus.Inactive,
            _ => TenantStatus.Active
        };

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = "Client details updated.";
        return RedirectToAction(nameof(Details), new { id = tenantId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetTenantStatus(int tenantId, string status, string? returnUrl = null)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant == null)
        {
            return NotFound();
        }

        tenant.Status = status switch
        {
            TenantStatus.Suspended => TenantStatus.Suspended,
            TenantStatus.Draft => TenantStatus.Draft,
            TenantStatus.Inactive => TenantStatus.Inactive,
            _ => TenantStatus.Active
        };

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Client status updated to {tenant.Status}.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(nameof(Details), new { id = tenantId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateProperty(int tenantId, string propertyCode, string name, string? status = null, string? returnUrl = null)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant == null)
        {
            return NotFound();
        }

        propertyCode = (propertyCode ?? string.Empty).Trim().ToUpperInvariant();
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(propertyCode) || string.IsNullOrWhiteSpace(name))
        {
            TempData["ErrorMessage"] = "Property code and name are required.";
            return RedirectToAction(nameof(Index));
        }

        if (await db.HotelProperties.AnyAsync(p => p.PropertyCode == propertyCode))
        {
            TempData["ErrorMessage"] = $"Property code '{propertyCode}' already exists across the platform.";
            return RedirectToAction(nameof(Index));
        }

        var propStatus = status switch
        {
            TenantStatus.Draft => TenantStatus.Draft,
            TenantStatus.Active => TenantStatus.Active,
            TenantStatus.Suspended => TenantStatus.Suspended,
            TenantStatus.Inactive => TenantStatus.Inactive,
            _ => TenantStatus.SetupRequired
        };

        var property = new HotelProperty
        {
            TenantId = tenantId,
            PropertyCode = propertyCode,
            Name = name,
            Status = propStatus,
            CreatedAt = DateTime.UtcNow
        };

        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();

        // Safe neutral defaults initialization for new property
        if (!await db.CompanyProfiles.AnyAsync(c => c.PropertyId == property.Id))
        {
            db.CompanyProfiles.Add(new CompanyProfile
            {
                PropertyId = property.Id,
                HotelName = property.Name,
                Address = "Property address pending configuration in setup wizard",
                City = "Pending",
                State = "Pending"
            });
        }

        if (!await db.PropertyFeatureSettings.AnyAsync(s => s.PropertyId == property.Id))
        {
            db.PropertyFeatureSettings.Add(new PropertyFeatureSettings
            {
                PropertyId = property.Id,
                PropertyName = property.Name,
                EnablePmsCore = true,
                EnableHousekeeping = true,
                EnableFolioLedger = true,
                EnableGuestCrm = true,
                EnableGuestRequests = true,
                EnableConcierge = true,
                EnableBellDesk = true,
                EnableLaundryService = true,
                EnableMinibar = true,
                EnableRoomService = true,
                EnableRestaurantPos = true,
                EnableTransportService = true,
                EnableWakeUpCalls = true,
                EnableLostAndFound = true,
                EnableComplaintsAndRecovery = true,
                EnableSpecialOccasions = true
            });
        }

        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Property '{property.Name}' ({property.PropertyCode}) added to tenant '{tenant.Name}'.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPropertyStatus(int propertyId, string status, string? returnUrl = null)
    {
        var property = await db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId);
        if (property == null)
        {
            return NotFound();
        }

        property.Status = status switch
        {
            TenantStatus.Active => TenantStatus.Active,
            TenantStatus.Suspended => TenantStatus.Suspended,
            TenantStatus.Draft => TenantStatus.Draft,
            TenantStatus.Inactive => TenantStatus.Inactive,
            _ => TenantStatus.SetupRequired
        };

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Property '{property.Name}' status updated to {property.Status}.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(nameof(Details), new { id = property.TenantId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateClientAdmin(
        int tenantId,
        string username,
        string email,
        string password,
        List<int>? propertyIds,
        string? returnUrl = null)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant == null)
        {
            return NotFound();
        }

        username = (username ?? string.Empty).Trim();
        email = (email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TempData["ErrorMessage"] = "Username, email, and password are required.";
            return RedirectToAction(nameof(Index));
        }

        if (await userManager.FindByEmailAsync(email) != null || await userManager.FindByNameAsync(username) != null)
        {
            TempData["ErrorMessage"] = "A user with this username or email already exists.";
            return RedirectToAction(nameof(Index));
        }

        if (roleManager != null && !await roleManager.RoleExistsAsync("ClientAdmin"))
        {
            await roleManager.CreateAsync(new IdentityRole("ClientAdmin"));
        }

        var user = new ApplicationUsers
        {
            UserName = username,
            Email = email,
            TenantId = tenantId,
            EmailConfirmed = true
        };

        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = string.Join("; ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Index));
        }

        await userManager.AddToRoleAsync(user, "ClientAdmin");

        // Validate and assign property access
        var tenantProperties = await db.HotelProperties
            .Where(p => p.TenantId == tenantId)
            .ToListAsync();

        var targetPropertyIds = propertyIds != null && propertyIds.Count > 0
            ? tenantProperties.Where(p => propertyIds.Contains(p.Id)).Select(p => p.Id).ToList()
            : tenantProperties.Select(p => p.Id).ToList();

        foreach (var propId in targetPropertyIds)
        {
            db.UserPropertyAccesses.Add(new UserPropertyAccess
            {
                UserId = user.Id,
                TenantId = tenantId,
                PropertyId = propId,
                AccessRole = UserPropertyAccessRole.ClientAdmin,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Client Admin '{user.UserName}' created with access to {targetPropertyIds.Count} property(ies).";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignClientAdmin(string userId, int tenantId, int propertyId, string? returnUrl = null)
    {
        var user = await userManager.FindByIdAsync(userId);
        var property = await db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId && p.TenantId == tenantId);
        if (user == null || property == null)
        {
            return NotFound();
        }

        if (await userManager.IsInRoleAsync(user, "SharannOSSuperAdmin"))
        {
            return Forbid();
        }

        user.TenantId = tenantId;
        await userManager.UpdateAsync(user);

        if (roleManager != null && !await roleManager.RoleExistsAsync("ClientAdmin"))
        {
            await roleManager.CreateAsync(new IdentityRole("ClientAdmin"));
        }

        if (!await userManager.IsInRoleAsync(user, "ClientAdmin"))
        {
            await userManager.AddToRoleAsync(user, "ClientAdmin");
        }

        var access = await db.UserPropertyAccesses.FirstOrDefaultAsync(a => a.UserId == userId && a.PropertyId == propertyId);
        if (access == null)
        {
            db.UserPropertyAccesses.Add(new UserPropertyAccess
            {
                UserId = userId,
                TenantId = tenantId,
                PropertyId = propertyId,
                AccessRole = UserPropertyAccessRole.ClientAdmin,
                IsActive = true
            });
        }
        else
        {
            access.TenantId = tenantId;
            access.AccessRole = UserPropertyAccessRole.ClientAdmin;
            access.IsActive = true;
        }

        await db.SaveChangesAsync();
        TempData["SuccessMessage"] = "Client admin assigned.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }
        return RedirectToAction(nameof(Index));
    }
}
