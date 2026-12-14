using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Dotnetdashboard.Application.Authorization;

public sealed record HotelRoutePermissionEntry(string Controller, string Action, string Signature,
    string Route, IReadOnlyList<string> Methods, IReadOnlyList<string> Roles,
    IReadOnlyList<string> Policies, string Coverage, IReadOnlyList<string> ScopedChecks, string? PublicIntent = null);

/// <summary>Metadata only: never constructs controllers, starts a host or queries a database.</summary>
public sealed class HotelRoutePermissionInventory(IActionDescriptorCollectionProvider descriptors)
{
    public IReadOnlyList<HotelRoutePermissionEntry> Read() =>
        Describe(descriptors.ActionDescriptors.Items.OfType<ControllerActionDescriptor>());

    public static IReadOnlyList<HotelRoutePermissionEntry> Describe(IEnumerable<ControllerActionDescriptor> actions) =>
        actions.Select(action =>
        {
            var metadata = action.EndpointMetadata ?? new List<object>();
            var auth = action.ControllerTypeInfo.GetCustomAttributes(true).OfType<IAuthorizeData>()
                .Concat(action.MethodInfo.GetCustomAttributes(true).OfType<IAuthorizeData>())
                .Concat(metadata.OfType<IAuthorizeData>()).ToArray();
            var anonymous = action.ControllerTypeInfo.IsDefined(typeof(AllowAnonymousAttribute), true) ||
                action.MethodInfo.IsDefined(typeof(AllowAnonymousAttribute), true) || metadata.OfType<IAllowAnonymous>().Any();
            var roles = auth.Where(a => !string.IsNullOrEmpty(a.Roles)).Select(a => a.Roles!).Distinct().ToArray();
            var policies = auth.Where(a => !string.IsNullOrEmpty(a.Policy)).Select(a => a.Policy!).Distinct().ToArray();
            var scopedFilters = action.ControllerTypeInfo.GetCustomAttributes(true).OfType<HotelScopedEndpointAttribute>()
                .Concat(action.MethodInfo.GetCustomAttributes(true).OfType<HotelScopedEndpointAttribute>()).ToArray();
            var scopedChecks = scopedFilters.Select(f => f.FoodStatusArgument != null
                ? $"Dining.Kds.Update / Dining.Order.Deliver by {f.FoodStatusArgument}: {f.Target}({f.Argument})"
                : $"{f.Permission}{(f.AlternativePermission != null ? " OR " + f.AlternativePermission : "")}: {f.Target}({f.Argument})" +
                    (f.RequireCurrentProperty ? "; selected property must match" : "") +
                    (f.ExpectedPropertyArgument != null ? $"; must match {f.ExpectedPropertyArgument}" : "") +
                    (f.OptionalResource ? "; optional nested resource" : "")).ToArray();
            var remainingGuard = action.MethodInfo.IsDefined(typeof(HotelRemainingAuthorizationAttribute), true);
            var remainingPlan = remainingGuard ? HotelRemainingPlans.For(action.ControllerName, action.ActionName) : null;
            if (remainingGuard) scopedChecks = scopedChecks.Concat([remainingPlan == null ? "Unmapped guard: fail closed" :
                $"Live scoped {(remainingPlan.Permission ?? "existing role gate")}; {remainingPlan.Resource ?? "property"}({remainingPlan.Argument}); all populated ownership links" +
                (remainingPlan.Decision != null ? $"; APPROVAL PENDING: {remainingPlan.Decision}" : "")]).ToArray();
            if (remainingPlan?.WritePermission != null)
                scopedChecks = scopedChecks.Concat([$"POST requires {remainingPlan.WritePermission}; GET requires {remainingPlan.Permission}"]).ToArray();
            var coverage = anonymous ? "AnonymousOverride" :
                remainingGuard && remainingPlan?.Decision != null ? "ScopedPolicyPending" :
                remainingGuard ? "ScopedActionFilter" :
                scopedFilters.Length > 0 ? "ScopedActionFilter" :
                policies.Any(p => p.StartsWith(HotelPermissionPolicies.Prefix, StringComparison.Ordinal)) ? "ScopedPermission" :
                roles.Length > 0 ? "LegacyRoleOnly" : auth.Length > 0 ? "OtherAuthorization" : "PublicUnclassified";
            var methods = action.ActionConstraints?.OfType<HttpMethodActionConstraint>()
                .SelectMany(c => c.HttpMethods).Distinct().ToArray() ?? [];
            return new HotelRoutePermissionEntry(action.ControllerName, action.ActionName,
                action.MethodInfo.ToString() ?? action.ActionName,
                action.AttributeRouteInfo?.Template ?? $"conventional:{action.ControllerName}/{action.ActionName}",
                methods.Length == 0 ? ["ANY"] : methods,
                roles, policies, coverage, scopedChecks, anonymous || auth.Length == 0 ? PublicIntent(action.ControllerName, action.ActionName) : null);
        }).OrderBy(e => e.Controller, StringComparer.Ordinal).ThenBy(e => e.Action, StringComparer.Ordinal)
            .ThenBy(e => e.Signature, StringComparer.Ordinal).ToArray();

    private static string? PublicIntent(string controller, string action) => (controller, action) switch
    {
        ("AdminAuth", "Index" or "Loginview" or "AccessDenied" or "Authenticate" or "ForgotPassword" or "ResetPassword" or "ResetPasswordView") => "Public staff authentication/recovery entry",
        ("StaffMobileAuth", "Login") => "Public staff bearer login; credentials required",
        ("Palace", _) => "Public property content",
        ("Booking", "Confirmation") => "Public entry; expiring booking capability or scoped staff required",
        ("Booking", _) => "Public booking/checkout journey; existing signed submission/payment controls retained",
        ("GuestPortal", "Index" or "Access") => "Public guest QR entry; existing token/resource validation",
        ("GuestPortal", _) => "Public guest capability mutation; not staff authentication",
        ("Guest", "OrderFood") => "Public resident capability + active stay; server-rebuilt order/payment data",
        ("Guest", "BookRoom") => "Public expiring booking-selection proof; server-rebuilt pending request",
        ("Guest", _) => "Public room information or order-specific random capability",
        ("Automation", "ViewDocument") => "Public document capability; persisted nonce/void state and configured type expiry required",
        ("PaymentWebhook", "HandleCashfreeWebhook") => "Public provider callback; provider verification required",
        _ => null
    };
}

