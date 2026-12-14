using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace SharannOS.Tests;

// No DbContext, database provider, application host, seeder or shared fixture is constructed.
public sealed class RbacFoundationTests(ITestOutputHelper output)
{
    private sealed class Source(HotelAuthorizationSnapshot snapshot) : IHotelAuthorizationSource
    {
        public HotelAuthorizationSnapshot Snapshot { get; set; } = snapshot;
        public int Reads { get; private set; }
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
        { Reads++; return Task.FromResult(Snapshot); }
    }

    private static ClaimsPrincipal Actor(string id = "staff", params string[] claimsRoles) => new(new ClaimsIdentity(
        new[] { new Claim(ClaimTypes.NameIdentifier, id) }.Concat(claimsRoles.Select(r => new Claim(ClaimTypes.Role, r))),
        IdentityConstants.ApplicationScheme));

    private static HotelAuthorizationScope P1 => HotelAuthorizationScope.Property(1, 11);
    private static HotelAuthorizationScope P2 => HotelAuthorizationScope.Property(1, 12);
    private static HotelAuthorizationScope Foreign => HotelAuthorizationScope.Property(2, 21);
    private static HotelAuthorizationSnapshot Snapshot(params HotelScopedGrant[] grants) => new("staff", true,
        [new(1, true), new(2, true)], [new(1, 11, true), new(1, 12, true), new(2, 21, true)], grants);
    private static HotelScopedGrant Grant(HotelAuthorizationScope scope, params string[] roles) => new(scope, roles);

    [Fact]
    public void CatalogRetainsTwentyLegacyIdentifiersAndAddsTwoPrimaryStaffIdentifiers()
    {
        Assert.Equal(new[] { "Accounts", "Admin", "ClientAdmin", "Concierge", "Finance", "FnbService", "FrontDesk",
            "HotelManager", "Housekeeping", "KitchenChef", "Laundry", "Maintenance", "Manager", "OrganizationAdmin", "Owner", "PropertyManager",
            "SharannOSSuperAdmin", "Spa", "TenantAdmin", "Transport", "User", "Valet" },
            HotelRoles.All.OrderBy(r => r, StringComparer.Ordinal));
        Assert.Equal(HotelPermissions.All.Count, HotelPermissions.All.Distinct(StringComparer.Ordinal).Count());
        Assert.False(HotelPermissions.IsValid("rooms.configure"));
        Assert.False(HotelPermissions.IsValid("unknown"));
    }

    public static IEnumerable<object[]> EveryRole() => HotelRoles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(EveryRole))]
    public async Task EveryRoleRemainsRecognizedWithoutGainingPlatformAuthority(string role)
    {
        var transformed = await new HotelRoleClaimsTransformation().TransformAsync(Actor("staff", role));
        Assert.True(transformed.IsInRole(role));
        Assert.Equal(role == HotelRoles.SharannOSSuperAdmin, transformed.IsInRole(HotelRoles.SharannOSSuperAdmin));
        Assert.True(HotelRolePermissions.Has([role], HotelPermissions.NotificationsRead));
        Assert.Equal(transformed.Claims.Count(),
            (await new HotelRoleClaimsTransformation().TransformAsync(transformed)).Claims.Count());
    }

    [Theory]
    [InlineData("Owner", "Rooms.Configure", true)]
    [InlineData("ClientAdmin", "Rooms.Configure", true)]
    [InlineData("TenantAdmin", "Rooms.Configure", true)]
    [InlineData("SharannOSSuperAdmin", "Rooms.Configure", false)]
    [InlineData("PropertyManager", "Rooms.Configure", false)]
    [InlineData("PropertyManager", "Laundry.Catalog.Manage", true)]
    [InlineData("Manager", "Laundry.Catalog.Manage", false)]
    [InlineData("Finance", "Purchases.Manage", true)]
    [InlineData("Accounts", "Refund.Review", true)]
    [InlineData("Accounts", "Refund.Request", false)]
    [InlineData("KitchenChef", "Dining.Kds.Update", true)]
    [InlineData("KitchenChef", "Dining.Order.Deliver", false)]
    [InlineData("FrontDesk", "Dining.Order.Deliver", false)]
    [InlineData("User", "Staff.Manage", false)]
    public void CharacterizedLegacyAliasesDoNotInventNewGrants(string role, string code, bool allowed) =>
        Assert.Equal(allowed, HotelRolePermissions.Has([role], code));

    [Fact]
    public async Task MultipleRolesUnionOnlyWithinTheirExplicitProperty()
    {
        var source = new Source(Snapshot(Grant(P1, "Housekeeping", "Laundry"), Grant(P2, "Accounts")));
        var evaluator = new HotelPermissionEvaluator(source);
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.HousekeepingWork, P1));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.LaundryWork, P1));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.FinanceRead, P1));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.FinanceRead, P2));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.LaundryWork, P2));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.FinanceRead, Foreign));
    }

    [Fact]
    public async Task OrganizationGrantCoversOnlyKnownPropertiesInThatOrganization()
    {
        var evaluator = new HotelPermissionEvaluator(new Source(Snapshot(Grant(HotelAuthorizationScope.Organization(1), "ClientAdmin"))));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P2));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, Foreign));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, HotelAuthorizationScope.Property(1, 21)));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.OrganizationManage, P1));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.StaffManage, HotelAuthorizationScope.Organization(1)));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.StaffManage, HotelAuthorizationScope.Organization(2)));
    }

    [Fact]
    public async Task ScopedExplicitPermissionRequiresTrustedSourceAndDoesNotEscalateItsScope()
    {
        var snapshot = Snapshot(new HotelScopedGrant(P1, [], [HotelPermissions.RoomsConfigure]));
        var evaluator = new HotelPermissionEvaluator(new Source(snapshot));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P2));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.PlatformManage, HotelAuthorizationScope.Platform()));
        var noGrants = new HotelPermissionEvaluator(new Source(Snapshot()));
        var forged = Actor("staff", "SharannOSSuperAdmin");
        ((ClaimsIdentity)forged.Identity!).AddClaim(new("Permission", HotelPermissions.RoomsConfigure));
        Assert.False(await noGrants.HasAsync(forged, HotelPermissions.RoomsConfigure, P1));
    }

    [Fact]
    public async Task PlatformGrantCannotAuthorizeNonexistentOrInconsistentResources()
    {
        var evaluator = new HotelPermissionEvaluator(new Source(Snapshot(Grant(HotelAuthorizationScope.Platform(), "SharannOSSuperAdmin"))));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.PlatformManage, HotelAuthorizationScope.Platform()));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, Foreign));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, HotelAuthorizationScope.Property(1, 999)));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, HotelAuthorizationScope.Property(1, 21)));
        var forgedPlatformGrant = new HotelPermissionEvaluator(new Source(Snapshot(Grant(HotelAuthorizationScope.Platform(), "Admin"))));
        Assert.False(await forgedPlatformGrant.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("missing-membership")]
    [InlineData("missing-organization")]
    [InlineData("inactive-organization")]
    [InlineData("inactive-property")]
    [InlineData("wrong-organization")]
    [InlineData("duplicate-property")]
    [InlineData("wrong-actor")]
    public async Task MissingOrInconsistentScopeFactsFailClosed(string failure)
    {
        var snapshot = Snapshot(Grant(P1, "Admin"));
        snapshot = failure switch
        {
            "inactive" => snapshot with { IsActive = false },
            "missing-membership" => snapshot with { Grants = [] },
            "missing-organization" => snapshot with { Organizations = [] },
            "inactive-organization" => snapshot with { Organizations = [new(1, false), new(2, true)] },
            "inactive-property" => snapshot with { Properties = [new(1, 11, false)] },
            "wrong-organization" => snapshot with { Properties = [new(2, 11, true)] },
            "duplicate-property" => snapshot with { Properties = [new(1, 11, true), new(2, 11, true)] },
            "wrong-actor" => snapshot with { ActorId = "other" },
            _ => throw new InvalidOperationException()
        };
        Assert.False(await new HotelPermissionEvaluator(new Source(snapshot)).HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
    }

    [Fact]
    public async Task UnknownPermissionInvalidScopeAndAnonymousRequestsDoNotReadSource()
    {
        var source = new Source(Snapshot(Grant(P1, "Admin")));
        var evaluator = new HotelPermissionEvaluator(source);
        Assert.False(await evaluator.HasAsync(Actor(), "unknown", P1));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, HotelAuthorizationScope.Property(0, 11)));
        Assert.False(await evaluator.HasAsync(new ClaimsPrincipal(), HotelPermissions.RoomsConfigure, P1));
        var ambiguous = Actor();
        ambiguous.AddIdentity(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "other")], "other"));
        Assert.False(await evaluator.HasAsync(ambiguous, HotelPermissions.RoomsConfigure, P1));
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task RevocationIsReadAgainAndSourceFailureCannotGrant()
    {
        var source = new Source(Snapshot(Grant(P1, "Admin")));
        var evaluator = new HotelPermissionEvaluator(source);
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
        source.Snapshot = source.Snapshot with { Grants = [] };
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
        Assert.Equal(2, source.Reads);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new HotelPermissionEvaluator(new FailingSource()).HasAsync(Actor(), HotelPermissions.RoomsConfigure, P1));
    }

    private sealed class FailingSource : IHotelAuthorizationSource
    {
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal p, CancellationToken ct = default) =>
            throw new InvalidOperationException("Controlled source failure");
    }

    [Fact]
    public async Task SetupContextPermitsConfigurationButNotOperationalGrants()
    {
        var snapshot = Snapshot(Grant(P1, "Manager")) with { Properties = [new(1, 11, false, true)] };
        var evaluator = new HotelPermissionEvaluator(new Source(snapshot));
        Assert.True(await evaluator.HasAsync(Actor(), HotelPermissions.PropertyConfigure, P1));
        Assert.False(await evaluator.HasAsync(Actor(), HotelPermissions.ReservationsManage, P1));
        var withoutManagerAccess = snapshot with { Grants = [new(P1, ["Manager"], CanConfigureProperty: false)] };
        Assert.False(await new HotelPermissionEvaluator(new Source(withoutManagerAccess))
            .HasAsync(Actor(), HotelPermissions.PropertyConfigure, P1));
    }

    [Fact]
    public void TenantContextRulesHaveNoDefaultOrStaleSelectionFallback()
    {
        Assert.Equal(0, HotelTenantScopeRules.Current(HotelAuthorizationSnapshot.Denied).PropertyId);
        Assert.Equal(0, HotelTenantScopeRules.Current(Snapshot()).PropertyId);
        var snapshot = Snapshot(Grant(P1, "FrontDesk"));
        Assert.Equal(11, HotelTenantScopeRules.Current(snapshot).PropertyId);
        Assert.Equal(0, HotelTenantScopeRules.Current(snapshot with { SelectedPropertyId = 21 }).PropertyId);
        Assert.False(HotelTenantScopeRules.CanProperty(snapshot, 21));
        Assert.False(HotelTenantScopeRules.CanProperty(snapshot, 0));
        Assert.False(HotelTenantScopeRules.CanOrganization(snapshot, 2));
        Assert.True(HotelTenantScopeRules.CanOrganization(snapshot, 1));
    }

    private static ServiceCollection Services(Source source)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHotelAuthorizationSource>(source);
        services.AddHotelRbacFoundation();
        return services;
    }

    [Fact]
    public async Task CompatibilityTenantContextDeniesBeforeAnyLegacyReadOrWriteOnMissingScope()
    {
        var source = new Source(Snapshot());
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = Actor() } };
        // The explicit source owns all facts; no DbContext/UserManager is instantiated or queried.
        var context = new Dotnetdashboard.Application.Tenancy.TenantContext(null!, accessor, null!, source);
        await Assert.ThrowsAsync<HotelScopeUnavailableException>(() => context.GetCurrentAsync());
        Assert.False(await context.CanAccessPropertyAsync(11));
        source.Snapshot = Snapshot(Grant(P1, "FrontDesk"));
        Assert.Equal(11, (await context.GetCurrentAsync()).PropertyId);
        source.Snapshot = source.Snapshot with { SelectedPropertyId = 21 };
        await Assert.ThrowsAsync<HotelScopeUnavailableException>(() => context.GetCurrentAsync());
        accessor.HttpContext.User = new ClaimsPrincipal();
        var reads = source.Reads;
        await Assert.ThrowsAsync<HotelScopeUnavailableException>(() => context.GetCurrentAsync());
        Assert.Equal(reads, source.Reads);
    }

    [Fact]
    public async Task MissingApiScopeIsForbiddenAndUnrelatedProgrammingErrorsAreNotMasked()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/api/v1/manager/command-center";
        http.Response.Body = new MemoryStream();
        await HotelScopeFailure.HandleAsync(http, _ => throw new HotelScopeUnavailableException());
        Assert.Equal(403, http.Response.StatusCode);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HotelScopeFailure.HandleAsync(new DefaultHttpContext(), _ => throw new InvalidOperationException("Controlled failure")));
    }

    private sealed class RecordingAuthentication : IAuthenticationService
    {
        public bool Forbidden { get; private set; }
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext c, string? s) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext c, string? s, AuthenticationProperties? p) => throw new InvalidOperationException();
        public Task ForbidAsync(HttpContext c, string? s, AuthenticationProperties? p)
        { Forbidden = true; Assert.Null(s); return Task.CompletedTask; }
        public Task SignInAsync(HttpContext c, string? s, ClaimsPrincipal u, AuthenticationProperties? p) => throw new InvalidOperationException();
        public Task SignOutAsync(HttpContext c, string? s, AuthenticationProperties? p) => throw new InvalidOperationException();
    }

    [Fact]
    public async Task MissingMvcScopeUsesExistingAuthenticationForbidContract()
    {
        var authentication = new RecordingAuthentication();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(authentication).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Path = "/Dashboard";
        await HotelScopeFailure.HandleAsync(http, _ => throw new HotelScopeUnavailableException());
        Assert.True(authentication.Forbidden);
    }

    [Fact]
    public void MalformedGrantsAndDuplicateOrganizationFactsNeverCreateTenantAccess()
    {
        var duplicate = Snapshot(Grant(P1, "Admin")) with { Organizations = [new(1, true), new(1, true)] };
        Assert.False(HotelTenantScopeRules.CanProperty(duplicate, 11));
        Assert.Equal(0, HotelTenantScopeRules.Current(duplicate).PropertyId);
        var malformed = Snapshot(Grant(new HotelAuthorizationScope(HotelScopeKind.Platform, 1, 11), "SharannOSSuperAdmin"));
        Assert.False(HotelAuthorizationRules.Has(malformed, HotelPermissions.RoomsConfigure, P1));
        Assert.False(HotelTenantScopeRules.CanOrganization(malformed, 1));
        Assert.Equal(0, HotelTenantScopeRules.Current(malformed).PropertyId);
    }

    [Fact]
    public async Task RegisteredPoliciesAuthorizeExplicitResourceAndDenyMissingResource()
    {
        using var services = Services(new Source(Snapshot(Grant(P1, "Admin")))).BuildServiceProvider();
        using var scope = services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var policy = HotelPermissionPolicies.For(HotelPermissions.RoomsConfigure);
        Assert.True((await auth.AuthorizeAsync(Actor(), new HotelAuthorizationResource(P1), policy)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Actor(), null, policy)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(Actor(), new HotelAuthorizationResource(Foreign), policy)).Succeeded);
        Assert.IsType<Source>(scope.ServiceProvider.GetRequiredService<IHotelAuthorizationSource>());
    }

    [Fact]
    public async Task MvcAndApiResourceHandlersRequireServerResolvedScope()
    {
        using var services = Services(new Source(Snapshot(Grant(P1, "Admin")))).BuildServiceProvider();
        using var scope = services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var policy = HotelPermissionPolicies.For(HotelPermissions.RoomsConfigure);
        var http = new DefaultHttpContext();
        http.Request.RouteValues["propertyId"] = "11"; // Caller data alone does not authorize.
        Assert.False((await auth.AuthorizeAsync(Actor(), http, policy)).Succeeded);
        http.Items[HotelAuthorizationResource.HttpContextKey] = new HotelAuthorizationResource(P1);
        Assert.True((await auth.AuthorizeAsync(Actor(), http, policy)).Succeeded);
        var mvc = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []);
        Assert.True((await auth.AuthorizeAsync(Actor(), mvc, policy)).Succeeded);
    }

    [Fact]
    public async Task NewPoliciesDoNotReplaceExistingLegacyRolePolicies()
    {
        var services = Services(new Source(Snapshot()));
        services.AddAuthorization(o => o.AddPolicy("ExistingAdmin", p => p.RequireRole("Admin")));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var user = await new HotelRoleClaimsTransformation().TransformAsync(Actor("staff", "Owner"));
        Assert.True((await scope.ServiceProvider.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(user, null, "ExistingAdmin")).Succeeded);
    }

    [Fact]
    public void RealMvcInventoryRequiresNoApplicationHostOrDatabase()
    {
        var services = Services(new Source(HotelAuthorizationSnapshot.Denied));
        services.AddSingleton(new DiagnosticListener("RbacInventory"));
        services.AddSingleton<DiagnosticSource>(sp => sp.GetRequiredService<DiagnosticListener>());
        services.AddControllers().AddApplicationPart(typeof(AdminAuthController).Assembly);
        using var provider = services.BuildServiceProvider();
        var entries = provider.GetRequiredService<HotelRoutePermissionInventory>().Read();
        Assert.True(entries.Count > 250);
        Assert.Contains(entries, e => e.Controller == "ManageRoom" && e.Action == "Edit" && e.Coverage == "ScopedActionFilter");
        Assert.Contains(entries, e => e.Controller == "Accounts" && e.Action == "Purchase" && e.Coverage == "ScopedActionFilter");
        Assert.Contains(entries, e => e.Controller == "Finance" && e.Action == "ApplyDiscount" && e.Coverage == "ScopedActionFilter");
        Assert.DoesNotContain(entries, e => e.Coverage == "ScopedPolicyPending");
        Assert.Contains(entries, e => e.Controller == "Palace" && e.Action == "Index" && e.PublicIntent == "Public property content");
        Assert.Contains(entries, e => e.Controller == "Booking" && e.Action == "Confirmation" && e.PublicIntent!.Contains("capability"));
        Assert.Contains(entries, e => e.Controller == "Automation" && e.Action == "ViewDocument" && e.Coverage == "AnonymousOverride");
        Assert.Contains(entries, e => e.Controller == "Booking" && e.Action == "Confirmation" && e.Coverage == "PublicUnclassified");
        Assert.Contains(entries, e => e.Controller == "StaffMobileApi" && e.Roles.Count > 0);
        Assert.All(entries, e => Assert.NotEmpty(e.Methods));
        var synthetic = new ControllerActionDescriptor
        {
            ControllerName = "Synthetic", ActionName = "Scoped",
            ControllerTypeInfo = typeof(RbacFoundationTests).GetTypeInfo(),
            MethodInfo = typeof(RbacFoundationTests).GetMethod(nameof(RealMvcInventoryRequiresNoApplicationHostOrDatabase))!,
            EndpointMetadata = new List<object> { new AuthorizeAttribute(HotelPermissionPolicies.For(HotelPermissions.RoomsRead)) }
        };
        Assert.Equal("ScopedPermission", Assert.Single(HotelRoutePermissionInventory.Describe([synthetic])).Coverage);
        // Generated test artifact under bin/, not a source/configuration/database file.
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "RbacRoutePermissionInventory.json"),
            JsonSerializer.Serialize(entries));
        output.WriteLine($"Inventory: {entries.Count} MVC action descriptors; {entries.Select(e => e.Controller).Distinct().Count()} controllers.");
    }
}

