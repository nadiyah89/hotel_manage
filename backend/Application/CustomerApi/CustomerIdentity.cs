using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Application.CustomerApi;

// This scheme has no credential issuer or verifier until a reviewed customer
// identity integration is installed. Staff cookies, staff bearer tokens and
// Development Demo sessions cannot authenticate customer endpoints.
public static class CustomerAuthentication
{
    public const string Scheme = "CustomerBearer";
    public const string CustomerIdClaim = "sharannos:customer-id";
}

public sealed record VerifiedCustomer(string CustomerId, DateTimeOffset ExpiresAt);

public interface ICustomerCredentialVerifier
{
    Task<VerifiedCustomer?> VerifyAsync(string token, CancellationToken cancellationToken);
}

public sealed class UnconfiguredCustomerCredentialVerifier : ICustomerCredentialVerifier
{
    public Task<VerifiedCustomer?> VerifyAsync(string token, CancellationToken cancellationToken) =>
        Task.FromResult<VerifiedCustomer?>(null);
}

public sealed class CustomerBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ICustomerCredentialVerifier verifier) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();
        var token = header[7..].Trim();
        if (token.Length is < 16 or > 4096 || token.Contains(' '))
            return AuthenticateResult.Fail("Invalid customer credential.");
        var identity = await verifier.VerifyAsync(token, Context.RequestAborted);
        if (identity == null || string.IsNullOrWhiteSpace(identity.CustomerId) ||
            identity.ExpiresAt <= DateTimeOffset.UtcNow)
            return AuthenticateResult.Fail("Customer credential unavailable or expired.");
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, identity.CustomerId),
            new Claim(CustomerAuthentication.CustomerIdClaim, identity.CustomerId)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CustomerAuthentication.Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, CustomerAuthentication.Scheme));
    }
}

public sealed record CustomerResourceScope(string CustomerId, int OrganizationId, int PropertyId);

public static class CustomerOwnership
{
    public static bool Allows(ClaimsPrincipal principal, CustomerResourceScope resource,
        int? requestedOrganizationId = null, int? requestedPropertyId = null)
    {
        var identity = principal.Identities.SingleOrDefault(i =>
            i.IsAuthenticated && i.AuthenticationType == CustomerAuthentication.Scheme);
        return identity != null &&
            !string.IsNullOrWhiteSpace(resource.CustomerId) &&
            string.Equals(identity.FindFirst(CustomerAuthentication.CustomerIdClaim)?.Value,
                resource.CustomerId, StringComparison.Ordinal) &&
            resource.OrganizationId > 0 && resource.PropertyId > 0 &&
            (!requestedOrganizationId.HasValue || requestedOrganizationId == resource.OrganizationId) &&
            (!requestedPropertyId.HasValue || requestedPropertyId == resource.PropertyId);
    }
}
