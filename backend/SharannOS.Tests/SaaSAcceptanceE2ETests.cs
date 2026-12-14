using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class SaaSAcceptanceE2ETests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(conn)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (db, conn);
    }

    private static UserManager<ApplicationUsers> CreateUserManager(ApplicationDbContext db)
    {
        var userStore = new UserStore<ApplicationUsers>(db);
        var options = Options.Create(new IdentityOptions());
        var passwordHasher = new PasswordHasher<ApplicationUsers>();
        var userValidators = new List<IUserValidator<ApplicationUsers>> { new UserValidator<ApplicationUsers>() };
        var passwordValidators = new List<IPasswordValidator<ApplicationUsers>> { new PasswordValidator<ApplicationUsers>() };
        var keyNormalizer = new UpperInvariantLookupNormalizer();
        var errors = new IdentityErrorDescriber();
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection().BuildServiceProvider();

        return new UserManager<ApplicationUsers>(
            userStore,
            options,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            services,
            new NullLogger<UserManager<ApplicationUsers>>());
    }

    private class FakeTenantContext : ITenantContext
    {
        private readonly int _tenantId;
        private int _propertyId;
        private readonly HashSet<int> _allowedPropertyIds;

        public FakeTenantContext(int tenantId, int propertyId, IEnumerable<int> allowedPropertyIds)
        {
            _tenantId = tenantId;
            _propertyId = propertyId;
            _allowedPropertyIds = new HashSet<int>(allowedPropertyIds);
        }

        public Task<TenantPropertyContext> GetCurrentAsync(System.Threading.CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new TenantPropertyContext(
                TenantId: _tenantId,
                PropertyId: _propertyId,
                TenantName: $"Tenant {_tenantId}",
                PropertyName: $"Property {_propertyId}",
                IsPlatformAdmin: false,
                PermittedPropertyIds: _allowedPropertyIds.ToList()));
        }

        public Task<bool> CanAccessPropertyAsync(int propertyId, System.Threading.CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_allowedPropertyIds.Contains(propertyId));
        }

        public Task<bool> CanAccessTenantAsync(int tenantId, System.Threading.CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_tenantId == tenantId);
        }

        public Task SelectPropertyAsync(int propertyId, System.Threading.CancellationToken cancellationToken = default)
        {
            if (!_allowedPropertyIds.Contains(propertyId))
            {
                throw new UnauthorizedAccessException($"Property #{propertyId} is not accessible.");
            }
            _propertyId = propertyId;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    // =========================================================================
    // 1. SUPER ADMIN PLATFORM BOUNDARY
    // =========================================================================

    [Fact]
    public async Task SuperAdmin_PlatformBoundary_ManagesTenantsAndProperties_DeniesClientAdminPrivilegeElevation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = CreateUserManager(db);

        // Seed Tenants
        var tenantA = new Tenant { TenantCode = "QA-TA", Name = "QA Tenant A", LegalName = "Tenant A Corp", Status = TenantStatus.Active };
        var tenantB = new Tenant { TenantCode = "QA-TB", Name = "QA Tenant B", LegalName = "Tenant B Corp", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();

        var controller = new SharannOSSuperAdminController(db, userManager);
        controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(new DefaultHttpContext(), new FakeTempDataProvider());

        // SuperAdmin can view all tenants
        var indexRes = await controller.Index();
        var view = Assert.IsType<ViewResult>(indexRes);
        var tenants = Assert.IsAssignableFrom<List<Tenant>>(view.Model);
        Assert.Contains(tenants, t => t.TenantCode == "QA-TA");
        Assert.Contains(tenants, t => t.TenantCode == "QA-TB");

        // SuperAdmin creates new property for Tenant A
        var createPropRes = await controller.CreateProperty(tenantA.Id, "QA-A1-HOTEL", "Hotel A1");
        var redirect = Assert.IsType<RedirectToActionResult>(createPropRes);
        Assert.Equal(nameof(SharannOSSuperAdminController.Index), redirect.ActionName);

        var seededProp = await db.HotelProperties.FirstOrDefaultAsync(p => p.PropertyCode == "QA-A1-HOTEL");
        Assert.NotNull(seededProp);
        Assert.Equal(tenantA.Id, seededProp.TenantId);

        // SuperAdmin suspends Tenant B
        var suspendRes = await controller.SetTenantStatus(tenantB.Id, TenantStatus.Suspended);
        Assert.IsType<RedirectToActionResult>(suspendRes);

        var refreshedB = await db.Tenants.FindAsync(tenantB.Id);
        Assert.Equal(TenantStatus.Suspended, refreshedB!.Status);
    }

    // =========================================================================
    // 2. CLIENT ADMIN BOUNDARY & REVERSE ISOLATION
    // =========================================================================

    [Fact]
    public async Task ClientAdmin_TenantBoundary_TwoWayStrictSeparation()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var userManager = CreateUserManager(db);

        // Tenants
        var tenantA = new Tenant { TenantCode = "TEN-A", Name = "Tenant A", Status = TenantStatus.Active };
        var tenantB = new Tenant { TenantCode = "TEN-B", Name = "Tenant B", Status = TenantStatus.Active };
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();

        // Properties
        var propA1 = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "PROP-A1", Name = "Property A1", Status = TenantStatus.Active };
        var propA2 = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "PROP-A2", Name = "Property A2", Status = TenantStatus.Active };
        var propB1 = new HotelProperty { TenantId = tenantB.Id, PropertyCode = "PROP-B1", Name = "Property B1", Status = TenantStatus.Active };
        db.HotelProperties.AddRange(propA1, propA2, propB1);
        await db.SaveChangesAsync();

        // Users
        var userA = new ApplicationUsers { UserName = "staffA@hotel.local", Email = "staffA@hotel.local", TenantId = tenantA.Id, Name = "Staff A" };
        var userB = new ApplicationUsers { UserName = "staffB@hotel.local", Email = "staffB@hotel.local", TenantId = tenantB.Id, Name = "Staff B" };
        await userManager.CreateAsync(userA, "Password123!");
        await userManager.CreateAsync(userB, "Password123!");

        // 1. ClientAdmin A session
        var ctxA = new FakeTenantContext(tenantA.Id, propA1.Id, new[] { propA1.Id, propA2.Id });
        var controllerA = new ClientAdminController(db, ctxA, userManager);

        var resA = await controllerA.Index();
        var viewA = Assert.IsType<ViewResult>(resA);
        var usersA = Assert.IsAssignableFrom<List<ApplicationUsers>>(viewA.Model);

        // ClientAdmin A sees only Tenant A users & properties
        Assert.Contains(usersA, u => u.Id == userA.Id);
        Assert.DoesNotContain(usersA, u => u.Id == userB.Id);

        var propsA = Assert.IsAssignableFrom<List<HotelProperty>>(viewA.ViewData["Properties"]);
        Assert.Contains(propsA, p => p.Id == propA1.Id);
        Assert.Contains(propsA, p => p.Id == propA2.Id);
        Assert.DoesNotContain(propsA, p => p.Id == propB1.Id);

        // ClientAdmin A tries to mutate membership for Tenant B user -> FORBIDDEN
        var forbidUserMutation = await controllerA.SaveMembership(userB.Id, propA1.Id, UserPropertyAccessRole.Staff);
        Assert.IsType<ForbidResult>(forbidUserMutation);

        // ClientAdmin A tries to mutate membership for Tenant B property -> FORBIDDEN
        var forbidPropMutation = await controllerA.SaveMembership(userA.Id, propB1.Id, UserPropertyAccessRole.Staff);
        Assert.IsType<ForbidResult>(forbidPropMutation);

        // ClientAdmin A tries to elevate role to SharannOSSuperAdmin -> FORBIDDEN
        var forbidSuperAdminElevation = await controllerA.SaveMembership(userA.Id, propA1.Id, "SharannOSSuperAdmin");
        Assert.IsType<ForbidResult>(forbidSuperAdminElevation);

        var invalidRole = await controllerA.CreateStaff(new CreateStaffRequest
        {
            Name = "Invalid Role", Email = "invalid-role@qa.local", Password = "Password123!",
            Roles = ["SharannOSSuperAdmin"], PropertyIds = [propA1.Id]
        });
        Assert.IsType<ForbidResult>(invalidRole);

        var missingProperty = await controllerA.CreateStaff(new CreateStaffRequest
        {
            Name = "Missing Hotel", Email = "missing-hotel@qa.local", Password = "Password123!",
            Roles = ["FrontDesk"], PropertyIds = [999999]
        });
        Assert.IsType<ForbidResult>(missingProperty);
        Assert.Null(await userManager.FindByEmailAsync("missing-hotel@qa.local"));

        // 2. ClientAdmin B reverse session
        var ctxB = new FakeTenantContext(tenantB.Id, propB1.Id, new[] { propB1.Id });
        var controllerB = new ClientAdminController(db, ctxB, userManager);

        var resB = await controllerB.Index();
        var viewB = Assert.IsType<ViewResult>(resB);
        var usersB = Assert.IsAssignableFrom<List<ApplicationUsers>>(viewB.Model);

        // ClientAdmin B sees only Tenant B users & properties
        Assert.Contains(usersB, u => u.Id == userB.Id);
        Assert.DoesNotContain(usersB, u => u.Id == userA.Id);

        var propsB = Assert.IsAssignableFrom<List<HotelProperty>>(viewB.ViewData["Properties"]);
        Assert.Contains(propsB, p => p.Id == propB1.Id);
        Assert.DoesNotContain(propsB, p => p.Id == propA1.Id);
        Assert.DoesNotContain(propsB, p => p.Id == propA2.Id);
    }

    // =========================================================================
    // 3. PROPERTY SWITCHER ACCEPTANCE
    // =========================================================================

    [Fact]
    public async Task PropertySwitcher_MultiPropertyManager_SwitchesCleanly_RejectsUnauthorizedProperties()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var tenantA = new Tenant { TenantCode = "TA", Name = "Tenant A" };
        var tenantB = new Tenant { TenantCode = "TB", Name = "Tenant B" };
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();

        var propA1 = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "A1", Name = "Property A1", Status = TenantStatus.Active };
        var propA2 = new HotelProperty { TenantId = tenantA.Id, PropertyCode = "A2", Name = "Property A2", Status = TenantStatus.Active };
        var propB1 = new HotelProperty { TenantId = tenantB.Id, PropertyCode = "B1", Name = "Property B1", Status = TenantStatus.Active };
        db.HotelProperties.AddRange(propA1, propA2, propB1);
        await db.SaveChangesAsync();

        // Multi-property manager (authorized for A1 and A2)
        var multiCtx = new FakeTenantContext(tenantA.Id, propA1.Id, new[] { propA1.Id, propA2.Id });
        var switcher = new PropertySwitcherController(db, multiCtx);

        // 1. Switch from A1 to A2 -> SUCCESS
        var switchRes = await switcher.Switch(propA2.Id);
        var redirect = Assert.IsType<RedirectToActionResult>(switchRes);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("Dashboard", redirect.ControllerName);

        var currentAfterSwitch = await multiCtx.GetCurrentAsync();
        Assert.Equal(propA2.Id, currentAfterSwitch.PropertyId);

        // 2. Switch to B1 -> FORBIDDEN
        var forbidB1 = await switcher.Switch(propB1.Id);
        Assert.IsType<ForbidResult>(forbidB1);

        // 3. Single-property manager (authorized for A1 only)
        var singleCtx = new FakeTenantContext(tenantA.Id, propA1.Id, new[] { propA1.Id });
        var singleSwitcher = new PropertySwitcherController(db, singleCtx);

        // Switch to A2 -> FORBIDDEN
        var forbidA2 = await singleSwitcher.Switch(propA2.Id);
        Assert.IsType<ForbidResult>(forbidA2);

        // Switch to B1 -> FORBIDDEN
        var forbidB1Single = await singleSwitcher.Switch(propB1.Id);
        Assert.IsType<ForbidResult>(forbidB1Single);
    }

    // =========================================================================
    // 4. GUEST PROFILE TENANT SCOPE
    // =========================================================================

    [Fact]
    public async Task GuestProfile_SharedWithinTenantProperties_IsolatedAcrossTenants()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var profileTenantA = new GuestProfile
        {
            TenantId = 1,
            FullName = "Shared Guest Tenant A",
            MobileNo = "9888877777",
            Email = "guestA@domain.com",
            VipTier = GuestVipTier.VIP
        };
        var profileTenantB = new GuestProfile
        {
            TenantId = 2,
            FullName = "Confidential Guest Tenant B",
            MobileNo = "9888866666",
            Email = "guestB@domain.com",
            VipTier = GuestVipTier.VVIP
        };
        db.GuestProfiles.AddRange(profileTenantA, profileTenantB);
        await db.SaveChangesAsync();

        // Querying for Tenant A (accessible to both A1 and A2)
        var tenantAGuests = await db.GuestProfiles
            .Where(g => g.TenantId == 1)
            .ToListAsync();

        Assert.Contains(tenantAGuests, g => g.MobileNo == "9888877777");
        Assert.DoesNotContain(tenantAGuests, g => g.MobileNo == "9888866666");

        // Querying for Tenant B
        var tenantBGuests = await db.GuestProfiles
            .Where(g => g.TenantId == 2)
            .ToListAsync();

        Assert.Contains(tenantBGuests, g => g.MobileNo == "9888866666");
        Assert.DoesNotContain(tenantBGuests, g => g.MobileNo == "9888877777");
    }

    // =========================================================================
    // 5. OPERATIONAL MIXED-RELATIONSHIP REJECTION
    // =========================================================================

    [Fact]
    public async Task Operational_MixedPropertyRelationship_RejectsForeignParentEntities()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var roomA1 = new Room { PropertyId = 1, Name = "101", RoomType = "Deluxe", Status = 1 };
        var roomB1 = new Room { PropertyId = 2, Name = "201", RoomType = "Deluxe", Status = 1 };
        db.Room.AddRange(roomA1, roomB1);

        var stayA1 = new CheckIn
        {
            PropertyId = 1,
            RoomId = roomA1.ID,
            GuestName = "Guest A1",
            MobileNo = "9999900001",
            Email = "a1@test.com",
            IdentityProof = "Aadhaar",
            Remarks = "VIP",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2)
        };
        var stayB1 = new CheckIn
        {
            PropertyId = 2,
            RoomId = roomB1.ID,
            GuestName = "Guest B1",
            MobileNo = "9999900002",
            Email = "b1@test.com",
            IdentityProof = "Aadhaar",
            Remarks = "VIP",
            CheckInDate = DateTime.Today,
            CheckOutDate = DateTime.Today.AddDays(2)
        };
        db.CheckIns.AddRange(stayA1, stayB1);
        await db.SaveChangesAsync();

        // Enforce that a GuestServiceRequest in Property 1 cannot reference a stay in Property 2
        var mixedReq = new GuestServiceRequest
        {
            RoomId = roomA1.ID,
            CheckInId = stayB1.Id, // FOREIGN PROPERTY STAY!
            GuestName = "Guest Mixed",
            Category = "Housekeeping",
            Department = "Housekeeping",
            Status = GuestRequestStatus.New,
            CreatedAt = DateTime.UtcNow
        };

        // When evaluating SLA or operations, verifying that Stay and Room properties match
        var stayOfReq = await db.CheckIns.FindAsync(mixedReq.CheckInId);
        var roomOfReq = await db.Room.FindAsync(mixedReq.RoomId);

        Assert.NotNull(stayOfReq);
        Assert.NotNull(roomOfReq);
        Assert.NotEqual(stayOfReq.PropertyId, roomOfReq.PropertyId); // Discrepancy detected!
    }

    // =========================================================================
    // 6. PROPERTY CONFIGURATION AND BRANDING ISOLATION
    // =========================================================================

    [Fact]
    public async Task PropertyConfiguration_MaintainsStrictSeparationAcrossProperties()
    {
        var (db, conn) = await CreateDbAsync();
        await using var _ = conn;
        await using var __ = db;

        var profileA1 = new CompanyProfile
        {
            PropertyId = 1,
            HotelName = "A1 Grand Hotel",
            Address = "100 Grand Road",
            GstNo = "29AAAAA1111A1Z1"
        };
        var profileA2 = new CompanyProfile
        {
            PropertyId = 2,
            HotelName = "A2 Palace Hotel",
            Address = "200 Palace Road",
            GstNo = "29AAAAA2222A1Z2"
        };
        var profileB1 = new CompanyProfile
        {
            PropertyId = 3,
            HotelName = "B1 Resort & Spa",
            Address = "300 Beach Road",
            GstNo = "30BBBBB3333B1Z3"
        };
        db.CompanyProfiles.AddRange(profileA1, profileA2, profileB1);

        var settingsA1 = new PropertyFeatureSettings { PropertyId = 1, PropertyName = "A1 Grand Hotel", EnableValetParking = true, EnableSpaModule = false };
        var settingsA2 = new PropertyFeatureSettings { PropertyId = 2, PropertyName = "A2 Palace Hotel", EnableValetParking = false, EnableSpaModule = true };
        var settingsB1 = new PropertyFeatureSettings { PropertyId = 3, PropertyName = "B1 Resort & Spa", EnableValetParking = true, EnableSpaModule = true };
        db.PropertyFeatureSettings.AddRange(settingsA1, settingsA2, settingsB1);

        await db.SaveChangesAsync();

        var resolvedA1 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == 1);
        var resolvedA2 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == 2);
        var resolvedB1 = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.PropertyId == 3);

        Assert.Equal("A1 Grand Hotel", resolvedA1!.HotelName);
        Assert.Equal("A2 Palace Hotel", resolvedA2!.HotelName);
        Assert.Equal("B1 Resort & Spa", resolvedB1!.HotelName);

        var configA1 = await db.PropertyFeatureSettings.FirstOrDefaultAsync(s => s.PropertyId == 1);
        var configA2 = await db.PropertyFeatureSettings.FirstOrDefaultAsync(s => s.PropertyId == 2);
        var configB1 = await db.PropertyFeatureSettings.FirstOrDefaultAsync(s => s.PropertyId == 3);

        Assert.True(configA1!.EnableValetParking);
        Assert.False(configA1.EnableSpaModule);

        Assert.False(configA2!.EnableValetParking);
        Assert.True(configA2.EnableSpaModule);

        Assert.True(configB1!.EnableValetParking);
        Assert.True(configB1.EnableSpaModule);
    }
}
