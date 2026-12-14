using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Interface;
using Dotnetdashboard.ViewModels.Staff;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using Xunit;

namespace SharannOS.Tests;

public class DummyEmailSender : IEmailSender
{
    public Task<bool> EmailSendAsync(string email, string subject, string message) => Task.FromResult(true);
}

public class DummyWebHostEnvironment : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = string.Empty;
    public IFileProvider WebRootFileProvider { get; set; } = null!;
    public string EnvironmentName { get; set; } = "Testing";
    public string ApplicationName { get; set; } = "SharannOS";
    public string ContentRootPath { get; set; } = string.Empty;
    public IFileProvider ContentRootFileProvider { get; set; } = null!;
}

public class StaffDirectoryTests
{
    private sealed class StaffTenantContext(int tenantId, int propertyId) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, "Tenant", "Hotel", false, [propertyId]));
        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetPropertyId == propertyId);
        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetTenantId == tenantId);
        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task StaffDirectory_ScopesRosterAndProfileToAssignedHotel()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var tenantA = new Tenant { TenantCode = "STAFF-A", Name = "Staff Tenant A", Status = TenantStatus.Active };
        var tenantB = new Tenant { TenantCode = "STAFF-B", Name = "Staff Tenant B", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();
        var hotelA = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "STAFF-A1", Name = "Hotel A", Status = TenantStatus.Active };
        var hotelB = new HotelProperty { TenantId = tenantB.Id, PropertyCode = "STAFF-B1", Name = "Hotel B", Status = TenantStatus.Active };
        db.HotelProperties.AddRange(hotelA, hotelB);
        await db.SaveChangesAsync();
        var admin = new ApplicationUsers { UserName = "staff-admin-a", Email = "staff-admin-a@qa.local", TenantId = tenantA.Id, Name = "Admin A" };
        var local = new ApplicationUsers { UserName = "staff-local-a", Email = "staff-local-a@qa.local", TenantId = tenantA.Id, Name = "Local A" };
        var foreign = new ApplicationUsers { UserName = "staff-foreign-b", Email = "staff-foreign-b@qa.local", TenantId = tenantB.Id, Name = "Foreign B" };
        foreach (var user in new[] { admin, local, foreign }) await users.CreateAsync(user, "Password123!");
        await users.AddToRoleAsync(admin, "Admin");
        db.UserPropertyAccesses.AddRange(
            new UserPropertyAccess { UserId = admin.Id, TenantId = tenantA.Id, PropertyId = hotelA.Id, AccessRole = UserPropertyAccessRole.PropertyManager, IsActive = true },
            new UserPropertyAccess { UserId = local.Id, TenantId = tenantA.Id, PropertyId = hotelA.Id, AccessRole = UserPropertyAccessRole.Staff, IsActive = true },
            new UserPropertyAccess { UserId = foreign.Id, TenantId = tenantB.Id, PropertyId = hotelB.Id, AccessRole = UserPropertyAccessRole.Staff, IsActive = true });
        await db.SaveChangesAsync();

        var controller = new AdminAuthController(users,
            scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>(),
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
            scope.ServiceProvider.GetRequiredService<IEmailSender>(),
            scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>(), db,
            new StaffTenantContext(tenantA.Id, hotelA.Id));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, admin.Id), new Claim(ClaimTypes.Role, "Admin")], "TestAuth"))
        } };

        var roster = Assert.IsType<StaffDirectoryViewModel>(Assert.IsType<ViewResult>(await controller.RegisterView(null, null, null)).Model);
        Assert.True(roster.CanManageStaff);
        Assert.Contains(roster.Personnel, p => p.Id == local.Id);
        Assert.DoesNotContain(roster.Personnel, p => p.Id == foreign.Id);
        Assert.Contains("false", System.Text.Json.JsonSerializer.Serialize(Assert.IsType<JsonResult>(await controller.StaffProfile(foreign.Id)).Value), StringComparison.OrdinalIgnoreCase);

        controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, admin.Id), new Claim(ClaimTypes.Role, "ClientAdmin")], "TestAuth"));
        var tenantRoster = Assert.IsType<StaffDirectoryViewModel>(Assert.IsType<ViewResult>(await controller.RegisterView(null, null, null)).Model);
        Assert.False(tenantRoster.CanManageStaff);
    }

    private static async Task<(ServiceProvider Services, SqliteConnection Connection)> CreateTestEnvironmentAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "AdminSeed:Email", "admin@hotel.local" },
                { "AdminSeed:Name", "Hotel Admin" },
                { "AdminSeed:Password", "LuxuryAdmin2026!" }
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(b => b.AddDebug());

        services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseSqlite(connection);
        });

        services.AddIdentity<ApplicationUsers, IdentityRole>(options =>
        {
            options.Password.RequireDigit = false;
            options.Password.RequiredLength = 8;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequiredUniqueChars = 0;
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        services.AddHttpContextAccessor();
        services.AddScoped<IEmailSender, DummyEmailSender>();
        services.AddScoped<IWebHostEnvironment, DummyWebHostEnvironment>();

        var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();

            // Seed Authoritative Roles and Admin
            await AdminSeeder.SeedAsync(scope.ServiceProvider, configuration);
        }

        return (provider, connection);
    }

    [Fact]
    public async Task AdminSeeder_SeedsAuthoritativeRoles()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        var expectedRoles = new[]
        {
            "Admin", "Manager", "FrontDesk", "Housekeeping",
            "FnbService", "KitchenChef", "Concierge", "Maintenance", "User"
        };

        foreach (var roleName in expectedRoles)
        {
            var exists = await roleManager.RoleExistsAsync(roleName);
            Assert.True(exists, $"Role '{roleName}' should have been seeded.");
        }
    }

    [Fact]
    public async Task RegisterStaff_EnforcesMinimum8CharPassword()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        var shortPasswordInput = new RegisterStaffInputModel
        {
            Name = "John Concierge",
            Email = "john@hotel.local",
            MobileNo = "+91 99999 88888",
            Role = "Concierge",
            Password = "short" // only 5 chars
        };

        var result = await controller.Register(shortPasswordInput) as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("8 characters", json);
    }

    [Fact]
    public async Task RegisterStaff_WithValidData_CreatesUserAndAssignsRole()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "AdminUser"),
                    new Claim(ClaimTypes.Role, "Admin")
                }, "TestAuth"))
            }
        };

        var validInput = new RegisterStaffInputModel
        {
            Name = "Elena Rostova",
            Email = "elena.r@hotel.local",
            MobileNo = "+91 98765 11111",
            Role = "FrontDesk",
            Password = "ValidPassword2026!"
        };

        var result = await controller.Register(validInput) as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("200", json);

        var createdUser = await userManager.FindByEmailAsync("elena.r@hotel.local");
        Assert.NotNull(createdUser);
        Assert.Equal("Elena Rostova", createdUser.Name);
        Assert.True(await userManager.IsInRoleAsync(createdUser, "FrontDesk"));

        // Verify audit log was recorded
        var log = await db.HotelAuditLogs.FirstOrDefaultAsync(l => l.EntityId == createdUser.Id);
        Assert.NotNull(log);
        Assert.Equal("CreateStaffUser", log.Action);
    }

    [Fact]
    public async Task RegisterStatus_AntiSelfLockout_PreventsAdminFromSuspendingSelf()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var adminUser = await userManager.FindByEmailAsync("admin@hotel.local");
        Assert.NotNull(adminUser);

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, adminUser.Id),
                    new Claim(ClaimTypes.Name, adminUser.Email!),
                    new Claim(ClaimTypes.Role, "Admin")
                }, "TestAuth"))
            }
        };

        // Try suspending own account (status = 0)
        var result = await controller.RegisterStatus(adminUser.Id, 0) as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("Self-lockout protection", json);

        // Verify status remains active "1"
        var freshAdmin = await userManager.FindByIdAsync(adminUser.Id);
        Assert.Equal("1", freshAdmin!.status);
    }

    [Fact]
    public async Task RegisterStatus_AntiFinalAdminLockout_PreventsSuspendingSoleAdmin()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var adminUser = await userManager.FindByEmailAsync("admin@hotel.local");
        Assert.NotNull(adminUser);

        // Create a separate Manager who tries to suspend the sole Admin
        var managerUser = new ApplicationUsers
        {
            UserName = "manager@hotel.local",
            Email = "manager@hotel.local",
            Name = "Duty Manager",
            status = "1"
        };
        await userManager.CreateAsync(managerUser, "Password123!");
        await userManager.AddToRoleAsync(managerUser, "Manager");

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, managerUser.Id),
                    new Claim(ClaimTypes.Name, managerUser.Email!),
                    new Claim(ClaimTypes.Role, "Manager")
                }, "TestAuth"))
            }
        };

        // Manager attempts to suspend sole Admin
        var result = await controller.RegisterStatus(adminUser.Id, 0) as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("sole active administrator", json);

        var freshAdmin = await userManager.FindByIdAsync(adminUser.Id);
        Assert.Equal("1", freshAdmin!.status);
    }

    [Fact]
    public async Task RegisterStatus_SuspendsOperationalStaff_AndInvalidatesSecurityStamp()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var adminUser = await userManager.FindByEmailAsync("admin@hotel.local");

        // Create Housekeeper
        var hkUser = new ApplicationUsers
        {
            UserName = "hk@hotel.local",
            Email = "hk@hotel.local",
            Name = "Sunita Rao",
            status = "1"
        };
        await userManager.CreateAsync(hkUser, "Password123!");
        await userManager.AddToRoleAsync(hkUser, "Housekeeping");
        var originalStamp = hkUser.SecurityStamp;

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, adminUser!.Id),
                    new Claim(ClaimTypes.Name, adminUser.Email!),
                    new Claim(ClaimTypes.Role, "Admin")
                }, "TestAuth"))
            }
        };

        // Suspend housekeeper
        var result = await controller.RegisterStatus(hkUser.Id, 0) as JsonResult;
        Assert.NotNull(result);

        var freshHk = await userManager.FindByIdAsync(hkUser.Id);
        Assert.Equal("0", freshHk!.status);
        Assert.NotEqual(originalStamp, freshHk.SecurityStamp);
    }

    [Fact]
    public async Task StaffProfile_CorrelatesActiveDuties()
    {
        var (services, connection) = await CreateTestEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUsers>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();

        var attendant = new ApplicationUsers
        {
            UserName = "attendant@hotel.local",
            Email = "attendant@hotel.local",
            Name = "Aarav Sharma",
            status = "1"
        };
        await userManager.CreateAsync(attendant, "Password123!");
        await userManager.AddToRoleAsync(attendant, "Housekeeping");

        // Seed a room and housekeeping task assigned to Aarav Sharma
        db.Room.Add(new Room { ID = 101, Name = "Suite 101", Floor = 1, Status = 1, Price = 50000, PropertyId = 1 });
        db.HousekeepingTasks.Add(new HousekeepingTask
        {
            RoomId = 101,
            RoomName = "Suite 101",
            AssignedTo = "Aarav Sharma",
            TaskType = "TurnDown",
            Priority = "High",
            Status = "InProgress",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var controller = new AdminAuthController(
            userManager,
            signInManager,
            roleManager,
            emailSender,
            env,
            db);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "AdminUser"),
                    new Claim(ClaimTypes.Role, "Admin")
                }, "TestAuth"))
            }
        };

        var result = await controller.StaffProfile(attendant.Id) as JsonResult;
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("Suite 101", json);
        Assert.Contains("Aarav Sharma", json);
        Assert.Contains("Housekeeping", json);
    }
}
