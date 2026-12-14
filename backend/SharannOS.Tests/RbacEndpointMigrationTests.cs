using System.Reflection;
using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

// Controlled resource/snapshot doubles only. No DbContext/provider/host is instantiated.
public class RbacEndpointMigrationTests
{
    private static HotelAuthorizationScope Property => HotelAuthorizationScope.Property(1, 11);
    private static ClaimsPrincipal Actor(params string[] roles) => new(new ClaimsIdentity(
        new[] { new Claim(ClaimTypes.NameIdentifier, "staff") }.Concat(roles.Select(r => new Claim(ClaimTypes.Role, r))),
        IdentityConstants.ApplicationScheme));
    private static HotelAuthorizationSnapshot Snapshot(params string[] roles) => new("staff", true,
        [new(1, true), new(2, true)], [new(1, 11, true), new(2, 21, true)],
        [new(HotelAuthorizationScope.Organization(1), roles)]);
    private sealed class Source(HotelAuthorizationSnapshot snapshot) : IHotelAuthorizationSource
    {
        public HotelAuthorizationSnapshot Snapshot = snapshot;
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Snapshot);
    }
    private sealed class Resolver(HotelAuthorizationScope? scope) : IHotelEndpointScopeResolver
    {
        public object? SeenId;
        public int Reads;
        public Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id, ActionExecutingContext context)
        { Reads++; SeenId = id; return Task.FromResult(scope); }
    }
    private sealed class Delegation(bool allowed) : IHotelStaffDelegation
    {
        public IReadOnlyList<string> Roles = [];
        public string? Target;
        public Task<bool> CanAsync(ClaimsPrincipal principal, HotelAuthorizationScope scope, string? targetId,
            IReadOnlyList<string> requestedRoles, string? accessRole, bool membershipOnly, bool selfProfileOnly, CancellationToken ct)
        { Roles = requestedRoles; Target = targetId; return Task.FromResult(allowed); }
    }
    private static ActionExecutingContext Context(IServiceProvider services, Dictionary<string, object?>? arguments = null, ClaimsPrincipal? actor = null)
    {
        var http = new DefaultHttpContext { RequestServices = services, User = actor ?? Actor() };
        return new(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>(),
            arguments ?? new(), new object());
    }
    private static ServiceProvider Services(Resolver resolver, Source source) => new ServiceCollection()
        .AddSingleton<IHotelEndpointScopeResolver>(resolver).AddSingleton<IHotelAuthorizationSource>(source)
        .AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>().BuildServiceProvider();
    private static async Task<bool> Run(IAsyncActionFilter filter, ActionExecutingContext context)
    {
        var executed = false;
        await filter.OnActionExecutionAsync(context, () =>
        {
            executed = true;
            return Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller));
        });
        return executed;
    }

    [Theory]
    [InlineData("ClientAdmin", "Admin", true)]
    [InlineData("ClientAdmin", "Owner", true)]
    [InlineData("ClientAdmin", "ClientAdmin", false)]
    [InlineData("ClientAdmin", "TenantAdmin", false)]
    [InlineData("Admin", "Owner", false)]
    [InlineData("Owner", "Admin", false)]
    [InlineData("Admin", "Manager", true)]
    [InlineData("Admin", "FrontDesk", true)]
    [InlineData("Manager", "FrontDesk", false)]
    [InlineData("Admin", "SharannOSSuperAdmin", false)]
    [InlineData("Admin", "Unrecognized", false)]
    public void DelegationRequiresStrictlyLowerEffectivePrivileges(string actor, string target, bool expected) =>
        Assert.Equal(expected, HotelDelegationRules.CanDelegate(Snapshot(actor), Property, [], [target]));

    [Fact]
    public void ExistingSuperiorCannotBeDemotedOrManagedByAWeakerActor()
    {
        Assert.False(HotelDelegationRules.CanDelegate(Snapshot("Admin"), Property, ["ClientAdmin"], ["FrontDesk"]));
        Assert.False(HotelDelegationRules.CanDelegate(Snapshot("ClientAdmin"), HotelAuthorizationScope.Property(2, 21), [], ["FrontDesk"]));
        Assert.True(HotelDelegationRules.CanDelegate(Snapshot("Admin", "Accounts"), Property, ["Manager"], ["FrontDesk", "Housekeeping"]));
    }

    [Theory]
    [InlineData("Preparing", "Dining.Kds.Update")]
    [InlineData(" OutForDelivery ", "Dining.Order.Deliver")]
    [InlineData("Delivered", "Dining.Order.Deliver")]
    public async Task FormAndJsonPathsUseIdenticalScopedPermission(string status, string permission)
    {
        var source = new Source(Snapshot("FnbService"));
        var resolver = new Resolver(Property);
        using var services = Services(resolver, source);
        var form = typeof(FoodOrdersController).GetMethod(nameof(FoodOrdersController.UpdateStatus))!
            .GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        var json = typeof(FoodOrdersController).GetMethod(nameof(FoodOrdersController.UpdateOrderStatus))!
            .GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(permission, HotelScopedEndpointAttribute.FoodTransitionPermission(status));
        Assert.True(await Run(form, Context(services, new() { ["id"] = 7, ["status"] = status })));
        Assert.Equal(7, resolver.SeenId);
        Assert.True(await Run(json, Context(services, new() { ["req"] = new UpdateOrderStatusRequest { OrderId = 7, TargetStatus = status } })));
        Assert.Equal(7, resolver.SeenId);
    }

    [Fact]
    public async Task KitchenCannotUseEitherAlternatePathToDeliver()
    {
        using var services = Services(new Resolver(Property), new Source(Snapshot("KitchenChef")));
        foreach (var method in new[] { "UpdateStatus", "UpdateOrderStatus" })
        {
            var filter = typeof(FoodOrdersController).GetMethod(method)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
            var ctx = Context(services, new() { ["id"] = 7, ["status"] = "Delivered",
                ["req"] = new UpdateOrderStatusRequest { OrderId = 7, TargetStatus = "Delivered" } });
            Assert.False(await Run(filter, ctx));
            Assert.IsType<ForbidResult>(ctx.Result);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnresolvedOrForeignResourceNeverReachesEffectsDespiteAdminClaims(bool foreign)
    {
        var resolver = new Resolver(foreign ? HotelAuthorizationScope.Property(2, 21) : null);
        using var services = Services(resolver, new Source(Snapshot("FrontDesk")));
        var ctx = Context(services, new() { ["id"] = 7 }, Actor("SharannOSSuperAdmin", "Admin"));
        Assert.False(await Run(new HotelScopedEndpointAttribute(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "id"), ctx));
        Assert.IsType<ForbidResult>(ctx.Result);
    }

    [Fact]
    public async Task AnonymousIsRejectedBeforeResourceLookupAndRevocationIsReread()
    {
        var resolver = new Resolver(Property);
        var source = new Source(Snapshot("Admin"));
        using var services = Services(resolver, source);
        var filter = new HotelScopedEndpointAttribute(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "id");
        Assert.False(await Run(filter, Context(services, actor: new ClaimsPrincipal(new ClaimsIdentity()))));
        Assert.Equal(0, resolver.Reads);
        Assert.True(await Run(filter, Context(services)));
        source.Snapshot = HotelAuthorizationSnapshot.Denied;
        Assert.False(await Run(filter, Context(services)));
    }

    [Theory]
    [InlineData(typeof(ClientAdminController), "CreateStaff")]
    [InlineData(typeof(ClientAdminController), "EditStaff")]
    [InlineData(typeof(ClientAdminController), "AssignRoles")]
    [InlineData(typeof(ClientAdminController), "ToggleStatus")]
    [InlineData(typeof(ClientAdminController), "RemoveProperty")]
    [InlineData(typeof(ClientAdminController), "ResetPassword")]
    [InlineData(typeof(ClientAdminController), "SaveMembership")]
    [InlineData(typeof(ClientAdminController), "CreateUser")]
    [InlineData(typeof(AdminAuthController), "Register")]
    [InlineData(typeof(AdminAuthController), "RegisterUpdate")]
    [InlineData(typeof(AdminAuthController), "RegisterStatus")]
    [InlineData(typeof(PropertySetupController), "AssignStaff")]
    public void AllAlternateStaffWriteEntrypointsHaveScopeAndDelegationGuards(Type controller, string action)
    {
        var method = controller.GetMethod(action)!;
        Assert.NotEmpty(method.GetCustomAttributes<HotelScopedEndpointAttribute>());
        Assert.NotNull(method.GetCustomAttribute<HotelStaffMutationAttribute>());
        Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
    }

    [Theory]
    [InlineData("RoomQr")]
    [InlineData("RoomAccessLink")]
    [InlineData("RotateRoomQr")]
    [InlineData("PrintTentCard")]
    public async Task StaffQrOperationsAuthorizeActualRoomScope(string action)
    {
        var filter = typeof(GuestPortalController).GetMethod(action)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(HotelEndpointTarget.Room, filter.Target);
        var resolver = new Resolver(HotelAuthorizationScope.Property(2, 21));
        using var services = Services(resolver, new Source(Snapshot("Admin")));
        Assert.False(await Run(filter, Context(services, new() { ["roomId"] = 19 })));
        Assert.Equal(19, resolver.SeenId);
    }

    [Theory]
    [InlineData("DocumentDetails")]
    [InlineData("DocumentPreview")]
    [InlineData("DownloadDocument")]
    public async Task StaffDocumentActionsDenyCrossPropertyAccess(string action)
    {
        var filter = typeof(AutomationController).GetMethod(action)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(HotelEndpointTarget.Document, filter.Target);
        using var services = Services(new Resolver(HotelAuthorizationScope.Property(2, 21)), new Source(Snapshot("Admin")));
        Assert.False(await Run(filter, Context(services, new() { ["id"] = 17 })));
    }

    [Fact]
    public void IntentionallyPublicCapabilitiesAreNotReplacedWithStaffRbac()
    {
        foreach (var name in new[] { "Access", "OrderFood", "RequestLaundry", "BookSpaTreatment", "RequestService" })
            Assert.Empty(typeof(GuestPortalController).GetMethod(name)!.GetCustomAttributes<HotelScopedEndpointAttribute>());
        Assert.NotNull(typeof(AutomationController).GetMethod("ViewDocument")!.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public void StaffOnboardingInSetupRequiresConfigurationAuthorityButDoesNotEnableBookings()
    {
        var actor = Snapshot("Admin") with { Organizations = [new(1, false, true)], Properties = [new(1, 11, false, true)] };
        Assert.True(HotelAuthorizationRules.Has(actor, HotelPermissions.StaffManage, Property));
        Assert.False(HotelAuthorizationRules.Has(actor, HotelPermissions.ReservationsManage, Property));
        actor = actor with { Grants = [new(Property, ["Admin"], CanConfigureProperty: false)] };
        Assert.False(HotelAuthorizationRules.Has(actor, HotelPermissions.StaffManage, Property));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlternateRoleArrayFormIsGuardedBeforeStaffWrites(bool allowed)
    {
        var delegation = new Delegation(allowed);
        using var services = new ServiceCollection().AddSingleton<IHotelEndpointScopeResolver>(new Resolver(Property))
            .AddSingleton<IHotelStaffDelegation>(delegation).BuildServiceProvider();
        var context = Context(services, new() { ["userId"] = "other", ["roles"] = null });
        context.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";
        context.HttpContext.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
            { ["roles[]"] = new[] { "Owner", "ClientAdmin" } });
        var filter = typeof(ClientAdminController).GetMethod("AssignRoles")!.GetCustomAttribute<HotelStaffMutationAttribute>()!;
        Assert.Equal(allowed, await Run(filter, context));
        Assert.Equal(new[] { "Owner", "ClientAdmin" }, delegation.Roles);
        Assert.Equal("other", delegation.Target);
        if (!allowed) Assert.IsType<ForbidResult>(context.Result);
    }

    [Fact]
    public void RecoveryActionsUseActualBookingScopeAndRetainAntiforgery()
    {
        foreach (var action in new[] { "ReissueConfirmation", "RevokeConfirmation" })
        {
            var method = typeof(BookingController).GetMethod(action)!;
            var guard = Assert.Single(method.GetCustomAttributes<HotelScopedEndpointAttribute>());
            Assert.Equal(HotelEndpointTarget.Booking, guard.Target);
            Assert.Equal(HotelPermissions.ReservationsManage, guard.Permission);
            Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        }
    }
}
