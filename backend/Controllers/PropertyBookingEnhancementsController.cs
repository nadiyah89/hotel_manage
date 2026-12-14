using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
[Route("PropertyBookingEnhancements")]
public class PropertyBookingEnhancementsController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly PropertyBookingEnhancementService _enhancementService;
    private readonly ITenantContext? _tenantContext;
    private readonly UserManager<ApplicationUsers>? _userManager;

    public PropertyBookingEnhancementsController(
        ApplicationDbContext db,
        PropertyBookingEnhancementService enhancementService,
        ITenantContext? tenantContext = null,
        UserManager<ApplicationUsers>? userManager = null)
    {
        _db = db;
        _enhancementService = enhancementService;
        _tenantContext = tenantContext;
        _userManager = userManager;
    }

    [HttpGet]
    [Route("")]
    [Route("Index")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(int? propertyId)
    {
        var (allowed, property) = await ResolveAuthorizedPropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var enhancements = await _enhancementService.GetAllForPropertyAsync(property.Id);

        ViewBag.Property = property;
        ViewBag.PropertyId = property.Id;

        return View(enhancements);
    }

    [HttpGet]
    [Route("Edit")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Edit(int? id, int? propertyId)
    {
        var (allowed, property) = await ResolveAuthorizedPropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var targetPropertyId = property.Id;
        PropertyBookingEnhancement model;

        if (id.HasValue && id.Value > 0)
        {
            var existing = await _db.PropertyBookingEnhancements
                .FirstOrDefaultAsync(e => e.Id == id.Value && e.PropertyId == targetPropertyId);
            if (existing == null) return NotFound();
            model = existing;
        }
        else
        {
            model = new PropertyBookingEnhancement
            {
                PropertyId = targetPropertyId,
                IsEnabled = true,
                BookingVisible = true,
                IsGuaranteed = true,
                PricingType = BookingEnhancementPricingType.FixedPerBooking,
                Category = BookingEnhancementCategory.General,
                OperationalHandoffType = BookingEnhancementHandoffType.None
            };
        }

        ViewBag.PropertyId = targetPropertyId;
        return View(model);
    }

    [HttpPost]
    [Route("Save")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Save(PropertyBookingEnhancement model)
    {
        // The submitted PropertyId is never trusted on its own: it must resolve to a property
        // the caller is authorized to configure. Otherwise a forged tenant/property id could
        // create or overwrite another tenant's booking enhancements.
        var (allowed, property) = await ResolveAuthorizedPropertyAsync(model.PropertyId);
        if (!allowed || property == null) return Forbid();

        model.PropertyId = property.Id;

        if (string.IsNullOrWhiteSpace(model.Code))
        {
            model.Code = model.DisplayName?.Replace(" ", "_").ToUpperInvariant() ?? string.Empty;
            ModelState.Remove(nameof(model.Code));
        }

        if (!ModelState.IsValid)
        {
            ViewBag.PropertyId = property.Id;
            return View("Edit", model);
        }

        if (model.Id > 0 && !await _db.PropertyBookingEnhancements
                .AnyAsync(e => e.Id == model.Id && e.PropertyId == property.Id))
        {
            return NotFound();
        }

        try
        {
            await _enhancementService.SaveEnhancementAsync(model, User.Identity?.Name ?? "Admin");
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            ViewBag.PropertyId = property.Id;
            return View("Edit", model);
        }
        TempData["SuccessMessage"] = $"Enhancement '{model.DisplayName}' saved successfully.";

        return RedirectToAction(nameof(Index), new { propertyId = property.Id });
    }

    [HttpPost]
    [Route("Toggle")]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Toggle(int id, int propertyId)
    {
        var (allowed, property) = await ResolveAuthorizedPropertyAsync(propertyId);
        if (!allowed || property == null) return Forbid();

        var toggled = await _enhancementService.ToggleEnabledAsync(id, property.Id, User.Identity?.Name ?? "Admin");

        if (!toggled)
        {
            TempData["ErrorMessage"] = "Enhancement not found or access denied.";
        }
        else
        {
            TempData["SuccessMessage"] = "Enhancement status updated.";
        }

        return RedirectToAction(nameof(Index), new { propertyId = property.Id });
    }

    /// <summary>
    /// Resolves the target property for this request and verifies the caller administers it.
    /// An explicit <paramref name="explicitPropertyId"/> (route/query/form) never grants access
    /// by itself; it must fall inside the caller's authorized tenant/property scope.
    /// </summary>
    private async Task<(bool Allowed, HotelProperty? Property)> ResolveAuthorizedPropertyAsync(int? explicitPropertyId)
    {
        var principal = User;
        if (principal?.Identity?.IsAuthenticated != true) return (false, null);

        var targetPropertyId = explicitPropertyId is > 0
            ? explicitPropertyId.Value
            : await GetCurrentPropertyIdAsync();

        if (targetPropertyId <= 0) return (false, null);

        var property = await _db.HotelProperties
            .Include(p => p.Tenant)
            .FirstOrDefaultAsync(p => p.Id == targetPropertyId);

        if (property == null) return (false, null);

        var allowed = await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
            .HasAsync(User, Dotnetdashboard.Domain.Security.HotelPermissions.PropertyConfigure,
                HotelAuthorizationScope.Property(property.TenantId, property.Id), HttpContext.RequestAborted);
        return allowed ? (true, property) : (false, null);
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (_tenantContext == null) throw new HotelScopeUnavailableException();
        return (await _tenantContext.GetCurrentAsync()).PropertyId;
    }
}
