using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class HotelServiceCatalogV5Tests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ApplicationDbContext _db;
    private readonly PropertyConfigurationService _configService;
    private readonly PropertyServiceCatalogService _catalogService;

    public HotelServiceCatalogV5Tests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new ApplicationDbContext(options);
        DatabaseSchemaUpgrader.UpgradeSchemaAsync(_db, NullLogger.Instance).GetAwaiter().GetResult();

        _configService = new PropertyConfigurationService(_db, NullLogger<PropertyConfigurationService>.Instance);
        _catalogService = new PropertyServiceCatalogService(_db, _configService, null, NullLogger<PropertyServiceCatalogService>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public void CatalogSummary_UsesWholePropertyCatalogWhenResultsAreFiltered()
    {
        var enabled = new PropertyServiceCatalogItem { IsEnabled = true, GuestPortalVisible = true };
        var disabled = new PropertyServiceCatalogItem { IsEnabled = false, GuestPortalVisible = true };
        var model = new ServiceCatalogIndexViewModel
        {
            AllItems = new() { enabled, disabled },
            Items = new() { enabled },
            SearchTerm = "enabled"
        };

        Assert.Single(model.Items);
        Assert.Equal(2, model.TotalServicesCount);
        Assert.Equal(1, model.EnabledServicesCount);
        Assert.Equal(1, model.GuestPortalVisibleCount);
    }

    [Fact]
    public async Task ScheduledService_RequiresValidCompleteHours_AndPreservesSavedWindow()
    {
        const int propertyId = 98;
        var item = (await _catalogService.GetCatalogForPropertyAsync(propertyId))
            .First(i => i.Code == "HOUSEKEEPING_TOWELS");
        var update = new PropertyServiceCatalogItem
        {
            Id = item.Id,
            PropertyId = propertyId,
            DisplayName = item.DisplayName,
            ResponsibleCapability = item.ResponsibleCapability,
            SlaMinutes = item.SlaMinutes,
            EscalationMinutes = item.EscalationMinutes,
            EscalationRole = item.EscalationRole,
            IsEnabled = true,
            AvailabilityMode = "Scheduled",
            OperatingHoursStart = TimeSpan.FromHours(22)
        };

        var incomplete = await _catalogService.UpdateServiceAsync(propertyId, update, "Admin");
        Assert.False(incomplete.Success);
        Assert.Contains("start and end", incomplete.Error);

        update.OperatingHoursEnd = TimeSpan.FromHours(6);
        var valid = await _catalogService.UpdateServiceAsync(propertyId, update, "Admin");
        Assert.True(valid.Success);

        update.OperatingHoursStart = TimeSpan.FromHours(25);
        var invalid = await _catalogService.UpdateServiceAsync(propertyId, update, "Admin");
        Assert.False(invalid.Success);

        var saved = await _db.PropertyServiceCatalogItems.AsNoTracking()
            .SingleAsync(i => i.Id == item.Id);
        Assert.Equal(TimeSpan.FromHours(22), saved.OperatingHoursStart);
        Assert.Equal(TimeSpan.FromHours(6), saved.OperatingHoursEnd);
    }

    [Fact]
    public async Task StandardTemplates_AutoProvisionedForNewHotel()
    {
        int propertyId = 99; // Brand new property
        var items = await _catalogService.GetCatalogForPropertyAsync(propertyId);

        Assert.NotEmpty(items);
        Assert.Equal(13, items.Count);

        var towels = items.FirstOrDefault(i => i.Code == "HOUSEKEEPING_TOWELS");
        Assert.NotNull(towels);
        Assert.Equal("Extra Towels", towels.DisplayName);
        Assert.Equal("Housekeeping", towels.ResponsibleCapability);
        Assert.Equal(15, towels.SlaMinutes);
        Assert.Equal(25, towels.EscalationMinutes);
        Assert.Equal("Manager", towels.EscalationRole);
        Assert.True(towels.IsEnabled);
        Assert.True(towels.GuestPortalVisible);

        // Verify stored in DB
        var dbCount = await _db.PropertyServiceCatalogItems.CountAsync(i => i.PropertyId == propertyId);
        Assert.Equal(13, dbCount);
    }

    [Fact]
    public async Task IndependentConfiguration_Z1AndZ2DoNotLeak()
    {
        int z1PropId = 10;
        int z2PropId = 11;

        var z1Items = await _catalogService.GetCatalogForPropertyAsync(z1PropId);
        var z2Items = await _catalogService.GetCatalogForPropertyAsync(z2PropId);

        var z1Towels = z1Items.First(i => i.Code == "HOUSEKEEPING_TOWELS");
        var z2Towels = z2Items.First(i => i.Code == "HOUSEKEEPING_TOWELS");

        // Update Z1 SLA to 15m and Z2 SLA to 30m
        z1Towels.SlaMinutes = 15;
        z1Towels.DisplayName = "Z1 Fresh Towels";
        var (z1Success, _, _) = await _catalogService.UpdateServiceAsync(z1PropId, z1Towels, "Z1Admin");
        Assert.True(z1Success);

        z2Towels.SlaMinutes = 30;
        z2Towels.DisplayName = "Z2 Luxury Towels";
        var (z2Success, _, _) = await _catalogService.UpdateServiceAsync(z2PropId, z2Towels, "Z2Admin");
        Assert.True(z2Success);

        // Verify isolation
        var freshZ1 = await _catalogService.GetServiceByCodeAsync(z1PropId, "HOUSEKEEPING_TOWELS");
        var freshZ2 = await _catalogService.GetServiceByCodeAsync(z2PropId, "HOUSEKEEPING_TOWELS");

        Assert.NotNull(freshZ1);
        Assert.NotNull(freshZ2);
        Assert.Equal(15, freshZ1.SlaMinutes);
        Assert.Equal("Z1 Fresh Towels", freshZ1.DisplayName);

        Assert.Equal(30, freshZ2.SlaMinutes);
        Assert.Equal("Z2 Luxury Towels", freshZ2.DisplayName);
    }

    [Fact]
    public async Task ModuleDependency_EnforcesFeatureSettings()
    {
        int propertyId = 20;
        var items = await _catalogService.GetCatalogForPropertyAsync(propertyId);
        var spaItem = items.First(i => i.Code == "SPA_WELLNESS");

        // 1. By default, Spa module is OFF in PropertyFeatureSettings
        var settings = await _configService.GetSettingsAsync(propertyId);
        settings.EnableSpaModule = false;
        await _configService.UpdateSettingsAsync(settings);

        // Active guest portal services must NOT include Spa
        var activePortalServices = await _catalogService.GetActiveGuestPortalServicesAsync(propertyId);
        Assert.DoesNotContain(activePortalServices, s => s.Code == "SPA_WELLNESS");

        // Attempting to request service must be blocked
        var (allowed, reason, _) = await _catalogService.CanGuestRequestServiceAsync(propertyId, "SPA_WELLNESS");
        Assert.False(allowed);
        Assert.Contains("inactive", reason, StringComparison.OrdinalIgnoreCase);

        // 2. Enable Spa Module in Feature Settings
        settings.EnableSpaModule = true;
        await _configService.UpdateSettingsAsync(settings);

        var (allowedAfter, _, _) = await _catalogService.CanGuestRequestServiceAsync(propertyId, "SPA_WELLNESS", DateTime.UtcNow.Date.AddHours(12));
        Assert.True(allowedAfter);
    }

    [Fact]
    public async Task DisabledService_BlocksForgedCreation()
    {
        int propertyId = 30;
        var items = await _catalogService.GetCatalogForPropertyAsync(propertyId);
        var towels = items.First(i => i.Code == "HOUSEKEEPING_TOWELS");

        // Disable service
        var (toggleSuccess, _) = await _catalogService.ToggleEnableAsync(propertyId, towels.Id, false, "Admin");
        Assert.True(toggleSuccess);

        // Query active guest services: must not contain towels
        var activeServices = await _catalogService.GetActiveGuestPortalServicesAsync(propertyId);
        Assert.DoesNotContain(activeServices, s => s.Code == "HOUSEKEEPING_TOWELS");

        // Direct request check: must be rejected
        var (allowed, reason, _) = await _catalogService.CanGuestRequestServiceAsync(propertyId, GuestRequestCategory.ExtraTowels);
        Assert.False(allowed);
        Assert.Contains("disabled", reason, StringComparison.OrdinalIgnoreCase);

        // Create authoritative request via GuestRequestService must throw InvalidOperationException
        var room = new Room { ID = 101, PropertyId = propertyId, Name = "101", Status = 1 };
        _db.Room.Add(room);
        await _db.SaveChangesAsync();

        var requestService = new GuestRequestService(_db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, null, null, _catalogService);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await requestService.CreateRequestAsync(new GuestServiceRequest
            {
                RoomId = 101,
                RoomName = "101",
                GuestName = "Attack Guest",
                Category = GuestRequestCategory.ExtraTowels,
                Description = "Forged Request For Disabled Service"
            }, propertyId: propertyId);
        });

        Assert.Contains("disabled", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HistoricalSlaSafety_SubsequentCatalogEditsDoNotRewritePastRequests()
    {
        int propertyId = 40;
        var items = await _catalogService.GetCatalogForPropertyAsync(propertyId);
        var towels = items.First(i => i.Code == "HOUSEKEEPING_TOWELS");

        towels.SlaMinutes = 15;
        await _catalogService.UpdateServiceAsync(propertyId, towels, "Admin");

        var room = new Room { ID = 201, PropertyId = propertyId, Name = "201", Status = 1 };
        _db.Room.Add(room);
        await _db.SaveChangesAsync();

        var requestService = new GuestRequestService(_db, Options.Create(new GuestRequestSlaOptions()), NullLogger<GuestRequestService>.Instance, null, null, _catalogService);

        var request = await requestService.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = 201,
            RoomName = "201",
            GuestName = "Historical Guest",
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Initial Towels Request"
        }, propertyId: propertyId);

        Assert.Equal(15, request.TargetResolutionMinutes);
        var originalDueAt = request.DueAt;

        // Hotel Admin now updates catalog SLA to 45m
        towels.SlaMinutes = 45;
        await _catalogService.UpdateServiceAsync(propertyId, towels, "Admin");

        // Reload existing request from DB
        var reloaded = await _db.GuestServiceRequests.FindAsync(request.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(15, reloaded.TargetResolutionMinutes); // Preserved!
        Assert.Equal(originalDueAt, reloaded.DueAt); // Preserved!
    }

    [Fact]
    public async Task HiddenService_RemainsAvailableToStaffButRejectsGuestPortalSubmission()
    {
        const int propertyId = 61;
        var towels = (await _catalogService.GetCatalogForPropertyAsync(propertyId))
            .Single(i => i.Code == "HOUSEKEEPING_TOWELS");
        towels.GuestPortalVisible = false;
        var (saved, _, _) = await _catalogService.UpdateServiceAsync(propertyId, towels, "Admin");
        Assert.True(saved);

        var (staffAllowed, _, _) = await _catalogService.CanGuestRequestServiceAsync(propertyId, towels.Code);
        var (guestAllowed, reason, _) = await _catalogService.CanGuestRequestServiceAsync(
            propertyId, towels.Code, requireGuestPortalVisibility: true);

        Assert.True(staffAllowed);
        Assert.False(guestAllowed);
        Assert.Contains("guest portal", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DisablingGuestRequests_PersistsAndRemovesGuestPortalServices()
    {
        const int propertyId = 63;
        await _configService.GetSettingsAsync(propertyId);
        await _configService.UpdateSettingsAsync(new PropertyFeatureSettings
        {
            PropertyId = propertyId,
            EnableGuestRequests = false
        }, "Admin");

        var stored = await _db.PropertyFeatureSettings.AsNoTracking()
            .SingleAsync(s => s.PropertyId == propertyId);
        Assert.False(stored.EnableGuestRequests);
        Assert.Empty(await _catalogService.GetActiveGuestPortalServicesAsync(propertyId));

        var (guestAllowed, reason, _) = await _catalogService.CanGuestRequestServiceAsync(
            propertyId, "HOUSEKEEPING_TOWELS", requireGuestPortalVisibility: true);
        var (staffAllowed, _, _) = await _catalogService.CanGuestRequestServiceAsync(
            propertyId, "HOUSEKEEPING_TOWELS");
        Assert.False(guestAllowed);
        Assert.Contains("disabled", reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(staffAllowed);

        var warnings = await _catalogService.GetReadinessWarningsAsync(propertyId);
        Assert.Contains(warnings, warning => warning.Contains("guest portal service requests are hidden", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReassignedService_CreatesWorkForConfiguredTeamOnly()
    {
        const int propertyId = 62;
        var towels = (await _catalogService.GetCatalogForPropertyAsync(propertyId))
            .Single(i => i.Code == "HOUSEKEEPING_TOWELS");
        towels.ResponsibleCapability = "Concierge";
        var (saved, _, _) = await _catalogService.UpdateServiceAsync(propertyId, towels, "Admin");
        Assert.True(saved);

        _db.Room.Add(new Room { ID = 6201, PropertyId = propertyId, Name = "6201", Status = 1 });
        await _db.SaveChangesAsync();
        var requestService = new GuestRequestService(_db, Options.Create(new GuestRequestSlaOptions()),
            NullLogger<GuestRequestService>.Instance, null, null, _catalogService);
        var request = await requestService.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = 6201,
            RoomName = "6201",
            GuestName = "Test Guest",
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Extra towels for suite"
        }, propertyId);

        Assert.Equal("Concierge", request.Department);
        Assert.Empty(await _db.HousekeepingTasks.Where(t => t.RoomId == 6201).ToListAsync());
        Assert.Single(await _db.ConciergeRequests.Where(c => c.GuestServiceRequestId == request.Id).ToListAsync());

        var repeated = await requestService.CreateRequestAsync(new GuestServiceRequest
        {
            RoomId = 6201,
            RoomName = "6201",
            GuestName = "Test Guest",
            Category = GuestRequestCategory.ExtraTowels,
            Description = "Extra towels for suite"
        }, propertyId);
        Assert.Equal(request.Id, repeated.Id);
        Assert.Single(await _db.ConciergeRequests.Where(c => c.GuestServiceRequestId == request.Id).ToListAsync());
    }

    [Fact]
    public async Task DisablingAssignedDepartment_HidesItsServicesAndBlocksNewGuestRequests()
    {
        const int propertyId = 64;
        var towels = (await _catalogService.GetCatalogForPropertyAsync(propertyId))
            .Single(i => i.Code == "HOUSEKEEPING_TOWELS");
        towels.ResponsibleCapability = "Concierge";
        var (saved, _, _) = await _catalogService.UpdateServiceAsync(propertyId, towels, "Admin");
        Assert.True(saved);

        var settings = await _configService.GetSettingsAsync(propertyId);
        settings.EnableConcierge = false;
        await _configService.UpdateSettingsAsync(settings, "Admin");

        var visible = await _catalogService.GetActiveGuestPortalServicesAsync(propertyId);
        Assert.DoesNotContain(visible, i => i.Id == towels.Id);
        var (allowed, reason, _) = await _catalogService.CanGuestRequestServiceAsync(
            propertyId, towels.Code, requireGuestPortalVisibility: true);
        Assert.False(allowed);
        Assert.Contains("inactive", reason, StringComparison.OrdinalIgnoreCase);

        var warnings = await _catalogService.GetReadinessWarningsAsync(propertyId);
        Assert.Contains(warnings, warning => warning.Contains("responsible team", StringComparison.OrdinalIgnoreCase));

        var toiletries = await _db.PropertyServiceCatalogItems.AsNoTracking()
            .SingleAsync(i => i.PropertyId == propertyId && i.Code == "HOUSEKEEPING_TOILETRIES");
        toiletries.ResponsibleCapability = "Concierge";
        var (canAssign, error, _) = await _catalogService.UpdateServiceAsync(propertyId, toiletries, "Admin");
        Assert.False(canAssign);
        Assert.Contains("responsible team", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SlaAndEscalation_ValidationBoundsEnforced()
    {
        int propertyId = 50;
        var items = await _catalogService.GetCatalogForPropertyAsync(propertyId);
        var item = items.First();

        // 1. Negative / sub-minimum SLA (< 5m)
        item.SlaMinutes = 2;
        var (failLowSla, errorLowSla, _) = await _catalogService.UpdateServiceAsync(propertyId, item, "Admin");
        Assert.False(failLowSla);
        Assert.Contains("between 5 and 1440", errorLowSla);

        // 2. Absurd overflow SLA (> 1440m)
        item.SlaMinutes = 5000;
        var (failHighSla, errorHighSla, _) = await _catalogService.UpdateServiceAsync(propertyId, item, "Admin");
        Assert.False(failHighSla);
        Assert.Contains("between 5 and 1440", errorHighSla);

        // 3. Invalid capability role
        item.SlaMinutes = 15;
        item.ResponsibleCapability = "ArbitraryRoleHacker";
        var (failRole, errorRole, _) = await _catalogService.UpdateServiceAsync(propertyId, item, "Admin");
        Assert.False(failRole);
        Assert.Contains("Invalid responsible capability", errorRole);

        // 4. Invalid escalation role
        item.ResponsibleCapability = "Housekeeping";
        item.EscalationRole = "UnapprovedExecutive";
        var (failEsc, errorEsc, _) = await _catalogService.UpdateServiceAsync(propertyId, item, "Admin");
        Assert.False(failEsc);
        Assert.Contains("Invalid escalation role", errorEsc);
    }

    [Fact]
    public async Task CrossTenantSecurity_ClientAdminCannotMutateForeignTenant()
    {
        // Tenant 701 (Prop 100), Tenant 702 (Prop 200)
        var tenant1 = new Tenant { Id = 701, Name = "Tenant 701", TenantCode = "T701" };
        var tenant2 = new Tenant { Id = 702, Name = "Tenant 702", TenantCode = "T702" };
        _db.Tenants.AddRange(tenant1, tenant2);

        var prop1 = new HotelProperty { Id = 100, TenantId = 701, Name = "Hotel T1", PropertyCode = "HT1" };
        var prop2 = new HotelProperty { Id = 200, TenantId = 702, Name = "Hotel T2", PropertyCode = "HT2" };
        _db.HotelProperties.AddRange(prop1, prop2);
        await _db.SaveChangesAsync();

        var userManager = CreateUserManager(_db);

        var clientAdminUser = new ApplicationUsers
        {
            Id = "clientadmin-t1",
            UserName = "admin@t1.com",
            Email = "admin@t1.com",
            TenantId = 701
        };
        await userManager.CreateAsync(clientAdminUser);

        var tenantCtx = new FakeTenantContext();

        var controller = new ServiceCatalogController(
            _db,
            _catalogService,
            tenantCtx,
            userManager,
            null,
            NullLogger<ServiceCatalogController>.Instance);

        var claims = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, clientAdminUser.Id),
            new Claim(ClaimTypes.Role, "ClientAdmin")
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claims }
        };

        // Attempting to mutate Property 200 (belongs to Tenant 2)
        var result = await controller.Update(new ServiceCatalogUpdateInput
        {
            PropertyId = 200,
            Id = 1,
            DisplayName = "Hacked Service"
        });

        // Must return ForbidResult (403)
        Assert.IsType<ForbidResult>(result);
    }

    private static UserManager<ApplicationUsers> CreateUserManager(ApplicationDbContext db)
    {
        var userStore = new UserStore<ApplicationUsers>(db);
        return new UserManager<ApplicationUsers>(
            userStore,
            Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUsers>(),
            Array.Empty<IUserValidator<ApplicationUsers>>(),
            Array.Empty<IPasswordValidator<ApplicationUsers>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<ApplicationUsers>>.Instance);
    }

    private class FakeTenantContext : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantPropertyContext(1, 100, "Tenant 1", "Hotel T1", false, new[] { 100 }));
        public Task<bool> CanAccessPropertyAsync(int propertyId, CancellationToken cancellationToken = default) => Task.FromResult(propertyId == 100);
        public Task<bool> CanAccessTenantAsync(int tenantId, CancellationToken cancellationToken = default) => Task.FromResult(tenantId == 1);
        public Task SelectPropertyAsync(int propertyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
