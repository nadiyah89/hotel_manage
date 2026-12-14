using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Dotnetdashboard.Application.Authorization;

public enum HotelEndpointTarget { Platform, CallerOrganization, CurrentProperty, Property, Room, FoodOrder, FoodOrderItem, GuestRequest, Document, Booking, RequestedProperty, RoomCategory, Stay, Folio, ReservationCapture, ReservationRefund, HousekeepingTask }

public interface IHotelEndpointScopeResolver
{
    Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id,
        ActionExecutingContext context);
}

/// <summary>Action filter runs after binding but before any action effects. IDs select resources, never grants.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HotelScopedEndpointAttribute(string permission, HotelEndpointTarget target,
    string? argument = null) : Attribute, IAsyncActionFilter, IOrderedFilter
{
    public int Order => -2000;
    public string Permission => permission;
    public HotelEndpointTarget Target => target;
    public string? Argument => argument;
    public string? FoodStatusArgument { get; set; }
    public string? AlternativePermission { get; set; }
    public bool RequireCurrentProperty { get; set; }
    public string? ExpectedPropertyArgument { get; set; }
    public bool OptionalResource { get; set; }
    public string? AuthenticationScheme { get; set; }

    private ForbidResult Denied() => AuthenticationScheme == null ? new ForbidResult() : new ForbidResult(AuthenticationScheme);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!HotelAuthorizationRules.TryActor(context.HttpContext.User, out _))
        { context.Result = Denied(); return; }
        var id = BoundValue(context, argument);
        // Optional nested resources are additional checks, never a substitute for the required parent guard.
        if (OptionalResource && id is null) { await next(); return; }
        var services = context.HttpContext.RequestServices;
        var scope = await services.GetRequiredService<IHotelEndpointScopeResolver>()
            .ResolveAsync(target, id, context);
        if (scope != null && ExpectedPropertyArgument != null &&
            (BoundValue(context, ExpectedPropertyArgument) is not int expectedProperty || scope.PropertyId != expectedProperty))
        { context.Result = Denied(); return; }
        if (scope != null && RequireCurrentProperty)
        {
            var current = await services.GetRequiredService<IHotelEndpointScopeResolver>()
                .ResolveAsync(HotelEndpointTarget.CurrentProperty, null, context);
            if (current is null || current != scope) { context.Result = Denied(); return; }
        }
        var required = FoodStatusArgument == null ? permission :
            FoodTransitionPermission(BoundValue(context, FoodStatusArgument) as string);
        var evaluator = services.GetRequiredService<IHotelPermissionEvaluator>();
        if (scope is null || (!await evaluator.HasAsync(context.HttpContext.User, required, scope, context.HttpContext.RequestAborted) &&
            (AlternativePermission is null || !await evaluator.HasAsync(context.HttpContext.User, AlternativePermission, scope, context.HttpContext.RequestAborted))))
        { context.Result = Denied(); return; }
        await next();
    }

    internal static object? BoundValue(ActionExecutingContext context, string? path)
    {
        if (path is null) return null;
        var parts = path.Split('.');
        if (!context.ActionArguments.TryGetValue(parts[0], out var value)) return null;
        foreach (var part in parts.Skip(1)) value = value?.GetType().GetProperty(part)?.GetValue(value);
        return value;
    }

    public static string FoodTransitionPermission(string? status) =>
        status?.Trim() is "OutForDelivery" or "Delivered"
            ? HotelPermissions.DiningOrderDeliver : HotelPermissions.DiningKdsUpdate;
}
