using System.Reflection;
using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Controllers.Api;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

// No database/provider, application host or collection fixture is instantiated.
public sealed class RbacModuleSliceTests
{
    private static HotelAuthorizationScope P1 => HotelAuthorizationScope.Property(1, 11);
    private static HotelAuthorizationScope P2 => HotelAuthorizationScope.Property(1, 12);
    private sealed class Source(string role) : IHotelAuthorizationSource
    {
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(
            new HotelAuthorizationSnapshot("staff", true, [new(1, true), new(2, true)],
                [new(1, 11, true), new(1, 12, true), new(2, 21, true)], [new(P1, [role])]));
    }
    private sealed class Resolver(HotelAuthorizationScope? actual, HotelAuthorizationScope? current) : IHotelEndpointScopeResolver
    {
        public object? Id;
        public Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id, ActionExecutingContext context)
        {
            if (target == HotelEndpointTarget.CurrentProperty) return Task.FromResult(current);
            Id = id;
            return Task.FromResult(actual);
        }
    }
    private static async Task<(bool Executed, ActionExecutingContext Context)> Run(HotelScopedEndpointAttribute filter,
        HotelAuthorizationScope? actual, HotelAuthorizationScope? current, string role = "Admin", Dictionary<string, object?>? args = null)
    {
        using var services = new ServiceCollection().AddSingleton<IHotelEndpointScopeResolver>(new Resolver(actual, current))
            .AddSingleton<IHotelAuthorizationSource>(new Source(role)).AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>()
            .BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services, User = new(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "staff"), new Claim(ClaimTypes.Role, "SharannOSSuperAdmin")], IdentityConstants.ApplicationScheme))
        };
        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), args ?? new(), new object());
        var executed = false;
        await filter.OnActionExecutionAsync(context, () =>
        { executed = true; return Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller)); });
        return (executed, context);
    }

    [Theory]
    [InlineData(typeof(ManageRoomController), "UpdateStatus", "Rooms.Configure", HotelEndpointTarget.Room)]
    [InlineData(typeof(RoomCategoriesController), "Delete", "Rooms.Configure", HotelEndpointTarget.RoomCategory)]
    [InlineData(typeof(GuestBookingsController), "ConfirmBooking", "Reservations.Manage", HotelEndpointTarget.Booking)]
    [InlineData(typeof(GuestBookingsController), "UpdateStatus", "Reservations.Manage", HotelEndpointTarget.Booking)]
    [InlineData(typeof(RoomServiceController), "ExecuteCheckOut", "Stays.Manage", HotelEndpointTarget.Stay)]
    [InlineData(typeof(FinanceController), "FolioDrawer", "Finance.Read", HotelEndpointTarget.Folio)]
    [InlineData(typeof(FinanceController), "RequestReservationRefund", "Refund.Request", HotelEndpointTarget.ReservationCapture)]
    [InlineData(typeof(FinanceController), "RetryReservationRefund", "Refund.Request", HotelEndpointTarget.ReservationRefund)]
    [InlineData(typeof(FinanceController), "RefreshReservationRefund", "Refund.Review", HotelEndpointTarget.ReservationRefund)]
    public async Task ResourceGuardsDenyForeignResourcesBeforeEffects(Type controller, string action, string permission, HotelEndpointTarget target)
    {
        var guard = controller.GetMethod(action)!.GetCustomAttributes<HotelScopedEndpointAttribute>().Single(g => g.Target == target);
        Assert.Equal(permission, guard.Permission);
        Assert.True(guard.RequireCurrentProperty);
        var denied = await Run(guard, P2, P1, args: new() { [guard.Argument!] = 7 });
        Assert.False(denied.Executed);
        Assert.IsType<ForbidResult>(denied.Context.Result);
    }

    [Theory]
    [InlineData("AssignRoom")]
    [InlineData("QuoteUpgrade")]
    [InlineData("ExecuteUpgrade")]
    public void BothSidesOfRoomAssignmentsAndMovesAreScoped(string action)
    {
        var type = action == "AssignRoom" ? typeof(GuestBookingsController) : typeof(RoomServiceController);
        var guards = type.GetMethod(action)!.GetCustomAttributes<HotelScopedEndpointAttribute>().ToArray();
        Assert.Contains(guards, g => g.Target == HotelEndpointTarget.Room && g.RequireCurrentProperty);
        Assert.Contains(guards, g => g.Target == (action == "AssignRoom" ? HotelEndpointTarget.Booking : HotelEndpointTarget.Stay) && g.RequireCurrentProperty);
    }

    [Fact]
    public async Task CrossPropertyCheckInCannotReachCheckInServiceOrCrmWrites()
    {
        var method = typeof(RoomServiceController).GetMethods().Single(m => m.Name == "CheckIn" && m.GetParameters()[0].ParameterType == typeof(CheckIn));
        var roomGuard = method.GetCustomAttributes<HotelScopedEndpointAttribute>().Single(g => g.Target == HotelEndpointTarget.Room);
        var denied = await Run(roomGuard, P2, P1, args: new() { ["model"] = new CheckIn { RoomId = 8, PropertyId = 11 } });
        Assert.False(denied.Executed);
        Assert.Contains(method.GetCustomAttributes<HotelScopedEndpointAttribute>(), g => g.Target == HotelEndpointTarget.Booking && g.OptionalResource);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(12, false)]
    public async Task StaffTaskQueryPropertyIsAnAssertionNotAGrant(int requested, bool allowed)
    {
        var guard = typeof(StaffMobileApiController).GetMethod("StartTask")!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(HotelEndpointTarget.HousekeepingTask, guard.Target);
        var result = await Run(guard, P1, P1, "Housekeeping", new() { ["id"] = 7, ["propertyId"] = requested });
        Assert.Equal(allowed, result.Executed);
        if (!allowed) Assert.Equal(StaffMobileAuthentication.Scheme, Assert.Single(Assert.IsType<ForbidResult>(result.Context.Result).AuthenticationSchemes));
    }

    [Theory]
    [InlineData("AssignTask", "StartTask", "Housekeeping.Work")]
    [InlineData("CompleteTask", "CompleteTask", "Housekeeping.Work")]
    [InlineData("InspectTask", "InspectTask", "Housekeeping.Inspect")]
    public void MvcAndStaffApiShareScopedTaskPermissions(string mvc, string api, string permission)
    {
        var mvcGuard = typeof(HousekeepingController).GetMethod(mvc)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        var apiGuard = typeof(StaffMobileApiController).GetMethod(api)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(permission, mvcGuard.Permission);
        Assert.Equal(permission, apiGuard.Permission);
        Assert.Equal(HotelEndpointTarget.HousekeepingTask, mvcGuard.Target);
        Assert.Equal(mvcGuard.Target, apiGuard.Target);
    }

    [Fact]
    public async Task MissingActualResourceAndRevokedPermissionRejectClaims()
    {
        var guard = typeof(FinanceController).GetMethod("RequestReservationRefund")!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.False((await Run(guard, null, P1)).Executed);
        Assert.False((await Run(guard, P1, P1, "FrontDesk")).Executed);
        Assert.True((await Run(guard, P1, P1, "Manager")).Executed);
    }

    [Fact]
    public async Task RefundGuardsUseResolvedPaymentScopeWithoutRequiringCallerBookingIds()
    {
        // The controlled resolver stands in for server payment ownership; this does not prove SQL query behavior.
        var guard = typeof(FinanceController).GetMethod("RetryReservationRefund")!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(HotelEndpointTarget.ReservationRefund, guard.Target);
        var result = await Run(guard, P1, P1, "Manager", new() { ["id"] = "refund-reference" });
        Assert.True(result.Executed);
    }

    [Fact]
    public async Task OptionalNestedResourceStillRequiresParentAuthorization()
    {
        var parent = new HotelScopedEndpointAttribute(HotelPermissions.StaysManage, HotelEndpointTarget.CurrentProperty);
        Assert.False((await Run(parent, P1, P1, "Housekeeping")).Executed);
        var optional = new HotelScopedEndpointAttribute(HotelPermissions.StaysManage, HotelEndpointTarget.Booking, "bookingId") { OptionalResource = true };
        Assert.True((await Run(optional, P1, P1)).Executed);
        Assert.False((await Run(optional, P2, P1, args: new() { ["bookingId"] = 4 })).Executed);
    }

    [Fact]
    public void AlternateSetupRoomPathsKeepExistingPropertyConfigurationRights()
    {
        foreach (var name in new[] { "CreateRoom", "BulkCreateRooms", "ToggleRoomStatus" })
        {
            var guards = typeof(PropertySetupController).GetMethod(name)!.GetCustomAttributes<HotelScopedEndpointAttribute>().ToArray();
            Assert.Contains(guards, g => g.Target == HotelEndpointTarget.Property && g.Permission == HotelPermissions.PropertyConfigure);
            Assert.Contains(guards, g => g.ExpectedPropertyArgument == "propertyId");
        }
    }

    [Fact]
    public void DraftRoomConfigurationPreservesOnboardingWithoutOperationalGrants()
    {
        var scope = P1;
        var actor = new HotelAuthorizationSnapshot("staff", true, [new(1, false, true)], [new(1, 11, false, true)],
            [new(scope, ["Admin"], CanConfigureProperty: true)]);
        Assert.True(HotelAuthorizationRules.Has(actor, HotelPermissions.RoomsRead, scope));
        Assert.True(HotelAuthorizationRules.Has(actor, HotelPermissions.RoomsConfigure, scope));
        Assert.False(HotelAuthorizationRules.Has(actor, HotelPermissions.StaysManage, scope));
        actor = actor with { Grants = [new(scope, ["Admin"], CanConfigureProperty: false)] };
        Assert.False(HotelAuthorizationRules.Has(actor, HotelPermissions.RoomsRead, scope));
        Assert.False(HotelAuthorizationRules.Has(actor, HotelPermissions.RoomsConfigure, scope));
    }
}
