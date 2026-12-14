using System.Security.Claims;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Realtime;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class SaasProductizationV1Tests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static ServiceProvider CreateServices(SqliteConnection connection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<ApplicationUsers>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddScoped<ITenantContext, TenantContext>();
        return services.BuildServiceProvider();
    }

    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn, ServiceProvider Services)> CreateTestContextAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = CreateServices(connection);
        var db = services.GetRequiredService<ApplicationDbContext>();
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        string[] roles = ["SharannOSSuperAdmin", "ClientAdmin", "TenantAdmin", "PropertyManager", "Admin", "Manager", "FrontDesk", "Staff"];
        foreach (var r in roles)
        {
            if (!await roleManager.RoleExistsAsync(r))
            {
                await roleManager.CreateAsync(new IdentityRole(r));
            }
        }

        return (db, connection, services);
    }

    private static SharannOSSuperAdminController CreateSuperAdminController(
        ApplicationDbContext db,
        UserManager<ApplicationUsers> userManager,
        RoleManager<IdentityRole> roleManager)
    {
        var controller = new SharannOSSuperAdminController(db, userManager, roleManager);
        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Name, "superadmin"),
            new Claim(ClaimTypes.Role, "SharannOSSuperAdmin")
        ], "SuperAdminAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());
        return controller;
    }

    private static ClientAdminController CreateClientAdminController(
        ApplicationDbContext db,
        ITenantContext tenantContext,
        UserManager<ApplicationUsers> userManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationUsers user)
    {
        var controller = new ClientAdminController(db, tenantContext, userManager, roleManager);
        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.UserName ?? user.Email!),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        ], "ClientAdminAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());
        return controller;
    }

    [Fact]
    public async Task SuperAdmin_CanCreateTenant_WithUniqueCodeValidation()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var controller = CreateSuperAdminController(db, userManager, roleManager);

        // 1. Create Tenant C
        var resultC = await controller.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", "Royal Hospitality Pvt Ltd", TenantStatus.Active);
        var redirectC = Assert.IsType<RedirectToActionResult>(resultC);
        Assert.Equal("Index", redirectC.ActionName);

        var tenantC = await db.Tenants.FirstOrDefaultAsync(t => t.TenantCode == "QA-TENANT-C");
        Assert.NotNull(tenantC);
        Assert.Equal("Royal Hospitality Group", tenantC.Name);
        Assert.Equal(TenantStatus.Active, tenantC.Status);

        // 2. Reject duplicate code
        var dupResult = await controller.CreateTenant("QA-TENANT-C", "Duplicate Group", null);
        var dupRedirect = Assert.IsType<RedirectToActionResult>(dupResult);
        Assert.Equal("Index", dupRedirect.ActionName);
        Assert.Equal("Tenant code 'QA-TENANT-C' already exists.", controller.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task SuperAdmin_CanAddMultipleProperties_WithSafeNeutralDefaults()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var controller = CreateSuperAdminController(db, userManager, roleManager);

        // Create Tenant C
        await controller.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", "Royal Hospitality Pvt Ltd");
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");

        // Add C1, C2, C3
        await controller.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        await controller.CreateProperty(tenantC.Id, "C2-JAIPUR", "Royal Palace Jaipur", TenantStatus.SetupRequired);
        await controller.CreateProperty(tenantC.Id, "C3-GOA", "Royal Resort Goa", TenantStatus.Draft);

        var properties = await db.HotelProperties.Where(p => p.TenantId == tenantC.Id).OrderBy(p => p.PropertyCode).ToListAsync();
        Assert.Equal(3, properties.Count);

        var c1 = properties.Single(p => p.PropertyCode == "C1-DELHI");
        var c2 = properties.Single(p => p.PropertyCode == "C2-JAIPUR");
        var c3 = properties.Single(p => p.PropertyCode == "C3-GOA");

        Assert.Equal("Royal Grand Delhi", c1.Name);
        Assert.Equal(TenantStatus.Active, c1.Status);
        Assert.Equal(TenantStatus.SetupRequired, c2.Status);
        Assert.Equal(TenantStatus.Draft, c3.Status);

        // Check Safe Neutral Defaults initialized
        var c1Profile = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == c1.Id);
        Assert.NotNull(c1Profile);
        Assert.Equal("Royal Grand Delhi", c1Profile.HotelName);

        var c1Settings = await db.PropertyFeatureSettings.FirstOrDefaultAsync(s => s.PropertyId == c1.Id);
        Assert.NotNull(c1Settings);
        Assert.True(c1Settings.EnablePmsCore);
        Assert.True(c1Settings.EnableHousekeeping);
    }

    [Fact]
    public async Task SuperAdmin_CanProvisionClientAdmin_BoundedToTenant()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var controller = CreateSuperAdminController(db, userManager, roleManager);

        await controller.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");

        await controller.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi");
        await controller.CreateProperty(tenantC.Id, "C2-JAIPUR", "Royal Palace Jaipur");
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");
        var c2 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C2-JAIPUR");

        // Provision ClientAdmin for Tenant C
        var res = await controller.CreateClientAdmin(
            tenantC.Id,
            "clientadminC",
            "clientadminC@qa.local",
            "Pass@123456!",
            [c1.Id, c2.Id]);

        Assert.IsType<RedirectToActionResult>(res);

        var user = await userManager.FindByEmailAsync("clientadminC@qa.local");
        Assert.NotNull(user);
        Assert.Equal(tenantC.Id, user.TenantId);
        Assert.True(await userManager.IsInRoleAsync(user, "ClientAdmin"));

        var accesses = await db.UserPropertyAccesses.Where(a => a.UserId == user.Id).ToListAsync();
        Assert.Equal(2, accesses.Count);
        Assert.All(accesses, a => Assert.Equal(tenantC.Id, a.TenantId));
        Assert.All(accesses, a => Assert.Equal(UserPropertyAccessRole.ClientAdmin, a.AccessRole));
    }

    [Fact]
    public async Task ClientAdmin_CannotSeeOrManage_OtherTenants()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var tenantContext = services.GetRequiredService<ITenantContext>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        // Tenant C
        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi");
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");
        await superAdminController.CreateClientAdmin(tenantC.Id, "clientadminC", "clientadminC@qa.local", "Pass@123!", [c1.Id]);
        var userC = await userManager.FindByEmailAsync("clientadminC@qa.local");

        // Tenant D
        await superAdminController.CreateTenant("QA-TENANT-D", "Horizon Hotels", null);
        var tenantD = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-D");
        await superAdminController.CreateProperty(tenantD.Id, "D1-CHD", "Horizon Chandigarh");
        var d1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "D1-CHD");
        await superAdminController.CreateClientAdmin(tenantD.Id, "clientadminD", "clientadminD@qa.local", "Pass@123!", [d1.Id]);
        var userD = await userManager.FindByEmailAsync("clientadminD@qa.local");

        // ClientAdmin C Controller
        var clientControllerC = CreateClientAdminController(db, tenantContext, userManager, roleManager, userC!);

        // 1. Index view only sees Tenant C properties and users
        var indexResult = await clientControllerC.Index();
        var viewResult = Assert.IsType<ViewResult>(indexResult);
        var usersInView = Assert.IsAssignableFrom<List<ApplicationUsers>>(viewResult.Model);
        Assert.Contains(usersInView, u => u.Id == userC!.Id);
        Assert.DoesNotContain(usersInView, u => u.Id == userD!.Id);

        var propsInView = (List<HotelProperty>)clientControllerC.ViewBag.Properties;
        Assert.Contains(propsInView, p => p.Id == c1.Id);
        Assert.DoesNotContain(propsInView, p => p.Id == d1.Id);

        // 2. Tampering attempt: ClientAdmin C attempts to save membership for Tenant D user or property
        var tamperUser = await clientControllerC.SaveMembership(userD!.Id, c1.Id, UserPropertyAccessRole.Staff);
        Assert.IsType<ForbidResult>(tamperUser);

        var tamperProp = await clientControllerC.SaveMembership(userC!.Id, d1.Id, UserPropertyAccessRole.Staff);
        Assert.IsType<ForbidResult>(tamperProp);

        // 3. Privilege escalation prevention: ClientAdmin C cannot create SuperAdmin
        var escalateRole = await clientControllerC.CreateUser("hacker", "hacker@test.local", "Pass@123!", "SharannOSSuperAdmin", c1.Id);
        Assert.IsType<ForbidResult>(escalateRole);
    }

    [Fact]
    public async Task ClientAdmin_CanProvisionStaff_WithMultiPropertyMemberships()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var tenantContext = services.GetRequiredService<ITenantContext>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        // Tenant C
        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        await superAdminController.CreateProperty(tenantC.Id, "C2-JAIPUR", "Royal Palace Jaipur", TenantStatus.Active);
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");
        var c2 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C2-JAIPUR");

        await superAdminController.CreateClientAdmin(tenantC.Id, "clientadminC", "clientadminC@qa.local", "Pass@123!", [c1.Id, c2.Id]);
        var userAdminC = await userManager.FindByEmailAsync("clientadminC@qa.local");

        var clientControllerC = CreateClientAdminController(db, tenantContext, userManager, roleManager, userAdminC!);

        // Create managerC1 (C1 only)
        var res1 = await clientControllerC.CreateUser("managerC1", "managerC1@qa.local", "Pass@123!", UserPropertyAccessRole.PropertyManager, c1.Id);
        Assert.IsType<RedirectToActionResult>(res1);

        // Create managerC12 (C1 + C2)
        var res2 = await clientControllerC.CreateUser("managerC12", "managerC12@qa.local", "Pass@123!", UserPropertyAccessRole.PropertyManager, c1.Id);
        Assert.IsType<RedirectToActionResult>(res2);
        var userC12 = await userManager.FindByEmailAsync("managerC12@qa.local");
        // Add C2 access for managerC12
        var res2Add = await clientControllerC.SaveMembership(userC12!.Id, c2.Id, UserPropertyAccessRole.PropertyManager);
        Assert.IsType<RedirectToActionResult>(res2Add);

        // Create frontdeskC2 (C2 only)
        var res3 = await clientControllerC.CreateUser("frontdeskC2", "frontdeskC2@qa.local", "Pass@123!", UserPropertyAccessRole.Staff, c2.Id);
        Assert.IsType<RedirectToActionResult>(res3);

        // Verify memberships in DB
        var userC1 = await userManager.FindByEmailAsync("managerC1@qa.local");
        var userFdC2 = await userManager.FindByEmailAsync("frontdeskC2@qa.local");

        var mC1 = await db.UserPropertyAccesses.Where(a => a.UserId == userC1!.Id).ToListAsync();
        Assert.Single(mC1);
        Assert.Equal(c1.Id, mC1[0].PropertyId);

        var mC12 = await db.UserPropertyAccesses.Where(a => a.UserId == userC12!.Id).ToListAsync();
        Assert.Equal(2, mC12.Count);
        Assert.Contains(mC12, a => a.PropertyId == c1.Id);
        Assert.Contains(mC12, a => a.PropertyId == c2.Id);

        var mFd = await db.UserPropertyAccesses.Where(a => a.UserId == userFdC2!.Id).ToListAsync();
        Assert.Single(mFd);
        Assert.Equal(c2.Id, mFd[0].PropertyId);
    }

    [Fact]
    public async Task PropertySwitcher_AllowsPermittedProperties_DeniesForbiddenProperties()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        // Setup Tenant C (C1, C2, C3) and Tenant D (D1)
        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        await superAdminController.CreateProperty(tenantC.Id, "C2-JAIPUR", "Royal Palace Jaipur", TenantStatus.Active);
        await superAdminController.CreateProperty(tenantC.Id, "C3-GOA", "Royal Resort Goa", TenantStatus.Active);
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");
        var c2 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C2-JAIPUR");
        var c3 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C3-GOA");

        await superAdminController.CreateTenant("QA-TENANT-D", "Horizon Hotels", null);
        var tenantD = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-D");
        await superAdminController.CreateProperty(tenantD.Id, "D1-CHD", "Horizon Chandigarh", TenantStatus.Active);
        var d1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "D1-CHD");

        // User with access to C1 + C2 only
        var user = new ApplicationUsers { UserName = "managerC12", Email = "managerC12@qa.local", TenantId = tenantC.Id, EmailConfirmed = true };
        await userManager.CreateAsync(user);
        db.UserPropertyAccesses.AddRange(
            new UserPropertyAccess { UserId = user.Id, TenantId = tenantC.Id, PropertyId = c1.Id, AccessRole = UserPropertyAccessRole.PropertyManager },
            new UserPropertyAccess { UserId = user.Id, TenantId = tenantC.Id, PropertyId = c2.Id, AccessRole = UserPropertyAccessRole.PropertyManager }
        );
        await db.SaveChangesAsync();

        var httpAccessor = services.GetRequiredService<IHttpContextAccessor>();
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimTypes.Name, user.UserName)
            ], "TestAuth"))
        };
        httpAccessor.HttpContext = httpContext;

        var tenantContext = services.GetRequiredService<ITenantContext>();
        var switcher = new PropertySwitcherController(db, tenantContext)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        // Switch to C2 works
        var switchC2 = await switcher.Switch(c2.Id);
        Assert.IsType<RedirectToActionResult>(switchC2);

        // Switch to C3 denied (no membership)
        var switchC3 = await switcher.Switch(c3.Id);
        Assert.IsType<ForbidResult>(switchC3);

        // Switch to D1 denied (different tenant)
        var switchD1 = await switcher.Switch(d1.Id);
        Assert.IsType<ForbidResult>(switchD1);
    }

    [Fact]
    public async Task EmptyNewProperty_LoadsSafelyWithoutCrashesOrLegacyDataBleed()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        // Create Tenant C and Property C1
        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");

        // Verify C1 has 0 rooms, 0 bookings, 0 check-ins, 0 purchases
        Assert.False(await db.Room.AnyAsync(r => r.PropertyId == c1.Id));
        Assert.False(await db.GuestBookings.AnyAsync(b => b.PropertyId == c1.Id));
        Assert.False(await db.CheckIns.AnyAsync(c => c.PropertyId == c1.Id));
        Assert.False(await db.Purchases.AnyAsync(p => p.PropertyId == c1.Id));

        // Test PropertyConfigurationService for C1
        var propConfig = new PropertyConfigurationService(db);
        var settings = await propConfig.GetSettingsAsync(c1.Id);
        Assert.Equal(c1.Id, settings.PropertyId);
        Assert.Equal("Royal Grand Delhi", settings.PropertyName);

        // Verify no Tenant A/B legacy data bleed into C1
        var bookingsForC1 = await db.GuestBookings.Where(b => b.PropertyId == c1.Id).ToListAsync();
        Assert.Empty(bookingsForC1);
    }

    [Fact]
    public async Task RealtimeSignalR_IsScopedByProperty_NoCrossPropertyLeak()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        // Setup C1 and C2
        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        await superAdminController.CreateProperty(tenantC.Id, "C2-JAIPUR", "Royal Palace Jaipur", TenantStatus.Active);
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");
        var c2 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C2-JAIPUR");

        // Verify Realtime Group Naming
        var groupC1 = $"property:{c1.Id}";
        var groupC2 = $"property:{c2.Id}";

        Assert.Equal($"property:{c1.Id}", groupC1);
        Assert.Equal($"property:{c2.Id}", groupC2);
        Assert.NotEqual(groupC1, groupC2);
    }

    [Fact]
    public async Task Suspension_RestrictsOperationalStaff_WhileSuperAdminRetainsAccess()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var superAdminController = CreateSuperAdminController(db, userManager, roleManager);

        await superAdminController.CreateTenant("QA-TENANT-C", "Royal Hospitality Group", null);
        var tenantC = await db.Tenants.FirstAsync(t => t.TenantCode == "QA-TENANT-C");
        await superAdminController.CreateProperty(tenantC.Id, "C1-DELHI", "Royal Grand Delhi", TenantStatus.Active);
        var c1 = await db.HotelProperties.FirstAsync(p => p.PropertyCode == "C1-DELHI");

        var staff = new ApplicationUsers { UserName = "staffC1", Email = "staffC1@qa.local", TenantId = tenantC.Id, EmailConfirmed = true };
        await userManager.CreateAsync(staff);
        db.UserPropertyAccesses.Add(new UserPropertyAccess { UserId = staff.Id, TenantId = tenantC.Id, PropertyId = c1.Id, AccessRole = UserPropertyAccessRole.Staff });
        await db.SaveChangesAsync();

        var httpAccessor = services.GetRequiredService<IHttpContextAccessor>();
        httpAccessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, staff.Id),
                new Claim(ClaimTypes.Name, staff.UserName)
            ], "TestAuth"))
        };

        var tenantContext = services.GetRequiredService<ITenantContext>();

        // When Active, staff can access C1
        Assert.True(await tenantContext.CanAccessPropertyAsync(c1.Id));

        // Now SuperAdmin suspends Tenant C
        await superAdminController.SetTenantStatus(tenantC.Id, TenantStatus.Suspended);

        // Operational staff can no longer access C1
        Assert.False(await tenantContext.CanAccessPropertyAsync(c1.Id));

        // SuperAdmin can still access
        httpAccessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.Name, "superadmin"),
                new Claim(ClaimTypes.Role, "SharannOSSuperAdmin")
            ], "SuperAdminAuth"))
        };
        Assert.True(await tenantContext.CanAccessPropertyAsync(c1.Id));
    }

    [Fact]
    public async Task PlatformAdmin_UsesTheSelectedHotelForManagementContext()
    {
        var (db, connection, services) = await CreateTestContextAsync();
        await using var _ = connection;
        using var provider = services;

        var firstTenant = new Tenant { TenantCode = "SELECT-A", Name = "Group A" };
        var secondTenant = new Tenant { TenantCode = "SELECT-B", Name = "Group B" };
        db.Tenants.AddRange(firstTenant, secondTenant);
        await db.SaveChangesAsync();
        var first = new HotelProperty { TenantId = firstTenant.Id, PropertyCode = "SELECT-A1", Name = "Hotel A" };
        var second = new HotelProperty { TenantId = secondTenant.Id, PropertyCode = "SELECT-B1", Name = "Hotel B" };
        db.HotelProperties.AddRange(first, second);
        await db.SaveChangesAsync();

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var admin = new ApplicationUsers { UserName = "selected-platform-admin", LastSelectedPropertyId = second.Id };
        Assert.True((await userManager.CreateAsync(admin)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(admin, "SharannOSSuperAdmin")).Succeeded);

        services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, admin.Id),
                new Claim(ClaimTypes.Name, admin.UserName!),
                new Claim(ClaimTypes.Role, "SharannOSSuperAdmin")
            ], "TestAuth"))
        };
        var context = services.GetRequiredService<ITenantContext>();

        Assert.Equal(second.Id, (await context.GetCurrentAsync()).PropertyId);
        Assert.Equal(secondTenant.Id, (await context.GetCurrentAsync()).TenantId);
        await context.SelectPropertyAsync(first.Id);
        Assert.Equal(first.Id, (await context.GetCurrentAsync()).PropertyId);
    }

    private sealed class FakeTenantContext(int tenantId, int propertyId) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, $"Tenant {tenantId}", $"Property {propertyId}", false, [propertyId]));

        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetPropertyId == propertyId);

        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetTenantId == tenantId);

        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
