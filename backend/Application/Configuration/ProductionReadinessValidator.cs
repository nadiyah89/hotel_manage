using Dotnetdashboard.Application.GuestPortal;

namespace Dotnetdashboard.Application.Configuration;

public static class ProductionReadinessValidator
{
    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsProduction())
        {
            return;
        }

        var errors = new List<string>();

        if (!GuestPortalLinkOptions.IsSigningKeyValid(configuration["GuestPortal:DurableQrSigningKey"]))
        {
            errors.Add("Production requires a securely provisioned external GuestPortal:DurableQrSigningKey (at least 32 UTF-8 bytes; legacy default prohibited).");
        }

        var provider = configuration["Database:Provider"];
        if (!provider?.Equals("SqlServer", StringComparison.OrdinalIgnoreCase) == true)
        {
            errors.Add("Production requires Database:Provider=SqlServer.");
        }

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
        {
            errors.Add("Production requires ConnectionStrings:DefaultConnection.");
        }

        var publicBaseUrl = configuration[$"{GuestPortalLinkOptions.SectionName}:PublicBaseUrl"];
        if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var publicUri) ||
            !publicUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            IsLocalOrLanHost(publicUri.Host))
        {
            errors.Add("Production requires GuestPortal:PublicBaseUrl to be an HTTPS public domain.");
        }

        if (configuration.GetValue<bool>($"{GuestPortalLinkOptions.SectionName}:AllowDevelopmentLanFallback"))
        {
            errors.Add("Production must not enable GuestPortal:AllowDevelopmentLanFallback.");
        }

        if (string.IsNullOrWhiteSpace(configuration["DataProtection:KeyRingPath"]))
        {
            errors.Add("Production requires DataProtection:KeyRingPath pointing to durable non-deployment storage.");
        }

        if (configuration.GetValue<bool>("AdminSeed:ResetPasswordOnStartup"))
        {
            errors.Add("Production must not enable AdminSeed:ResetPasswordOnStartup.");
        }

        var cashfreeEnabled = configuration.GetValue<bool>("Payments:Cashfree:Enabled");
        if (cashfreeEnabled)
        {
            if (string.IsNullOrWhiteSpace(configuration["Payments:Cashfree:ClientId"]) ||
                string.IsNullOrWhiteSpace(configuration["Payments:Cashfree:ClientSecret"]))
            {
                errors.Add("Enabled Cashfree payments require externalized ClientId and ClientSecret.");
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException("[SharannOS] Production configuration is not deployment-safe: " + string.Join(" ", errors));
        }
    }

    private static bool IsLocalOrLanHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("::1", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return host.StartsWith("10.", StringComparison.Ordinal) ||
               host.StartsWith("192.168.", StringComparison.Ordinal) ||
               host.StartsWith("172.16.", StringComparison.Ordinal) ||
               host.StartsWith("172.17.", StringComparison.Ordinal) ||
               host.StartsWith("172.18.", StringComparison.Ordinal) ||
               host.StartsWith("172.19.", StringComparison.Ordinal) ||
               host.StartsWith("172.20.", StringComparison.Ordinal) ||
               host.StartsWith("172.21.", StringComparison.Ordinal) ||
               host.StartsWith("172.22.", StringComparison.Ordinal) ||
               host.StartsWith("172.23.", StringComparison.Ordinal) ||
               host.StartsWith("172.24.", StringComparison.Ordinal) ||
               host.StartsWith("172.25.", StringComparison.Ordinal) ||
               host.StartsWith("172.26.", StringComparison.Ordinal) ||
               host.StartsWith("172.27.", StringComparison.Ordinal) ||
               host.StartsWith("172.28.", StringComparison.Ordinal) ||
               host.StartsWith("172.29.", StringComparison.Ordinal) ||
               host.StartsWith("172.30.", StringComparison.Ordinal) ||
               host.StartsWith("172.31.", StringComparison.Ordinal);
    }
}
