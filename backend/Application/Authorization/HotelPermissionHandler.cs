using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dotnetdashboard.Application.Authorization;

public sealed record HotelPermissionRequirement(string Permission) : IAuthorizationRequirement;

public static class HotelPermissionPolicies
{
    public const string Prefix = "Hotel.Permission.";
    public static string For(string permission) => HotelPermissions.IsValid(permission)
        ? Prefix + permission : throw new ArgumentException("Unknown hotel permission.", nameof(permission));
}

public sealed class HotelPermissionHandler(IHotelPermissionEvaluator evaluator) : AuthorizationHandler<HotelPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, HotelPermissionRequirement requirement)
    {
        var http = context.Resource switch
        {
            HttpContext h => h,
            AuthorizationFilterContext f => f.HttpContext,
            _ => null
        };
        var resource = context.Resource as HotelAuthorizationResource ??
            (http?.Items.TryGetValue(HotelAuthorizationResource.HttpContextKey, out var value) == true
                ? value as HotelAuthorizationResource : null);
        if (resource is null || !await evaluator.HasAsync(context.User, requirement.Permission, resource.Scope,
            http?.RequestAborted ?? CancellationToken.None))
        {
            context.Fail();
            return;
        }
        context.Succeed(requirement);
    }
}

public static class HotelRbacRegistration
{
    public static IServiceCollection AddHotelRbacFoundation(this IServiceCollection services)
    {
        services.TryAddScoped<IHotelAuthorizationSource, LegacyHotelAuthorizationSource>();
        services.TryAddScoped<IHotelPermissionEvaluator, HotelPermissionEvaluator>();
        services.TryAddScoped<IHotelEndpointScopeResolver, LegacyHotelEndpointScopeResolver>();
        services.TryAddScoped<IHotelStaffDelegation, LegacyHotelStaffDelegation>();
        services.TryAddScoped<IHotelOwnedResourceReader, LegacyHotelOwnedResourceReader>();
        services.TryAddScoped<HotelOwnedResources>();
        services.TryAddScoped<HotelRemainingResourceGuard>();
        services.TryAddSingleton<HotelBookingCapabilityCodec>();
        services.TryAddSingleton<HotelDocumentCapabilityCodec>();
        services.TryAddSingleton<HotelCheckoutCapabilityCodec>();
        services.TryAddSingleton<HotelGuestSelection>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, HotelPermissionHandler>());
        services.TryAddSingleton<HotelRoutePermissionInventory>();
        services.AddAuthorization(options =>
        {
            foreach (var permission in HotelPermissions.All)
                options.AddPolicy(HotelPermissionPolicies.For(permission), policy => policy
                    .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme, StaffMobileAuthentication.Scheme)
                    .RequireAuthenticatedUser().AddRequirements(new HotelPermissionRequirement(permission)));
        });
        return services;
    }
}

