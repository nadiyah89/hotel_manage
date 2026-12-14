using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.WebUtilities;

namespace Dotnetdashboard.Application.GuestPortal;

/// <summary>Opaque room capability. The expiry is carried by, and authenticated with, the token.</summary>
public static class DurableRoomQrToken
{
    public const string Prefix = "r2";

    public static string Issue(GuestAccessTokenPayload payload, string key)
    {
        if (payload.ExpiresAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Room QR expiry must be UTC.", nameof(payload));
        return $"{Prefix}.{payload.ExpiresAtUtc.Ticks.ToString(CultureInfo.InvariantCulture)}.{Sign(payload, key)}";
    }

    public static bool TryRead(string token, DateTime utcNow, out DateTime? expiry, out string signature)
    {
        expiry = null;
        signature = string.Empty;
        if (token.Length > 256) return false;
        var parts = token.Split('.');
        if (parts.Length is not (2 or 3) || parts[0] != Prefix) return false;
        if (parts.Length == 3)
        {
            if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ||
                ticks <= DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) return false;
            expiry = new DateTime(ticks, DateTimeKind.Utc);
            if (expiry <= utcNow) return false;
        }
        signature = parts[^1];
        try { return WebEncoders.Base64UrlDecode(signature).Length == 32; }
        catch (FormatException) { return false; }
    }

    public static string Sign(GuestAccessTokenPayload payload, string key)
    {
        if (!GuestPortalLinkOptions.IsSigningKeyValid(key))
            throw new InvalidOperationException("Secure room QR signing configuration is required.");
        // Preserve the canonical form for old two-part tokens; only new tokens carry their expiry.
        var canonical = string.Join("|", payload.TokenVersion, payload.Mode, payload.Context,
            payload.PropertyId, payload.RoomId, payload.QrKeyVersion,
            payload.ExpiresAtUtc.ToUniversalTime().ToString("O"));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return WebEncoders.Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
    }

    public static bool Matches(GuestAccessTokenPayload payload, string signature, string key) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(signature), Encoding.UTF8.GetBytes(Sign(payload, key)));
}
