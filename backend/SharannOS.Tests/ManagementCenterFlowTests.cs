using Xunit;

namespace SharannOS.Tests;

public class ManagementCenterFlowTests
{
    [Fact]
    public void PropertySettings_RoutesModuleConfigurationToTheSetupEditor()
    {
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Profile", "Index.cshtml"));
        Assert.Contains("asp-controller=\"PropertySetup\"", view);
        Assert.Contains("asp-route-step=\"6\"", view);
        Assert.DoesNotContain("id=\"frmModuleConfig\"", view);
        Assert.DoesNotContain("initModuleConfigModal", view);
    }

    [Fact]
    public void ManagementSidebar_ExposesHandwrittenManagementFlow_InExpectedOrder()
    {
        var sidebar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Shared", "_AdminSidebar.cshtml"));

        var expectedOrder = new[]
        {
            "Management Overview",
            "Property Setup",
            "Property Settings",
            "Client Admin",
            "Service Catalog",
            "Booking Enhancements",
            "Owner Intelligence"
        };

        var lastIndex = -1;
        foreach (var label in expectedOrder)
        {
            var index = sidebar.IndexOf(label, StringComparison.Ordinal);
            Assert.True(index > lastIndex, $"Expected '{label}' to appear after the previous Management item.");
            lastIndex = index;
        }

        Assert.Contains("asp-controller=\"Management\"", sidebar);
        Assert.Contains("Staff Directory", sidebar);
        Assert.DoesNotContain("<span class=\"sh-nav-label\">Booking Add-Ons</span>", sidebar);
    }

    [Fact]
    public void ManagementLinks_UseConsistentRoleVisibilityAndPropertySettingsAuthorization()
    {
        var sidebar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Shared", "_AdminSidebar.cshtml"));
        var profileController = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "ProfileController.cs"));
        var managementView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Management", "Index.cshtml"));

        Assert.Contains("isSuperAdmin || isClientAdmin || isManager || isAdmin", sidebar);
        Assert.Contains("SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager", profileController);
        Assert.Contains("aria-label=\"Management summary\"", managementView);
        Assert.Contains("aria-label=\"Property setup status\"", managementView);
        Assert.Contains("aria-label=\"Management tools\"", managementView);
        Assert.Contains("@foreach (var item in Model.FlowItems.OrderBy(i => i.Order))", managementView);
        Assert.Contains("@if (item.IsAvailable)", managementView);
    }

    [Fact]
    public void ManagementOverview_MapsNotebookSections_ToExistingSharannOSModules()
    {
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Management", "Index.cshtml"));
        var controller = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "ManagementController.cs"));

        Assert.Contains("Management overview", view);
        Assert.Contains("Setup status", view);
        Assert.Contains("Manage your hotel", view);
        Assert.Contains("Needs attention", view);

        foreach (var label in new[]
        {
            "Client Admin",
            "Property Settings",
            "Booking Enhancements",
            "Service Catalog",
            "Property Setup",
            "Staff Directory",
            "Owner Intelligence"
        })
        {
            Assert.Contains(label, controller);
        }

        Assert.Contains("PropertyBookingEnhancements", controller);
        Assert.Contains("ServiceCatalog", controller);
        Assert.Contains("PropertySetup", controller);
        Assert.Contains("RegisterView", controller);
        Assert.Contains("view = \"owner\"", controller);
        Assert.Contains("Update this hotel's details, policies and features.", controller);
        Assert.Contains("Choose the services your hotel offers", controller);
        Assert.Contains("Complete room, hotel and launch setup", controller);
        Assert.Contains("See hotel performance and items waiting for approval.", controller);
    }

    [Fact]
    public void ManagementSubPages_StayFocusedOnTheirOwnDomain()
    {
        var profileView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Profile", "Index.cshtml"));
        var bookingEnhancementsView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "PropertyBookingEnhancements", "Index.cshtml"));
        var serviceCatalogView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "ServiceCatalog", "Index.cshtml"));
        var setupView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "PropertySetup", "Index.cshtml"));
        var dashboardView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Dashboard", "Index.cshtml"));

        Assert.Contains("Discard changes and return to Management Overview", profileView);
        Assert.Contains("Only booking journey upgrades live here", bookingEnhancementsView);
        Assert.Contains("Hotel Service Catalog", serviceCatalogView);
        Assert.Contains("Configure only hotel services here", serviceCatalogView);
        Assert.Contains("Default Sharann Property", setupView);
        Assert.Contains("seeded placeholders are not counted as final property data", setupView);
        Assert.Contains("Owner Intelligence", dashboardView);
        Assert.Contains("Management Overview <i class=\"fa fa-external-link\"", dashboardView);
    }

    [Fact]
    public void ManagementControllers_KeepPlatformAdminAndRequirePropertyManagerMembership()
    {
        var propertySetup = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "PropertySetupController.cs"));
        var serviceCatalog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "ServiceCatalogController.cs"));

        Assert.Contains("principal.IsInRole(\"Admin\")", propertySetup);
        Assert.Contains("principal.IsInRole(\"Admin\") && !user.TenantId.HasValue", propertySetup);
        Assert.Contains("a.AccessRole == UserPropertyAccessRole.PropertyManager", propertySetup);
        Assert.Contains("principal.IsInRole(\"Admin\")", serviceCatalog);
        Assert.Contains("principal.IsInRole(\"Admin\") && !user.TenantId.HasValue", serviceCatalog);
        Assert.Contains("a.AccessRole == UserPropertyAccessRole.PropertyManager", serviceCatalog);
    }

    [Fact]
    public void PropertySettings_ShowsConfiguredStayTimesAndLinksToTheirEditor()
    {
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Profile", "Index.cshtml"));
        Assert.Contains("@Model.CheckInTime", view);
        Assert.Contains("@Model.CheckOutTime", view);
        Assert.Contains("asp-route-step=\"4\"", view);
        Assert.DoesNotContain("Check-out is scheduled at 12:00 noon", view);
    }

    [Fact]
    public void PropertySettings_CapabilityCounterMatchesVisibleCards()
    {
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Profile", "Index.cshtml"));
        Assert.Contains("visibleCapabilities.Length - activeModulesCount", view);
        Assert.Contains("fs.EnableRestaurantPos || fs.EnableRoomService", view);
        Assert.DoesNotContain("Kitchen Display System", view);
        Assert.Equal(7, System.Text.RegularExpressions.Regex.Matches(view, "class=\"sh-module-chip\"").Count);
    }

    [Fact]
    public void UnauthorizedManagementAccess_UsesSharannosAccessDeniedPage()
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Program.cs"));
        var controller = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "AdminAuthController.cs"));
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "AdminAuth", "AccessDenied.cshtml"));

        Assert.Contains("/AdminAuth/AccessDenied?returnUrl=", program);
        Assert.DoesNotContain("StatusCodes.Status403Forbidden", program);
        Assert.Contains("IActionResult AccessDenied", controller);
        Assert.Contains("Permission Required", view);
    }

    [Fact]
    public void CommandCenterGuestRequestActions_RouteToServiceDepartments()
    {
        var service = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Application", "Reporting", "CommandCenterReadService.cs"));
        var dashboard = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Dashboard", "Index.cshtml"));

        Assert.Contains("ResolveGuestServiceRoute(req.Category, req.Id)", service);
        Assert.DoesNotContain("TargetRoute = \"/GuestBookings/Index\"", service);
        Assert.Contains("/Housekeeping/Index?requestId=", service);
        Assert.Contains("/Laundry/Index?requestId=", service);
        Assert.Contains("/Transport/Index?requestId=", service);
        Assert.Contains("/FoodOrders/Ird?requestId=", service);
        Assert.Contains("title=\"@sla.TargetActionLabel\"", dashboard);
        Assert.Contains("aria-label=\"@sla.TargetActionLabel\"", dashboard);
    }

    [Fact]
    public void ClientAdminPage_UsesPremiumStaffWorkspaceShell()
    {
        var view = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "ClientAdmin", "Index.cshtml"));

        Assert.Contains("client-admin-shell", view);
        Assert.Contains("client-admin-hero", view);
        Assert.Contains("Start by adding the first hotel staff member.", view);
        Assert.Contains("client-admin-table", view);
        Assert.Contains("client-admin-modal", view);
        Assert.Contains("id=\"btn-open-add-staff\"", view);
        Assert.Contains("id=\"tbl-staff-directory\"", view);
        Assert.Contains("id=\"panel-staff-matrix\"", view);
        Assert.Contains("id=\"form-modal-add-staff\"", view);
        Assert.DoesNotContain("id=\"form-client-admin-create-user\"", view);
    }

    [Fact]
    public void ManagementStaffActions_UseOneEditorAndReturnToTheirSection()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..");
        var sidebar = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_AdminSidebar.cshtml"));
        var setup = File.ReadAllText(Path.Combine(root, "Views", "PropertySetup", "Index.cshtml"));
        var admin = File.ReadAllText(Path.Combine(root, "Controllers", "ClientAdminController.cs"));
        var management = File.ReadAllText(Path.Combine(root, "Controllers", "ManagementController.cs"));

        Assert.Contains("asp-fragment=\"staff-directory\"", sidebar);
        Assert.Contains("id=\"setup-step-content\"", setup);
        Assert.DoesNotContain("asp-action=\"AssignStaff\"", setup);
        Assert.Contains("section = \"staff\"", admin);
        Assert.Contains("model.CanOpenClientAdmin ? \"ClientAdmin\" : \"AdminAuth\"", management);
    }

    [Fact]
    public void TenantStaffAdministration_ExcludesPropertyAdminRole()
    {
        var roles = typeof(Dotnetdashboard.Controllers.ClientAdminController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Single().Roles!.Split(',');
        Assert.Contains("ClientAdmin", roles);
        Assert.Contains("TenantAdmin", roles);
        Assert.DoesNotContain("Admin", roles);
    }

    [Fact]
    public void ManagementRBAC_EnforcesFullHierarchyAcrossControllers()
    {
        var profileController = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "ProfileController.cs"));
        var authController = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "AdminAuthController.cs"));
        var dashboardController = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Controllers", "DashboardController.cs"));
        var sidebar = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "Shared", "_AdminSidebar.cshtml"));

        // Profile UpdateModules allows all management roles
        Assert.Contains("[Authorize(Roles = \"SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager\")]", profileController);
        Assert.Contains("public async Task<IActionResult> UpdateModules", profileController);

        // Staff Directory allows management hierarchy
        Assert.Contains("[Authorize(Roles = \"SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager\")]", authController);
        Assert.Contains("public async Task<IActionResult> RegisterView", authController);
        Assert.Contains("CanManageStaff = User.IsInRole(\"Admin\")", authController);

        // Dashboard allows superadmin and tenantadmin for owner intelligence
        Assert.Contains("User.IsInRole(\"SharannOSSuperAdmin\")", dashboardController);
        Assert.Contains("User.IsInRole(\"TenantAdmin\")", dashboardController);

        // Sidebar exposes owner intelligence and client admin to superadmin
        Assert.Contains("@if (isSuperAdmin || isClientAdmin)", sidebar);
        Assert.Contains("@if (isSuperAdmin || isClientAdmin || isManager || isAdmin)", sidebar);
    }

    [Fact]
    public void BookingEnhancements_Breadcrumbs_RouteToManagementOverview()
    {
        var indexView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "PropertyBookingEnhancements", "Index.cshtml"));
        var editView = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Views", "PropertyBookingEnhancements", "Edit.cshtml"));

        Assert.Contains("<li class=\"breadcrumb-item\"><a asp-controller=\"Management\" asp-action=\"Index\">Management</a></li>", indexView);
        Assert.DoesNotContain("<li class=\"breadcrumb-item\"><a asp-controller=\"PropertySetup\"", indexView);

        Assert.Contains("<li class=\"breadcrumb-item\"><a asp-controller=\"Management\" asp-action=\"Index\">Management</a></li>", editView);
        Assert.DoesNotContain("<li class=\"breadcrumb-item\"><a asp-controller=\"Dashboard\"", editView);
    }
}
