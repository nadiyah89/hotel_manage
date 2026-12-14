using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Management;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
public class ManagementController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    UserManager<ApplicationUsers> userManager,
    PropertyReadinessEvaluator readinessEvaluator) : Controller
{
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index()
    {
        var context = await tenantContext.GetCurrentAsync();
        var properties = await GetAccessiblePropertiesAsync(context);
        if (properties.Count == 0)
        {
            return Forbid();
        }

        var selectedProperty = properties.FirstOrDefault(p => p.Id == context.PropertyId) ?? properties[0];
        var readiness = await readinessEvaluator.EvaluateAsync(selectedProperty.Id);

        var model = new ManagementDashboardViewModel
        {
            CurrentPropertyId = selectedProperty.Id,
            CurrentPropertyName = selectedProperty.Name,
            CurrentPropertyCode = selectedProperty.PropertyCode,
            CurrentTenantName = selectedProperty.Tenant?.Name ?? context.TenantName,
            AccessiblePropertyCount = properties.Count,
            ActiveStaffCount = await CountActivePropertyStaffAsync(selectedProperty.Id),
            RoomCount = await db.Room.AsNoTracking().CountAsync(r => r.PropertyId == selectedProperty.Id),
            ServiceCount = await db.PropertyServiceCatalogItems.AsNoTracking().CountAsync(i => i.PropertyId == selectedProperty.Id),
            EnabledServiceCount = await db.PropertyServiceCatalogItems.AsNoTracking().CountAsync(i => i.PropertyId == selectedProperty.Id && i.IsEnabled),
            BookingEnhancementCount = await db.PropertyBookingEnhancements.AsNoTracking().CountAsync(e => e.PropertyId == selectedProperty.Id),
            ActiveBookingEnhancementCount = await db.PropertyBookingEnhancements.AsNoTracking().CountAsync(e => e.PropertyId == selectedProperty.Id && e.IsEnabled),
            Readiness = readiness,
            CanOpenClientAdmin = User.IsInRole("SharannOSSuperAdmin") || User.IsInRole("ClientAdmin") || User.IsInRole("TenantAdmin"),
            CanOpenPropertySettings = User.IsInRole("SharannOSSuperAdmin") || User.IsInRole("ClientAdmin") || User.IsInRole("TenantAdmin") || User.IsInRole("PropertyManager") || User.IsInRole("Admin") || User.IsInRole("Manager"),
            CanOpenStaffDirectory = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("PropertyManager") || User.IsInRole("ClientAdmin") || User.IsInRole("TenantAdmin") || User.IsInRole("SharannOSSuperAdmin")
        };

        model.FlowItems = BuildFlow(model);
        return View(model);
    }

    private async Task<List<HotelProperty>> GetAccessiblePropertiesAsync(TenantPropertyContext context)
    {
        _ = userManager; // Retain the existing constructor contract; authority comes from the shared live source.
        if (!HotelAuthorizationRules.TryActor(User, out var actor)) return new();
        var snapshot = await HttpContext.RequestServices.GetRequiredService<IHotelAuthorizationSource>().ReadAsync(User);
        if (snapshot.ActorId != actor) return new();
        var ids = snapshot.Properties.Where(p => HotelAuthorizationRules.Has(snapshot,
            Dotnetdashboard.Domain.Security.HotelPermissions.PropertyRead, HotelAuthorizationScope.Property(p.OrganizationId, p.Id))).Select(p => p.Id).ToArray();
        return await db.HotelProperties.AsNoTracking().Include(p => p.Tenant).Where(p => ids.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync();
    }

    private async Task<int> CountActivePropertyStaffAsync(int propertyId)
    {
        return await (from access in db.UserPropertyAccesses.AsNoTracking()
                      join user in db.Users.AsNoTracking() on access.UserId equals user.Id
                      where access.PropertyId == propertyId && access.IsActive && user.status != "0"
                      select access.UserId).Distinct().CountAsync();
    }

    private static List<ManagementFlowItemViewModel> BuildFlow(ManagementDashboardViewModel model)
    {
        return new List<ManagementFlowItemViewModel>
        {
            new()
            {
                Order = 1,
                Title = "Property Setup",
                Description = "Complete room, hotel and launch setup step by step.",
                Icon = "fa-magic",
                Controller = "PropertySetup",
                Action = "Index",
                RouteValues = new { propertyId = model.CurrentPropertyId },
                StateLabel = $"{model.RoomCount} {(model.RoomCount == 1 ? "room" : "rooms")}",
            },
            new()
            {
                Order = 2,
                Title = "Property Settings",
                Description = "Update this hotel's details, policies and features.",
                Icon = "fa-sliders",
                Controller = "Profile",
                Action = "Index",
                StateLabel = model.Readiness.BlockersCount == 0 ? "No blockers" : $"{model.Readiness.BlockersCount} need attention",
                IsAvailable = model.CanOpenPropertySettings
            },
            new()
            {
                Order = 3,
                Title = model.CanOpenClientAdmin ? "Client Admin" : "Staff Directory",
                Description = model.CanOpenClientAdmin
                    ? "Manage staff roles and hotel access across your group."
                    : "Manage the staff roster for this hotel.",
                Icon = "fa-users",
                Controller = model.CanOpenClientAdmin ? "ClientAdmin" : "AdminAuth",
                Action = model.CanOpenClientAdmin ? "Index" : "RegisterView",
                RouteValues = model.CanOpenClientAdmin ? new { section = "staff" } : null,
                StateLabel = $"{model.ActiveStaffCount} with access",
                IsAvailable = model.CanOpenClientAdmin || model.CanOpenStaffDirectory
            },
            new()
            {
                Order = 4,
                Title = "Service Catalog",
                Description = "Choose the services your hotel offers and how they work.",
                Icon = "fa-list-alt",
                Controller = "ServiceCatalog",
                Action = "Index",
                RouteValues = new { propertyId = model.CurrentPropertyId },
                StateLabel = $"{model.EnabledServiceCount}/{model.ServiceCount} enabled",
            },
            new()
            {
                Order = 5,
                Title = "Booking Enhancements",
                Description = "Set up extras guests can add while booking.",
                Icon = "fa-plus-square-o",
                Controller = "PropertyBookingEnhancements",
                Action = "Index",
                RouteValues = new { propertyId = model.CurrentPropertyId },
                StateLabel = $"{model.ActiveBookingEnhancementCount}/{model.BookingEnhancementCount} active",
            },
            new()
            {
                Order = 6,
                Title = "Owner Intelligence",
                Description = "See hotel performance and items waiting for approval.",
                Icon = "fa-line-chart",
                Controller = "Dashboard",
                Action = "Index",
                RouteValues = new { view = "owner", propertyId = model.CurrentPropertyId },
                StateLabel = "Performance"
            }
        };
    }
}
