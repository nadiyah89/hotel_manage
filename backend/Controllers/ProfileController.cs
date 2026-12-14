using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
    public class ProfileController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly Dotnetdashboard.Application.Configuration.PropertyConfigurationService _configService;
        private readonly ITenantContext? _tenantContext;
        private readonly UserManager<ApplicationUsers>? _userManager;

        public ProfileController(
            ApplicationDbContext context,
            Dotnetdashboard.Application.Configuration.PropertyConfigurationService configService,
            ITenantContext? tenantContext = null,
            UserManager<ApplicationUsers>? userManager = null)
        {
            _context = context;
            _configService = configService;
            _tenantContext = tenantContext;
            _userManager = userManager;
        }

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext != null)
            {
                var current = await _tenantContext.GetCurrentAsync();
                if (current != null && current.PropertyId > 0) return current.PropertyId;
            }
            throw new HotelScopeUnavailableException();
        }

        private async Task<bool> CanAccessPropertyAsync(int propertyId)
        {
            var property = await _context.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId);
            return property != null && await HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>()
                .HasAsync(User, Dotnetdashboard.Domain.Security.HotelPermissions.PropertyConfigure,
                    HotelAuthorizationScope.Property(property.TenantId, property.Id), HttpContext.RequestAborted);
        }

        // GET: Show existing profile
        [HotelRemainingAuthorization]
        public async Task<IActionResult> Index()
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            if (!await CanAccessPropertyAsync(propertyId)) return Forbid();
            var profile = await _context.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
            if (profile == null)
            {
                var property = await _context.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId);
                var isSharannFlagship = propertyId == 1
                    || (property != null && string.Equals(property.PropertyCode, "SHARANN-PALACE", StringComparison.OrdinalIgnoreCase));

                profile = new CompanyProfile
                {
                    PropertyId = propertyId,
                    HotelName = isSharannFlagship ? "Sharann Luxury Palace" : (property?.Name ?? "Sharann Property"),
                    LogoPath = "/uploads/brand/sharannos-logo-transparent.png"
                };
            }
            ViewBag.FeatureSettings = await _configService.GetSettingsAsync(propertyId);
            return View(profile);
        }

        // POST: Save / Update profile
        [HttpPost]
        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> Index(CompanyProfile model)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            if (!await CanAccessPropertyAsync(propertyId)) return Forbid();

            if (!ModelState.IsValid)
            {
                ViewBag.FeatureSettings = await _configService.GetSettingsAsync(propertyId);
                return View(model);
            }

            if (!PropertyWebsiteUrlValidator.TryNormalize(model.Web, out var normalizedWebsiteUrl, out var websiteError))
            {
                ModelState.AddModelError(nameof(model.Web), websiteError ?? "Enter a valid HTTPS website URL.");
                ViewBag.FeatureSettings = await _configService.GetSettingsAsync(propertyId);
                return View(model);
            }

            var profile = await _context.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == propertyId);
            var property = await _context.HotelProperties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId);
            var isSharannFlagship = propertyId == 1
                || (property != null && string.Equals(property.PropertyCode, "SHARANN-PALACE", StringComparison.OrdinalIgnoreCase));

            if (isSharannFlagship)
            {
                model.HotelName = "Sharann Luxury Palace";
            }

            if (profile == null)
            {
                profile = new CompanyProfile { PropertyId = propertyId };
                _context.CompanyProfiles.Add(profile);
            }

            profile.HotelName = model.HotelName;
            profile.Address = model.Address;
            profile.District = model.District;
            profile.City = model.City;
            profile.State = model.State;
            profile.Pincode = model.Pincode;
            profile.ContactNo = model.ContactNo ?? string.Empty;
            profile.AlternateContactNo = model.AlternateContactNo;
            profile.Email = model.Email;
            profile.Web = normalizedWebsiteUrl;
            profile.RegdNo = model.RegdNo;
            profile.PanNo = model.PanNo;
            profile.GstNo = model.GstNo;
            if (string.IsNullOrWhiteSpace(profile.LogoPath))
                profile.LogoPath = "/uploads/brand/sharannos-logo-transparent.png";

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Property settings and configuration updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Save / Update authoritative operational modules (Management Roles)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
        [HotelRemainingAuthorization]
        public async Task<IActionResult> UpdateModules([FromForm] Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings model)
        {
            var currentPropertyId = await GetCurrentPropertyIdAsync();
            var targetPropertyId = model.PropertyId == 0 ? currentPropertyId : model.PropertyId;
            if (!await CanAccessPropertyAsync(targetPropertyId)) return Forbid();

            var existing = await _configService.GetSettingsAsync(targetPropertyId);

            // Update only safe, fully-enforced configurable flags
            existing.EnableValetParking = model.EnableValetParking;
            existing.EnableSpaModule = model.EnableSpaModule;
            existing.EnableSalonModule = model.EnableSalonModule;
            existing.EnableFitnessPool = model.EnableFitnessPool;
            existing.EnableBanquets = model.EnableBanquets;
            existing.EnableMiceModule = model.EnableMiceModule;
            existing.EnableConcierge = model.EnableConcierge;
            existing.EnableBellDesk = model.EnableBellDesk;
            existing.EnableLaundryService = model.EnableLaundryService;
            existing.EnableTransportService = model.EnableTransportService;
            existing.EnableGuestRequests = model.EnableGuestRequests;

            var actor = User.Identity?.Name ?? "Admin";
            await _configService.UpdateSettingsAsync(existing, actor);

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest" || 
                (Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)))
            {
                return Json(new { success = true, message = "Operational module configuration saved successfully." });
            }

            if (TempData != null)
            {
                TempData["SuccessMessage"] = "Operational module configuration updated successfully.";
            }
            return RedirectToAction(nameof(Index));
        }
    }
}
