using System.Security.Claims;
using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

/// <summary>
/// Regression coverage for Management-screen security and asset defects:
/// - PropertyBookingEnhancements must not grant access from a raw propertyId (cross-tenant IDOR).
/// - The Access Denied brand logo must point at an asset that actually exists.
/// - Management Overview blockers must link to the screen that resolves them.
/// </summary>
public class ManagementSecurityAndAssetTests
{
    private sealed class SelectedPropertyContext(int tenantId, int propertyId) : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(tenantId, propertyId, "Tenant", "Hotel", false, new[] { propertyId }));
        public Task<bool> CanAccessPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetPropertyId == propertyId);
        public Task<bool> CanAccessTenantAsync(int targetTenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(targetTenantId == tenantId);
        public Task SelectPropertyAsync(int targetPropertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Dotnetdashboard.csproj")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static async Task<(ServiceProvider Services, SqliteConnection Connection, int PropertyA, int PropertyB, string ManagerId)>
        CreateTwoTenantEnvironmentAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(connection));
        services.AddIdentity<ApplicationUsers, IdentityRole>(o =>
        {
            o.Password.RequireDigit = false;
            o.Password.RequiredLength = 8;
            o.Password.RequireLowercase = false;
            o.Password.RequireUppercase = false;
            o.Password.RequireNonAlphanumeric = false;
            o.Password.RequiredUniqueChars = 0;
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        var provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();

        var tenantA = new Tenant { TenantCode = "TEN-A", Name = "Tenant A", Status = TenantStatus.Active };
        var tenantB = new Tenant { TenantCode = "TEN-B", Name = "Tenant B", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();

        var propertyA = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "A-001", Name = "Hotel A", Status = TenantStatus.Active };
        var propertyB = new HotelProperty { TenantId = tenantB.Id, PropertyCode = "B-001", Name = "Hotel B", Status = TenantStatus.Active };
        db.HotelProperties.AddRange(propertyA, propertyB);
        await db.SaveChangesAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var managerB = new ApplicationUsers
        {
            UserName = "manager.b",
            Email = "manager.b@tenantb.local",
            Name = "Manager B",
            TenantId = tenantB.Id,
            EmailConfirmed = true
        };
        var create = await userManager.CreateAsync(managerB, "Password123!");
        Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(e => e.Description)));

        db.UserPropertyAccesses.Add(new UserPropertyAccess
        {
            UserId = managerB.Id,
            TenantId = tenantB.Id,
            PropertyId = propertyB.Id,
            AccessRole = UserPropertyAccessRole.PropertyManager,
            IsActive = true
        });
        await db.SaveChangesAsync();

        return (provider, connection, propertyA.Id, propertyB.Id, managerB.Id);
    }

    private static PropertyBookingEnhancementsController BuildController(
        ApplicationDbContext db,
        UserManager<ApplicationUsers> userManager,
        string userId,
        string role = "Manager")
    {
        var service = new PropertyBookingEnhancementService(
            db,
            new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance),
            NullLogger<PropertyBookingEnhancementService>.Instance);

        var controller = new PropertyBookingEnhancementsController(db, service, tenantContext: null, userManager: userManager);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Role, role)
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());
        return controller;
    }

    private static ProfileController BuildProfileController(
        ApplicationDbContext db, UserManager<ApplicationUsers> userManager,
        string userId, int tenantId, int propertyId, string role = "Manager")
    {
        var controller = new ProfileController(db,
            new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance),
            new SelectedPropertyContext(tenantId, propertyId), userManager);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, userId),
                    new Claim(ClaimTypes.Role, role)
                }, "TestAuth"))
            }
        };
        controller.TempData = new TempDataDictionary(controller.HttpContext, new FakeTempDataProvider());
        return controller;
    }

    [Fact]
    public async Task BookingEnhancements_ForgedCrossTenantPropertyId_IsForbidden()
    {
        var (services, connection, propertyA, _, managerId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();

        var controller = BuildController(db, userManager, managerId);

        // Manager of Tenant B supplies Tenant A's property id directly.
        var result = await controller.Index(propertyA);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task BookingEnhancements_OwnProperty_IsAllowed()
    {
        var (services, connection, _, propertyB, managerId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();

        var controller = BuildController(db, userManager, managerId);

        var result = await controller.Index(propertyB);

        Assert.IsType<ViewResult>(result);
    }

    [Theory]
    [InlineData(UserPropertyAccessRole.Staff, true, false)]
    [InlineData(UserPropertyAccessRole.PropertyManager, false, false)]
    [InlineData(UserPropertyAccessRole.PropertyManager, true, true)]
    public async Task BookingEnhancements_ManagerRole_RequiresActiveManagerAccessInOwnTenant(
        string accessRole, bool isActive, bool wrongTenant)
    {
        var (services, connection, propertyA, propertyB, managerId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var access = await db.UserPropertyAccesses.SingleAsync(a => a.UserId == managerId);
        access.AccessRole = accessRole;
        access.IsActive = isActive;
        if (wrongTenant) access.TenantId = (await db.HotelProperties.FindAsync(propertyA))!.TenantId;
        await db.SaveChangesAsync();

        var controller = BuildController(db, userManager, managerId);
        Assert.IsType<ForbidResult>(await controller.Index(propertyB));
        Assert.IsType<ForbidResult>(await controller.Edit(null, propertyB));
        Assert.IsType<ForbidResult>(await controller.Save(new PropertyBookingEnhancement
        {
            PropertyId = propertyB, Code = "FORGED", DisplayName = "Forged Extra",
            Category = BookingEnhancementCategory.General,
            PricingType = BookingEnhancementPricingType.FixedPerBooking
        }));
        Assert.IsType<ForbidResult>(await controller.Toggle(1, propertyB));
        Assert.False(await db.PropertyBookingEnhancements.AnyAsync(e => e.Code == "FORGED"));
    }

    [Theory]
    [InlineData(UserPropertyAccessRole.Staff, true, false, "Manager")]
    [InlineData(UserPropertyAccessRole.PropertyManager, false, false, "Manager")]
    [InlineData(UserPropertyAccessRole.PropertyManager, true, true, "Manager")]
    [InlineData(UserPropertyAccessRole.Staff, true, false, "Admin")]
    public async Task PropertySettings_DeniesRoleWithoutActiveManagerMembership(
        string accessRole, bool isActive, bool wrongTenant, string role)
    {
        var (services, connection, propertyA, propertyB, userId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var access = await db.UserPropertyAccesses.SingleAsync(a => a.UserId == userId);
        access.AccessRole = accessRole;
        access.IsActive = isActive;
        if (wrongTenant) access.TenantId = (await db.HotelProperties.FindAsync(propertyA))!.TenantId;
        await db.SaveChangesAsync();

        var controller = BuildProfileController(db, userManager, userId,
            (await db.HotelProperties.FindAsync(propertyB))!.TenantId, propertyB, role);
        Assert.IsType<ForbidResult>(await controller.Index());
        Assert.IsType<ForbidResult>(await controller.Index(new CompanyProfile
        {
            PropertyId = propertyB, HotelName = "Forged Hotel", Address = "Forged address"
        }));
        Assert.IsType<ForbidResult>(await controller.UpdateModules(new PropertyFeatureSettings
        {
            PropertyId = propertyB, EnableSpaModule = true
        }));
        Assert.False(await db.CompanyProfiles.AnyAsync(p => p.HotelName == "Forged Hotel"));
    }

    [Fact]
    public async Task PropertySettings_WhitelistsProfileFieldsOnFirstSave()
    {
        var (services, connection, _, propertyB, userId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var tenantId = (await db.HotelProperties.FindAsync(propertyB))!.TenantId;
        var controller = BuildProfileController(db, userManager, userId, tenantId, propertyB);

        var result = await controller.Index(new CompanyProfile
        {
            PropertyId = propertyB, HotelName = "Hotel B Profile", Address = "Main Road",
            RoomStandardTaxRate = 99m, InvoicePrefix = "FORGED",
            CheckInTime = "01:00", LogoPath = "https://foreign.example/logo.png"
        });

        Assert.IsType<RedirectToActionResult>(result);
        var saved = await db.CompanyProfiles.SingleAsync(p => p.PropertyId == propertyB);
        Assert.Equal("Hotel B Profile", saved.HotelName);
        Assert.Equal("INV", saved.InvoicePrefix);
        Assert.Equal(12m, saved.RoomStandardTaxRate);
        Assert.Equal("14:00", saved.CheckInTime);
        Assert.Equal("/uploads/brand/sharannos-logo-transparent.png", saved.LogoPath);
    }

    [Fact]
    public async Task PropertySettings_ManagerCanUpdateOwnHotelButNotAnotherTenant()
    {
        var (services, connection, propertyA, propertyB, userId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
        var tenantId = (await db.HotelProperties.FindAsync(propertyB))!.TenantId;
        var controller = BuildProfileController(db, userManager, userId, tenantId, propertyB);

        Assert.IsType<ViewResult>(await controller.Index());
        Assert.IsType<RedirectToActionResult>(await controller.UpdateModules(new PropertyFeatureSettings
        {
            PropertyId = propertyB, EnableSpaModule = true
        }));
        Assert.True((await db.PropertyFeatureSettings.SingleAsync(s => s.PropertyId == propertyB)).EnableSpaModule);

        Assert.IsType<ForbidResult>(await controller.UpdateModules(new PropertyFeatureSettings
        {
            PropertyId = propertyA, EnableSpaModule = true
        }));
        Assert.False(await db.PropertyFeatureSettings.AnyAsync(s => s.PropertyId == propertyA && s.EnableSpaModule));
    }

    [Fact]
    public async Task BookingEnhancements_ForgedSave_ToForeignProperty_IsForbidden()
    {
        var (services, connection, propertyA, _, managerId) = await CreateTwoTenantEnvironmentAsync();
        using var conn = connection;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();

        var controller = BuildController(db, userManager, managerId);

        var forged = new PropertyBookingEnhancement
        {
            PropertyId = propertyA,
            DisplayName = "Forged Extra",
            Code = "FORGED",
            Price = 100m,
            IsEnabled = true,
            BookingVisible = true,
            Category = BookingEnhancementCategory.General,
            PricingType = BookingEnhancementPricingType.FixedPerBooking,
            OperationalHandoffType = BookingEnhancementHandoffType.None
        };

        var result = await controller.Save(forged);

        Assert.IsType<ForbidResult>(result);
        Assert.Equal(0, await db.PropertyBookingEnhancements.CountAsync(e => e.Code == "FORGED"));
    }

    [Fact]
    public void AccessDeniedView_ReferencesAnExistingBrandLogo()
    {
        var root = RepoRoot();
        var viewPath = Path.Combine(root, "Views", "AdminAuth", "AccessDenied.cshtml");
        Assert.True(File.Exists(viewPath), "AccessDenied.cshtml should exist.");

        var view = File.ReadAllText(viewPath);
        var marker = "class=\"access-denied-logo\"";
        var markerIndex = view.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(markerIndex > 0, "Access Denied logo markup should exist.");

        // Extract the src of the logo image (appears before the class attribute).
        var srcIndex = view.LastIndexOf("src=\"", markerIndex, StringComparison.Ordinal);
        Assert.True(srcIndex > 0, "Access Denied logo should declare a src.");
        var srcStart = srcIndex + "src=\"".Length;
        var srcEnd = view.IndexOf('"', srcStart);
        var src = view.Substring(srcStart, srcEnd - srcStart);

        var relative = src.TrimStart('~', '/').Replace('/', Path.DirectorySeparatorChar);
        var physical = Path.Combine(root, "wwwroot", relative);

        Assert.True(File.Exists(physical), $"Access Denied logo asset must exist at '{physical}'.");
    }

    [Fact]
    public void ManagementOverview_Blockers_LinkToPropertySetupStep()
    {
        var viewPath = Path.Combine(RepoRoot(), "Views", "Management", "Index.cshtml");
        var view = File.ReadAllText(viewPath);

        Assert.Contains("step = item.ActionStep", view);
        Assert.Contains("\"PropertySetup\"", view);
        Assert.Contains("aria-label=\"Setup items needing attention\"", view);
    }
}
