using System.Net;

namespace Dotnetdashboard.Application.Configuration;

public static class PropertyWebsiteUrlValidator
{
    private static readonly string[] BlockedHostSuffixes =
    {
        ".local",
        ".localhost",
        ".internal",
        ".lan",
        ".home",
        ".corp",
        ".test",
        ".invalid"
    };

    public static bool TryNormalize(string? input, out string normalizedUrl, out string? error)
    {
        normalizedUrl = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        var candidate = input.Trim();
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            error = "Enter a complete HTTPS website URL, for example https://www.examplehotel.com.";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "Only secure HTTPS website URLs are allowed.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(uri.UserInfo))
        {
            error = "Website URLs must not contain usernames, passwords, tokens, or credentials.";
            return false;
        }

        if (!IsPublicHost(uri.Host))
        {
            error = "Website URL must point to a public external domain, not localhost or an internal network address.";
            return false;
        }

        var builder = new UriBuilder(uri)
        {
            Fragment = string.Empty
        };

        normalizedUrl = builder.Uri.ToString();
        return true;
    }

    public static bool IsSafe(string? input)
    {
        return !string.IsNullOrWhiteSpace(input) && TryNormalize(input, out _, out _);
    }

    private static bool IsPublicHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var normalizedHost = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalizedHost is "localhost" or "127.0.0.1" or "::1")
        {
            return false;
        }

        if (!normalizedHost.Contains('.') && !IPAddress.TryParse(normalizedHost, out _))
        {
            return false;
        }

        if (BlockedHostSuffixes.Any(suffix => normalizedHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return !IPAddress.TryParse(normalizedHost, out var address) || IsPublicAddress(address);
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                10 => false,
                127 => false,
                169 when bytes[1] == 254 => false,
                172 when bytes[1] >= 16 && bytes[1] <= 31 => false,
                192 when bytes[1] == 168 => false,
                _ => true
            };
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast);
        }

        return false;
    }
}
