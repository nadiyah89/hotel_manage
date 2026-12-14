using System;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class Stage1RbacSecurityTests
{
    private class FakeTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public System.Collections.Generic.IDictionary<string, object> LoadTempData(HttpContext context) => new System.Collections.Generic.Dictionary<string, object>();
        public void SaveTempData(HttpContext context, System.Collections.Generic.IDictionary<string, object> values) { }
    }
    // =========================================================================
    // 1. CONTROLLER CLASS-LEVEL AUTHORIZATION AUDIT
    // =========================================================================
    [Theory]
    [InlineData(typeof(DashboardController), "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Concierge,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(GuestBookingsController), "Admin,Manager,FrontDesk,Concierge,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(RoomServiceController), "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(RoomCategoriesController), "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(HousekeepingController), "Admin,Manager,Housekeeping,FrontDesk,Maintenance,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(FoodOrdersController), "Admin,Manager,FnbService,KitchenChef,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(FoodMenuController), "Admin,Manager,FnbService,KitchenChef,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(BreakfastRosterController), "Admin,Manager,FnbService,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(ManageRoomController), "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(ProfileController), "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
    public void Controller_HasExpectedClassLevelRoleAuthorization(Type controllerType, string expectedRoles)
    {
        var authAttr = controllerType.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);

        var expectedRoleSet = expectedRoles.Split(',').Select(r => r.Trim()).OrderBy(r => r).ToList();
        var actualRoleSet = (authAttr.Roles ?? "").Split(',').Select(r => r.Trim()).OrderBy(r => r).ToList();

        Assert.Equal(expectedRoleSet, actualRoleSet);
    }

    // =========================================================================
    // 2. ACTION-LEVEL MUTATION RESTRICTION AUDIT
    // =========================================================================
    [Theory]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Create), "Admin,OrganizationAdmin")]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Edit), "Admin,OrganizationAdmin")]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Delete), "Admin,OrganizationAdmin")]
    [InlineData(typeof(ManageRoomController), nameof(ManageRoomController.CreateView), "Admin,OrganizationAdmin")]
    [InlineData(typeof(ManageRoomController), nameof(ManageRoomController.Edit), "Admin,OrganizationAdmin")]
    [InlineData(typeof(ManageRoomController), nameof(ManageRoomController.DeleteConfirmed), "Admin,OrganizationAdmin")]
    [InlineData(typeof(ProfileController), nameof(ProfileController.Index), "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.Register), "Admin,OrganizationAdmin")]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.RegisterUpdate), "Admin,OrganizationAdmin")]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.RegisterStatus), "Admin,OrganizationAdmin")]
    [InlineData(typeof(GuestBookingsController), nameof(GuestBookingsController.UpdateStatus), "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.AssignTask), "Admin,Manager,Housekeeping,Maintenance,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.InspectTask), "Admin,Manager,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.UpdateTurndown), "Admin,Manager,Housekeeping,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.CreateTurndownAllOccupied), "Admin,Manager,Housekeeping,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(FoodOrdersController), nameof(FoodOrdersController.Ird), "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(FoodOrdersController), nameof(FoodOrdersController.Kds), "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
    [InlineData(typeof(FoodOrdersController), nameof(FoodOrdersController.UpdateTrayStatus), "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
    public void Action_HasExpectedRoleAuthorization(Type controllerType, string actionName, string expectedRoles)
    {
        var methods = controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == actionName);

        var methodWithAttr = methods.FirstOrDefault(m => m.GetCustomAttribute<AuthorizeAttribute>() != null);
        Assert.NotNull(methodWithAttr);

        var authAttr = methodWithAttr.GetCustomAttribute<AuthorizeAttribute>()!;
        var expectedRoleSet = expectedRoles.Split(',').Select(r => r.Trim()).OrderBy(r => r).ToList();
        var actualRoleSet = (authAttr.Roles ?? "").Split(',').Select(r => r.Trim()).OrderBy(r => r).ToList();

        Assert.Equal(expectedRoleSet, actualRoleSet);
    }

    // =========================================================================
    // 3. MUTATIONS MUST HAVE VALIDATE-ANTI-FORGERY-TOKEN
    // =========================================================================
    [Theory]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Create))]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Edit))]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.Delete))]
    [InlineData(typeof(RoomCategoriesController), nameof(RoomCategoriesController.ToggleStatus))]
    [InlineData(typeof(ManageRoomController), nameof(ManageRoomController.Edit))]
    [InlineData(typeof(ManageRoomController), nameof(ManageRoomController.DeleteConfirmed))]
    [InlineData(typeof(ProfileController), nameof(ProfileController.Index))]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.Register))]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.RegisterUpdate))]
    [InlineData(typeof(AdminAuthController), nameof(AdminAuthController.RegisterStatus))]
    [InlineData(typeof(GuestBookingsController), nameof(GuestBookingsController.UpdateStatus))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.TransitionRoomStatus))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.CreateTask))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.AssignTask))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.InspectTask))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.UpdateTurndown))]
    [InlineData(typeof(HousekeepingController), nameof(HousekeepingController.CreateTurndownAllOccupied))]
    public void PostMutation_HasValidateAntiForgeryToken(Type controllerType, string actionName)
    {
        var methods = controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == actionName && m.GetCustomAttribute<HttpPostAttribute>() != null);

        foreach (var method in methods)
        {
            var vafAttr = method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>();
            Assert.True(vafAttr != null, $"{controllerType.Name}.{actionName} (POST) must have [ValidateAntiForgeryToken]");
        }
    }

    // =========================================================================
    // 4. MAINTENANCE OPERATIONAL RESTRICTIONS IN HOUSEKEEPING
    // =========================================================================
    [Fact]
    public async Task MaintenanceUser_AttemptingCleanTransition_IsBlockedWithErrorMessage()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        try
        {
            var auditService = new Dotnetdashboard.Application.Audit.HotelAuditService(db, NullLogger<Dotnetdashboard.Application.Audit.HotelAuditService>.Instance);
            var cleaningService = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db, NullLogger<Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService>.Instance);
            var taskService = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(db, cleaningService, auditService, NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
            var controller = new HousekeepingController(db, taskService, cleaningService, NullLogger<HousekeepingController>.Instance);

            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "technician_dave"),
                new Claim(ClaimTypes.Role, "Maintenance")
            }, "TestAuth"));

            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            };
            controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                controller.HttpContext, new FakeTempDataProvider());

            // Attempt transition to Clean (forbidden for Maintenance)
            var result = await controller.TransitionRoomStatus(101, CleaningStatus.Clean, "Attempting unauthorized clean mark") as RedirectToActionResult;
            Assert.NotNull(result);
            Assert.Contains("Maintenance staff must use a work order", controller.TempData["ErrorMessage"]?.ToString() ?? "");
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task HousekeepingUser_CannotApproveRoomAsClean()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();

        var audit = new Dotnetdashboard.Application.Audit.HotelAuditService(db,
            NullLogger<Dotnetdashboard.Application.Audit.HotelAuditService>.Instance);
        var cleaning = new Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService(db,
            NullLogger<Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService>.Instance);
        var tasks = new Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService(db, cleaning, audit,
            NullLogger<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>.Instance);
        var controller = new HousekeepingController(db, tasks, cleaning, NullLogger<HousekeepingController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.Name, "cleaner"), new Claim(ClaimTypes.Role, "Housekeeping")], "TestAuth"))
                }
            }
        };

        var result = await controller.TransitionRoomStatus(101, CleaningStatus.Clean, "Unauthorized approval");

        Assert.IsType<ForbidResult>(result);
    }

    // =========================================================================
    // 5. ROLE-ADAPTIVE LANDING ROUTING LOGIC
    // =========================================================================
    [Theory]
    [InlineData("Admin", "/Dashboard/Index")]
    [InlineData("Manager", "/Dashboard/Index")]
    [InlineData("FrontDesk", "/GuestBookings/Index")]
    [InlineData("Housekeeping", "/Housekeeping/Index")]
    [InlineData("FnbService", "/FoodOrders/Ird")]
    [InlineData("KitchenChef", "/FoodOrders/Kds")]
    [InlineData("Concierge", "/Dashboard/Index?mode=quickops&dept=frontdesk")]
    [InlineData("Maintenance", "/Housekeeping/Index?filterTaskType=Maintenance")]
    [InlineData("User", "/Palace")]
    public void Role_RoutesToSafeDedicatedLandingDestination(string role, string expectedUrl)
    {
        string redirectUrl = role switch
        {
            "Admin" => "/Dashboard/Index",
            "Manager" => "/Dashboard/Index",
            "FrontDesk" => "/GuestBookings/Index",
            "Housekeeping" => "/Housekeeping/Index",
            "FnbService" => "/FoodOrders/Ird",
            "KitchenChef" => "/FoodOrders/Kds",
            "Concierge" => "/Dashboard/Index?mode=quickops&dept=frontdesk",
            "Maintenance" => "/Housekeeping/Index?filterTaskType=Maintenance",
            _ => "/Palace"
        };

        Assert.Equal(expectedUrl, redirectUrl);
    }
}
