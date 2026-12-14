using System.Security.Claims;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class PropertySetupWizardTests
{
    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class DummyWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "SharannOS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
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
        services.AddScoped<PropertyConfigurationService>();
        services.AddScoped<HotelAuditService>();
        services.AddScoped<PropertyReadinessEvaluator>();

        var configDict = new Dictionary<string, string?>
        {
            { "Payments:Cashfree:Enabled", "false" },
            { "Payments:Cashfree:Environment", "sandbox" },
            { "Smtp:Host", "smtp.example.com" },
            { "Automation:WhatsApp:Enabled", "true" },
            { "Automation:WhatsApp:PhoneNumberId", "10987654321" }
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(configDict).Build();
        services.AddSingleton<IConfiguration>(config);
        services.Configure<CashfreeOptions>(config.GetSection("Payments:Cashfree"));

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

    private static PropertySetupController CreateController(
        ApplicationDbContext db,
        ServiceProvider services,
        ClaimsPrincipal userPrincipal)
    {
        var httpContext = new DefaultHttpContext { User = userPrincipal };
        var httpAccessor = services.GetRequiredService<IHttpContextAccessor>();
        httpAccessor.HttpContext = httpContext;

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var tenantContext = services.GetRequiredService<ITenantContext>();
        var readinessEvaluator = services.GetRequiredService<PropertyReadinessEvaluator>();
        var configService = services.GetRequiredService<PropertyConfigurationService>();
        var auditService = services.GetRequiredService<HotelAuditService>();
        var config = services.GetRequiredService<IConfiguration>();
        var cfOptions = services.GetRequiredService<IOptions<CashfreeOptions>>();
        var env = new DummyWebHostEnvironment();

        var controller = new PropertySetupController(
            db,
            tenantContext,
            userManager,
            readinessEvaluator,
            configService,
            auditService,
            config,
            env,
            null, // AutomationEngine optional in controller
            cfOptions,
            NullLogger<PropertySetupController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider())
        };

        return controller;
    }

    [Fact]
    public async Task Security_ClientAdminC_CanConfigurePropertyC1_ButForbiddenForPropertyD1()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        // Seed Tenant C & D
        var tenantC = new Tenant { Id = 10, TenantCode = "TEN-C", Name = "Tenant C Hotels", Status = TenantStatus.Active };
        var tenantD = new Tenant { Id = 20, TenantCode = "TEN-D", Name = "Tenant D Hotels", Status = TenantStatus.Active };
        var propC1 = new HotelProperty { Id = 101, TenantId = 10, PropertyCode = "C1", Name = "Hotel C1", Status = TenantStatus.Active };
        var propD1 = new HotelProperty { Id = 201, TenantId = 20, PropertyCode = "D1", Name = "Hotel D1", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantC, tenantD);
        db.HotelProperties.AddRange(propC1, propD1);
        await db.SaveChangesAsync();

        // Create ClientAdmin C
        var userC = new ApplicationUsers { Id = "user-c-admin", UserName = "adminC", Email = "c@hotels.com", TenantId = 10 };
        await userManager.CreateAsync(userC, "Password123!");
        await userManager.AddToRoleAsync(userC, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userC.Id),
            new Claim(ClaimTypes.Name, userC.UserName),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // 1. Configure C1 (Allowed)
        var resultC1 = await controller.Index(propC1.Id);
        var viewResultC1 = Assert.IsType<ViewResult>(resultC1);
        Assert.NotNull(viewResultC1.Model);

        // 2. Configure D1 (Forbidden - Cross-tenant protection)
        var resultD1 = await controller.Index(propD1.Id);
        Assert.IsType<ForbidResult>(resultD1);

        // 3. Post to D1 (Forbidden)
        var postResult = await controller.SaveIdentity(propD1.Id, "Hacked D1", "D1", "Hacked Address", "City", "City", "State", "India", "000000", "123", "a@b.com", "", "UTC", "INR");
        Assert.IsType<ForbidResult>(postResult);
    }

    [Fact]
    public async Task Security_PropertyManager_CanConfigureAssignedProperty_DeniedUnassignedProperty()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenantC = new Tenant { Id = 10, TenantCode = "TEN-C", Name = "Tenant C Hotels", Status = TenantStatus.Active };
        var propC1 = new HotelProperty { Id = 101, TenantId = 10, PropertyCode = "C1", Name = "Hotel C1", Status = TenantStatus.Active };
        var propC2 = new HotelProperty { Id = 102, TenantId = 10, PropertyCode = "C2", Name = "Hotel C2", Status = TenantStatus.Active };
        db.Tenants.Add(tenantC);
        db.HotelProperties.AddRange(propC1, propC2);
        await db.SaveChangesAsync();

        var mgr = new ApplicationUsers { Id = "mgr-c1", UserName = "managerC1", Email = "mgr@c1.com", TenantId = 10 };
        await userManager.CreateAsync(mgr, "Password123!");
        await userManager.AddToRoleAsync(mgr, "PropertyManager");

        // Assign only to C1
        db.UserPropertyAccesses.Add(new UserPropertyAccess
        {
            UserId = mgr.Id,
            TenantId = 10,
            PropertyId = propC1.Id,
            AccessRole = UserPropertyAccessRole.PropertyManager,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, mgr.Id),
            new Claim(ClaimTypes.Name, mgr.UserName),
            new Claim(ClaimTypes.Role, "PropertyManager")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // C1 is allowed
        var resC1 = await controller.Index(propC1.Id);
        Assert.IsType<ViewResult>(resC1);

        // C2 is denied (unassigned property)
        var resC2 = await controller.Index(propC2.Id);
        Assert.IsType<ForbidResult>(resC2);
    }

    [Fact]
    public async Task Security_FrontDesk_AttemptingPropertyConfiguration_IsDenied()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenant = new Tenant { Id = 30, TenantCode = "TEN-30", Name = "Hotel Co 30", Status = TenantStatus.Active };
        var prop = new HotelProperty { Id = 301, TenantId = 30, PropertyCode = "P301", Name = "Property 301", Status = TenantStatus.Active };
        db.Tenants.Add(tenant);
        db.HotelProperties.Add(prop);
        await db.SaveChangesAsync();

        var fd = new ApplicationUsers { Id = "fd-user", UserName = "frontdesk", Email = "fd@hotel.com", TenantId = 30 };
        await userManager.CreateAsync(fd, "Password123!");
        await userManager.AddToRoleAsync(fd, "FrontDesk");

        db.UserPropertyAccesses.Add(new UserPropertyAccess
        {
            UserId = fd.Id,
            TenantId = 30,
            PropertyId = 301,
            AccessRole = UserPropertyAccessRole.Staff,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, fd.Id),
            new Claim(ClaimTypes.Name, fd.UserName),
            new Claim(ClaimTypes.Role, "FrontDesk")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        var result = await controller.Index(prop.Id);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task RoomInventory_SingleAndBulkCreation_RespectsPropertyOwnership_AndForeignCategoryRejection()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenant = new Tenant { Id = 40, TenantCode = "TEN-40", Name = "Hotel Co 40", Status = TenantStatus.Active };
        var prop1 = new HotelProperty { Id = 401, TenantId = 40, PropertyCode = "P401", Name = "Hotel 401", Status = TenantStatus.Active };
        var prop2 = new HotelProperty { Id = 402, TenantId = 40, PropertyCode = "P402", Name = "Hotel 402", Status = TenantStatus.Active };
        db.Tenants.Add(tenant);
        db.HotelProperties.AddRange(prop1, prop2);

        var catP1 = new RoomCategory { Id = 410, PropertyId = 401, CategoryName = "Deluxe", ShortCode = "DLX", BasePrice = 4500 };
        var catP2 = new RoomCategory { Id = 420, PropertyId = 402, CategoryName = "Executive", ShortCode = "EXE", BasePrice = 8000 };
        db.RoomCategories.AddRange(catP1, catP2);
        await db.SaveChangesAsync();

        var admin = new ApplicationUsers { Id = "admin-40", UserName = "admin40", TenantId = 40 };
        await userManager.CreateAsync(admin, "Password123!");
        await userManager.AddToRoleAsync(admin, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // 1. Create single room with valid category on Property 401
        var res1 = await controller.CreateRoom(401, "101", catP1.Id, 1, "King", 4500, 101);
        var red1 = Assert.IsType<RedirectToActionResult>(res1);
        Assert.Equal(5, red1.RouteValues?["step"]);

        var room101 = await db.Room.FirstOrDefaultAsync(r => r.PropertyId == 401 && r.Name == "101");
        Assert.NotNull(room101);
        Assert.Equal(401, room101.PropertyId);
        Assert.Equal(1, room101.QrKeyVersion);
        Assert.Equal(1, room101.Status); // Active

        // 2. Foreign category rejection: Attempt to create room on Property 401 with Property 402's category
        await controller.CreateRoom(401, "102", catP2.Id, 1, "King", 8000, 102);
        var room102 = await db.Room.FirstOrDefaultAsync(r => r.PropertyId == 401 && r.Name == "102");
        Assert.Null(room102); // Must be rejected!

        // 3. Bulk create rooms 201 to 205 on Property 401
        var bulkRes = await controller.BulkCreateRooms(401, catP1.Id, 2, 201, 205, "", "King", 4500, 200);
        Assert.IsType<RedirectToActionResult>(bulkRes);

        var bulkRooms = await db.Room.Where(r => r.PropertyId == 401 && r.Floor == 2).OrderBy(r => r.Name).ToListAsync();
        Assert.Equal(5, bulkRooms.Count);
        Assert.All(bulkRooms, r => Assert.Equal(401, r.PropertyId));
        Assert.All(bulkRooms, r => Assert.Equal(1, r.QrKeyVersion));
    }

    [Fact]
    public async Task ActivateProperty_CannotOverridePlatformSuspensionOrInactivation()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var tenant = new Tenant { Id = 72, TenantCode = "TEN-72", Name = "Hotel Group 72", Status = TenantStatus.Active };
        var property = new HotelProperty { Id = 721, TenantId = 72, PropertyCode = "P721", Name = "Hotel 721", Status = TenantStatus.Suspended };
        db.Tenants.Add(tenant);
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var admin = new ApplicationUsers { Id = "admin-72", UserName = "admin72", TenantId = 72 };
        await userManager.CreateAsync(admin, "Password123!");
        await userManager.AddToRoleAsync(admin, "ClientAdmin");
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));
        var controller = CreateController(db, services, principal);

        Assert.IsType<ForbidResult>(await controller.ActivateProperty(property.Id));
        Assert.Equal(TenantStatus.Suspended, property.Status);

        property.Status = TenantStatus.Inactive;
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await controller.ActivateProperty(property.Id));
        Assert.Equal(TenantStatus.Inactive, property.Status);

        property.Status = TenantStatus.SetupRequired;
        tenant.Status = TenantStatus.Suspended;
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await controller.ActivateProperty(property.Id));
        Assert.Equal(TenantStatus.SetupRequired, property.Status);
    }

    [Fact]
    public async Task Readiness_RequiresUsableRoomAndActiveStaffFromSameTenant()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        db.Tenants.Add(new Tenant { Id = 71, TenantCode = "TEN-71", Name = "Hotel Group 71", Status = TenantStatus.Active });
        db.HotelProperties.Add(new HotelProperty { Id = 711, TenantId = 71, PropertyCode = "P711", Name = "Hotel 711", Status = TenantStatus.SetupRequired });
        var category = new RoomCategory { PropertyId = 711, CategoryName = "Deluxe", ShortCode = "DLX", IsActive = false };
        db.RoomCategories.Add(category);
        await db.SaveChangesAsync();
        db.Room.Add(new Room { PropertyId = 711, RoomCategoryId = category.Id, Name = "101", Status = 1 });

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var suspended = new ApplicationUsers { Id = "suspended-711", UserName = "suspended711", TenantId = 71, status = "0" };
        await userManager.CreateAsync(suspended, "Password123!");
        db.UserPropertyAccesses.Add(new UserPropertyAccess
        {
            UserId = suspended.Id, TenantId = 71, PropertyId = 711,
            AccessRole = UserPropertyAccessRole.Staff, IsActive = true
        });
        await db.SaveChangesAsync();

        var evaluator = services.GetRequiredService<PropertyReadinessEvaluator>();
        var unready = await evaluator.EvaluateAsync(711);
        Assert.Equal(ReadinessStatus.SetupRequired, unready.Items.Single(i => i.Name == "Active Room Inventory").Status);
        Assert.Equal(ReadinessStatus.SetupRequired, unready.Items.Single(i => i.Name == "Operational Staff Memberships").Status);

        category.IsActive = true;
        suspended.status = "1";
        await db.SaveChangesAsync();
        var ready = await evaluator.EvaluateAsync(711);
        Assert.Equal(ReadinessStatus.Ready, ready.Items.Single(i => i.Name == "Active Room Inventory").Status);
        Assert.Equal(ReadinessStatus.Ready, ready.Items.Single(i => i.Name == "Operational Staff Memberships").Status);
    }

    [Fact]
    public async Task ReadinessEngine_AndActivation_BlocksOnMissingRequirements_ActivatesWhenSatisfied()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenant = new Tenant { Id = 50, TenantCode = "TEN-E", Name = "Tenant E", Status = TenantStatus.Active };
        var propE1 = new HotelProperty { Id = 501, TenantId = 50, PropertyCode = "E1", Name = "Hotel E1", Status = TenantStatus.SetupRequired };
        db.Tenants.Add(tenant);
        db.HotelProperties.Add(propE1);
        await db.SaveChangesAsync();

        var admin = new ApplicationUsers { Id = "admin-e", UserName = "adminE", TenantId = 50 };
        await userManager.CreateAsync(admin, "Password123!");
        await userManager.AddToRoleAsync(admin, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // 1. Initial State -> Should NOT be ready for activation (No identity, rooms, staff, etc.)
        var actAttempt1 = await controller.ActivateProperty(propE1.Id);
        Assert.IsType<RedirectToActionResult>(actAttempt1);
        var unreadyProp = await db.HotelProperties.FindAsync(propE1.Id);
        Assert.Equal(TenantStatus.SetupRequired, unreadyProp!.Status); // Blocked!

        // 2. Fulfill requirements step-by-step
        // Identity
        await controller.SaveIdentity(propE1.Id, "E1 Luxury Hotel", "E1", "100 Palace Road", "Jaipur", "Jaipur", "Rajasthan", "India", "302001", "+919876543210", "e1@hotel.com", "https://e1.com", "Asia/Kolkata", "INR");
        // Legal & Tax
        await controller.SaveLegalTax(propE1.Id, "E1 Hospitality Ltd", "100 Palace Road", "08ABCDE1234F1Z5", "ABCDE1234F", "CIN123", 12m, 18m, 7500m, 5m, 18m);
        // Policies
        await controller.SaveStayPolicies(propE1.Id, "14:00", "11:00");
        // Category & Rooms
        await controller.CreateRoomCategory(propE1.Id, "Royal Suite", "RYS", 9000m, 2, "King Bed", "Luxury suite");
        var cat = await db.RoomCategories.FirstAsync(c => c.PropertyId == propE1.Id);
        await controller.CreateRoom(propE1.Id, "101", cat.Id, 1, "King", 9000, 101);
        // Staff assignment
        await controller.AssignStaff(propE1.Id, admin.Id, UserPropertyAccessRole.PropertyManager);
        // Finance
        await controller.SaveFinance(propE1.Id, "E1INV");

        // 3. Re-evaluate and Activate
        var actAttempt2 = await controller.ActivateProperty(propE1.Id);
        var actRedirect = Assert.IsType<RedirectToActionResult>(actAttempt2);
        Assert.Equal(13, actRedirect.RouteValues?["step"]);

        var activeProp = await db.HotelProperties.FindAsync(propE1.Id);
        Assert.Equal(TenantStatus.Active, activeProp!.Status); // Activated!
    }

    [Fact]
    public async Task SaveModules_OnlyChangesVisibleSwitches_AndCanDisableDefaultOnService()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var tenant = new Tenant { Id = 61, TenantCode = "TEN-F61", Name = "Tenant F", Status = TenantStatus.Active };
        var property = new HotelProperty { Id = 611, TenantId = 61, PropertyCode = "F1", Name = "F1 Hotel", Status = TenantStatus.Active };
        db.Tenants.Add(tenant);
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();
        var admin = new ApplicationUsers { Id = "admin-f61", UserName = "adminF61", TenantId = 61 };
        await userManager.CreateAsync(admin, "Password123!");
        await userManager.AddToRoleAsync(admin, "ClientAdmin");
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var config = services.GetRequiredService<PropertyConfigurationService>();
        var settings = await config.GetSettingsAsync(property.Id);
        settings.EnableLostAndFound = false;
        settings.EnableBanquets = true;
        settings.EnableMinibar = false;
        await config.UpdateSettingsAsync(settings);

        var controller = CreateController(db, services, principal);
        await controller.SaveModules(property.Id, new PropertyFeatureSettings
        {
            PropertyId = property.Id,
            EnableGuestRequests = false,
            EnableConcierge = false,
            EnableMinibar = false,
            EnableRestaurantPos = false,
            EnableRoomService = false
        });

        var saved = await config.GetSettingsAsync(property.Id);
        Assert.False(saved.EnableGuestRequests);
        Assert.False(saved.EnableConcierge);
        Assert.False(saved.EnableRestaurantPos);
        Assert.False(saved.EnableRoomService);
        Assert.False(saved.EnableLostAndFound);
        Assert.True(saved.EnableBanquets);
        Assert.False(saved.EnableMinibar);
        Assert.True(saved.EnablePmsCore);
        Assert.True(saved.EnableHousekeeping);
        Assert.True(saved.EnableFolioLedger);
        Assert.True(saved.EnableGuestCrm);
    }

    [Fact]
    public async Task PropertyIsolation_E1_vs_E2_ConfigIndependence()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenant = new Tenant { Id = 60, TenantCode = "TEN-E60", Name = "Tenant E60", Status = TenantStatus.Active };
        var propE1 = new HotelProperty { Id = 601, TenantId = 60, PropertyCode = "E1", Name = "E1 Hotel", Status = TenantStatus.Active };
        var propE2 = new HotelProperty { Id = 602, TenantId = 60, PropertyCode = "E2", Name = "E2 Hotel", Status = TenantStatus.Active };
        db.Tenants.Add(tenant);
        db.HotelProperties.AddRange(propE1, propE2);
        await db.SaveChangesAsync();

        var admin = new ApplicationUsers { Id = "admin-e60", UserName = "adminE60", TenantId = 60 };
        await userManager.CreateAsync(admin, "Password123!");
        await userManager.AddToRoleAsync(admin, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, admin.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // Configure E1: Dining ON, Spa OFF, Valet ON, Prefix E1INV
        await controller.SaveModules(propE1.Id, new PropertyFeatureSettings
        {
            PropertyId = propE1.Id,
            EnableRestaurantPos = true,
            EnableRoomService = true,
            EnableSpaModule = false,
            EnableValetParking = true
        });
        await controller.SaveFinance(propE1.Id, "E1INV");

        // Configure E2: Dining ON, Spa ON, Valet OFF, Prefix E2INV
        await controller.SaveModules(propE2.Id, new PropertyFeatureSettings
        {
            PropertyId = propE2.Id,
            EnableRestaurantPos = true,
            EnableRoomService = true,
            EnableSpaModule = true,
            EnableValetParking = false
        });
        await controller.SaveFinance(propE2.Id, "E2INV");

        // Verify E1 settings
        var configSvc = new PropertyConfigurationService(db);
        var e1Modules = await configSvc.GetSettingsAsync(propE1.Id);
        var e2Modules = await configSvc.GetSettingsAsync(propE2.Id);

        Assert.False(e1Modules.EnableSpaModule);
        Assert.True(e1Modules.EnableValetParking);

        Assert.True(e2Modules.EnableSpaModule);
        Assert.False(e2Modules.EnableValetParking);

        var e1Prof = await db.CompanyProfiles.FirstAsync(c => c.PropertyId == propE1.Id);
        var e2Prof = await db.CompanyProfiles.FirstAsync(c => c.PropertyId == propE2.Id);

        Assert.Equal("E1INV", e1Prof.InvoicePrefix);
        Assert.Equal("E2INV", e2Prof.InvoicePrefix);
    }

    [Fact]
    public async Task HistoricalSafety_UpdatingPropertySettings_DoesNotAlterHistoricalInvoicesOrFolios()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var audit = services.GetRequiredService<HotelAuditService>();
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);

        var tenant = new Tenant { Id = 70, TenantCode = "TEN-70", Name = "Hotel Co 70", Status = TenantStatus.Active };
        var prop = new HotelProperty { Id = 701, TenantId = 70, PropertyCode = "P701", Name = "Hotel 701", Status = TenantStatus.Active };
        db.Tenants.Add(tenant);
        db.HotelProperties.Add(prop);
        var profile = new CompanyProfile { PropertyId = 701, HotelName = "Original Hotel", InvoicePrefix = "INV" };
        db.CompanyProfiles.Add(profile);

        // Create Stay & Folio & Invoice
        var stay = new CheckIn { Id = 7001, PropertyId = 701, GuestName = "Lord Curzon", CheckInDate = DateTime.UtcNow.AddDays(-2), CheckOutDate = DateTime.UtcNow };
        db.CheckIns.Add(stay);

        var folio = new Folio
        {
            Id = 7010,
            CheckInId = 7001,
            GuestName = "Lord Curzon",
            RoomName = "101"
        };
        folio.Items.Add(new FolioItem { Type = FolioItemType.RoomCharge, Description = "Room Night", Quantity = 1, UnitPrice = 10000m, TaxAmount = 1200m, NetAmount = 11200m });
        folio.Payments.Add(new StayPayment { CheckInId = 7001, Amount = 11200m, Method = "Cash", Status = PaymentStatus.Settled, Reference = "REC-01" });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // Issue Invoice under original prefix
        var originalInvoice = await invoiceService.GenerateInvoiceForFolioAsync(folio.Id, "Staff");
        var savedInvoiceNumber = originalInvoice.InvoiceNumber;
        Assert.StartsWith("INV-", savedInvoiceNumber);

        // NOW MUTATE PROPERTY CONFIGURATION: Change prefix to "LUXURY" and tax rates
        profile.InvoicePrefix = "LUXURY";
        profile.RoomStandardTaxRate = 28m;
        profile.HotelName = "Renamed Luxury Palace";
        await db.SaveChangesAsync();

        // Verify Historical Invoice record in database remains 100% UNCHANGED
        var historicalInvoice = await db.Invoices.FirstOrDefaultAsync(i => i.FolioId == folio.Id);
        Assert.NotNull(historicalInvoice);
        Assert.Equal(savedInvoiceNumber, historicalInvoice.InvoiceNumber); // Prefix did not rewrite!
        Assert.Equal(11200m, historicalInvoice.GrandTotal); // Totals did not recalculate!
        Assert.Equal(1200m, historicalInvoice.TaxAmount);
    }

    [Fact]
    public async Task SharannFlagship_CannotBeRenamed_ViaDirectPost_PreservesAuthoritativeValues()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        // Property 1 is the default seeded flagship property
        var flagship = await db.HotelProperties.SingleAsync(p => p.Id == 1);
        Assert.Equal("SHARANN-PALACE", flagship.PropertyCode);

        // SuperAdmin / Admin caller
        var superAdmin = new ApplicationUsers { Id = "sa-01", UserName = "superadmin", Email = "sa@sharanngroup.local" };
        await userManager.CreateAsync(superAdmin, "Password123!");
        await userManager.AddToRoleAsync(superAdmin, "SharannOSSuperAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, superAdmin.Id),
            new Claim(ClaimTypes.Name, superAdmin.UserName),
            new Claim(ClaimTypes.Role, "SharannOSSuperAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // Direct POST attempting to overwrite flagship name and property code
        var result = await controller.SaveIdentity(
            propertyId: 1,
            hotelName: "Hacked Third Party Hotel",
            propertyCode: "THIRD-PARTY-CODE",
            address: "123 Palace Way",
            district: "Udaipur",
            city: "Udaipur",
            state: "Rajasthan",
            country: "India",
            pincode: "313001",
            contactNo: "+91 9999999999",
            email: "admin@palace.local",
            web: "https://www.sharannpalace.com",
            timezone: "Asia/Kolkata",
            currency: "INR");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(PropertySetupController.Index), redirect.ActionName);

        // Reload property and profile from DB
        var reloadedProp = await db.HotelProperties.AsNoTracking().SingleAsync(p => p.Id == 1);
        Assert.Equal("Sharann Luxury Palace", reloadedProp.Name);
        Assert.Equal("SHARANN-PALACE", reloadedProp.PropertyCode);

        var reloadedProfile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.PropertyId == 1);
        if (reloadedProfile != null)
        {
            Assert.Equal("Sharann Luxury Palace", reloadedProfile.HotelName);
        }
    }

    [Fact]
    public async Task ClientProperty_CanBeRenamed_ByAuthorizedClientAdmin()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenantX = new Tenant { Id = 35, TenantCode = "TEN-X", Name = "Client Group X", Status = TenantStatus.Active };
        var propX1 = new HotelProperty { Id = 3501, TenantId = 35, PropertyCode = "X1-RESORT", Name = "Initial Hotel Name", Status = TenantStatus.Active };
        db.Tenants.Add(tenantX);
        db.HotelProperties.Add(propX1);
        await db.SaveChangesAsync();

        var clientAdminUser = new ApplicationUsers { Id = "ca-x", UserName = "adminX", Email = "admin@x.local", TenantId = 35 };
        await userManager.CreateAsync(clientAdminUser, "Password123!");
        await userManager.AddToRoleAsync(clientAdminUser, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, clientAdminUser.Id),
            new Claim(ClaimTypes.Name, clientAdminUser.UserName),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // Legitimate rename by authorized tenant admin
        var result = await controller.SaveIdentity(
            propertyId: 3501,
            hotelName: "Grand Horizon Palace & Spa",
            propertyCode: "X1-RESORT",
            address: "456 Mountain Rd",
            district: "Shimla",
            city: "Shimla",
            state: "Himachal Pradesh",
            country: "India",
            pincode: "171001",
            contactNo: "+91 8888888888",
            email: "contact@grandhorizon.local",
            web: "https://www.grandhorizon.com",
            timezone: "Asia/Kolkata",
            currency: "INR");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(PropertySetupController.Index), redirect.ActionName);

        // Verify client property was successfully updated
        var reloadedProp = await db.HotelProperties.AsNoTracking().SingleAsync(p => p.Id == 3501);
        Assert.Equal("Grand Horizon Palace & Spa", reloadedProp.Name);
    }

    [Fact]
    public async Task CrossTenant_SaveIdentity_ReturnsForbid_AndDoesNotMutateProperty()
    {
        var (db, conn, services) = await CreateTestContextAsync();
        using var _ = conn;
        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var tenantA = new Tenant { Id = 40, TenantCode = "TEN-A", Name = "Group A", Status = TenantStatus.Active };
        var tenantB = new Tenant { Id = 50, TenantCode = "TEN-B", Name = "Group B", Status = TenantStatus.Active };
        var propA = new HotelProperty { Id = 4001, TenantId = 40, PropertyCode = "A-HOTEL", Name = "Group A Hotel", Status = TenantStatus.Active };
        var propB = new HotelProperty { Id = 5001, TenantId = 50, PropertyCode = "B-HOTEL", Name = "Group B Hotel", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantA, tenantB);
        db.HotelProperties.AddRange(propA, propB);
        await db.SaveChangesAsync();

        // ClientAdmin for Tenant A only
        var userA = new ApplicationUsers { Id = "admin-a", UserName = "adminA", Email = "a@hotels.com", TenantId = 40 };
        await userManager.CreateAsync(userA, "Password123!");
        await userManager.AddToRoleAsync(userA, "ClientAdmin");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userA.Id),
            new Claim(ClaimTypes.Name, userA.UserName),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        var controller = CreateController(db, services, principal);

        // 1. Attempt to tamper Tenant B property
        var resultB = await controller.SaveIdentity(
            propertyId: 5001,
            hotelName: "Tampered Hotel Name",
            propertyCode: "TAMPERED",
            address: "Nowhere",
            district: "None",
            city: "None",
            state: "None",
            country: "India",
            pincode: "000000",
            contactNo: "",
            email: "hack@bad.local",
            web: "https://bad.local",
            timezone: "UTC",
            currency: "INR");

        Assert.IsType<ForbidResult>(resultB);

        var unchangedB = await db.HotelProperties.AsNoTracking().SingleAsync(p => p.Id == 5001);
        Assert.Equal("Group B Hotel", unchangedB.Name);

        // 2. Attempt to tamper Flagship property (Tenant 1)
        var resultFlagship = await controller.SaveIdentity(
            propertyId: 1,
            hotelName: "Tampered Flagship",
            propertyCode: "TAMPERED",
            address: "Nowhere",
            district: "None",
            city: "None",
            state: "None",
            country: "India",
            pincode: "000000",
            contactNo: "",
            email: "hack@bad.local",
            web: "https://bad.local",
            timezone: "UTC",
            currency: "INR");

        Assert.IsType<ForbidResult>(resultFlagship);

        var unchangedFlagship = await db.HotelProperties.AsNoTracking().SingleAsync(p => p.Id == 1);
        Assert.Equal("Sharann Luxury Palace", unchangedFlagship.Name);
    }
}
