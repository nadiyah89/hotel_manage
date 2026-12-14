using Dotnetdashboard.Application.Authorization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Configuration;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
public class ServiceCatalogController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IPropertyServiceCatalogService _catalogService;
    private readonly ITenantContext _tenantContext;
    private readonly UserManager<ApplicationUsers> _userManager;
    private readonly HotelAuditService? _auditService;
    private readonly ILogger<ServiceCatalogController>? _logger;

    public ServiceCatalogController(
        ApplicationDbContext db,
        IPropertyServiceCatalogService catalogService,
        ITenantContext tenantContext,
        UserManager<ApplicationUsers> userManager,
        HotelAuditService? auditService = null,
        ILogger<ServiceCatalogController>? logger = null)
    {
        _db = db;
        _catalogService = catalogService;
        _tenantContext = tenantContext;
        _userManager = userManager;
        _auditService = auditService;
        _logger = logger;
    }

    [Route("ServiceCatalog")]
    [Route("ServiceCatalog/Index")]
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(int? propertyId = null, string? department = null, string? search = null)
    {
        var accessibleProperties = await GetAccessiblePropertiesAsync();
        if (accessibleProperties.Count == 0)
        {
            return Forbid();
        }

        int targetPropertyId = propertyId ?? accessibleProperties.First().Id;
        var (allowed, property, _) = await CanUserConfigurePropertyAsync(targetPropertyId);
        if (!allowed || property == null)
        {
            return Forbid();
        }

        var allItems = await _catalogService.GetCatalogForPropertyAsync(targetPropertyId);
        var items = allItems;

        if (!string.IsNullOrWhiteSpace(department))
        {
            items = items.Where(i => i.ResponsibleCapability.Equals(department, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            items = items.Where(i =>
                i.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.Code.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.ServiceCategory.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var readinessWarnings = await _catalogService.GetReadinessWarningsAsync(targetPropertyId);

        var viewModel = new ServiceCatalogIndexViewModel
        {
            PropertyId = targetPropertyId,
            PropertyName = property.Name,
            PropertyCode = property.PropertyCode,
            Items = items,
            AllItems = allItems,
            ReadinessWarnings = readinessWarnings,
            AvailableCapabilities = PropertyServiceCatalogService.ValidCapabilities.OrderBy(c => c).ToList(),
            AvailableEscalationRoles = PropertyServiceCatalogService.ValidEscalationRoles.OrderBy(r => r).ToList(),
            AccessibleProperties = accessibleProperties,
            ActiveFilterDepartment = department,
            SearchTerm = search,
            AlertSuccess = TempData["CatalogSuccess"] as string,
            AlertError = TempData["CatalogError"] as string
        };

        return View(viewModel);
    }

    [Route("ServiceCatalog/Update")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Update(ServiceCatalogUpdateInput input)
    {
        var (allowed, property, reason) = await CanUserConfigurePropertyAsync(input.PropertyId);
        if (!allowed || property == null)
        {
            return Forbid();
        }

        if (!TryParseClockTime(input.OperatingHoursStart, out var start) ||
            !TryParseClockTime(input.OperatingHoursEnd, out var end))
        {
            TempData["CatalogError"] = "Enter operating hours in 24-hour HH:mm format.";
            return RedirectToAction(nameof(Index), new { propertyId = input.PropertyId });
        }

        var updateItem = new PropertyServiceCatalogItem
        {
            Id = input.Id,
            PropertyId = input.PropertyId,
            DisplayName = input.DisplayName,
            Description = input.Description,
            ResponsibleCapability = input.ResponsibleCapability,
            SlaMinutes = input.SlaMinutes,
            EscalationMinutes = input.EscalationMinutes,
            EscalationRole = input.EscalationRole,
            IsEnabled = input.IsEnabled,
            GuestPortalVisible = input.GuestPortalVisible,
            AvailabilityMode = input.AvailabilityMode,
            OperatingHoursStart = start,
            OperatingHoursEnd = end,
            IsChargeable = input.IsChargeable,
            BasePrice = input.BasePrice
        };

        var actor = User.Identity?.Name ?? "Staff";
        var (success, error, _) = await _catalogService.UpdateServiceAsync(input.PropertyId, updateItem, actor);

        if (!success)
        {
            TempData["CatalogError"] = error;
        }
        else
        {
            TempData["CatalogSuccess"] = $"Service '{input.DisplayName}' updated successfully.";
        }

        return RedirectToAction(nameof(Index), new { propertyId = input.PropertyId });
    }

    private static bool TryParseClockTime(string? raw, out TimeSpan? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (!TimeSpan.TryParseExact(raw.Trim(), [@"hh\:mm", @"hh\:mm\:ss"],
                CultureInfo.InvariantCulture, out var parsed)) return false;
        value = parsed;
        return true;
    }

    [Route("ServiceCatalog/ToggleEnable")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ToggleEnable(ServiceCatalogToggleInput input)
    {
        var (allowed, property, reason) = await CanUserConfigurePropertyAsync(input.PropertyId);
        if (!allowed || property == null)
        {
            return Forbid();
        }

        var actor = User.Identity?.Name ?? "Staff";
        var (success, error) = await _catalogService.ToggleEnableAsync(input.PropertyId, input.ItemId, input.IsEnabled, actor);

        if (!success)
        {
            TempData["CatalogError"] = error;
        }
        else
        {
            TempData["CatalogSuccess"] = input.IsEnabled ? "Service enabled successfully." : "Service disabled successfully.";
        }

        return RedirectToAction(nameof(Index), new { propertyId = input.PropertyId });
    }

    [Route("ServiceCatalog/ResetDefault")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ResetDefault(ServiceCatalogResetInput input)
    {
        var (allowed, property, reason) = await CanUserConfigurePropertyAsync(input.PropertyId);
        if (!allowed || property == null)
        {
            return Forbid();
        }

        var actor = User.Identity?.Name ?? "Staff";
        var reset = await _catalogService.ResetToDefaultsAsync(input.PropertyId, input.Code, actor);

        if (reset)
        {
            TempData["CatalogSuccess"] = string.IsNullOrWhiteSpace(input.Code)
                ? "All services reset to SharannOS platform standard defaults."
                : $"Service {input.Code} reset to SharannOS platform standard default.";
        }
        else
        {
            TempData["CatalogError"] = "Unable to reset service to default.";
        }

        return RedirectToAction(nameof(Index), new { propertyId = input.PropertyId });
    }

    private async Task<(bool Allowed, HotelProperty? Property, string? Reason)> CanUserConfigurePropertyAsync(int propertyId)
    {
        var principal = User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return (false, null, "Not authenticated.");
        }

        var property = await _db.HotelProperties
            .Include(p => p.Tenant)
            .FirstOrDefaultAsync(p => p.Id == propertyId);

        if (property == null)
        {
            return (false, null, "Property not found.");
        }

        var allowed = await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
            .HasAsync(User, Dotnetdashboard.Domain.Security.HotelPermissions.PropertyConfigure,
                HotelAuthorizationScope.Property(property.TenantId, property.Id), HttpContext.RequestAborted);
        return allowed ? (true, property, null) : (false, null, "Property configuration access denied.");
    }

    private async Task<List<ServiceCatalogPropertyOption>> GetAccessiblePropertiesAsync()
    {
        if (!HotelAuthorizationRules.TryActor(User, out var actor)) return new();
        var snapshot = await HttpContext.RequestServices.GetRequiredService<IHotelAuthorizationSource>().ReadAsync(User, HttpContext.RequestAborted);
        if (snapshot.ActorId != actor) return new();
        var ids = snapshot.Properties.Where(p => HotelAuthorizationRules.Has(snapshot,
            Dotnetdashboard.Domain.Security.HotelPermissions.PropertyConfigure, HotelAuthorizationScope.Property(p.OrganizationId, p.Id))).Select(p => p.Id).ToArray();
        return await _db.HotelProperties.AsNoTracking().Where(p => ids.Contains(p.Id)).OrderBy(p => p.Id)
            .Select(p => new ServiceCatalogPropertyOption { Id = p.Id, TenantId = p.TenantId, Code = p.PropertyCode, Name = p.Name, Status = p.Status }).ToListAsync();
    }
}
