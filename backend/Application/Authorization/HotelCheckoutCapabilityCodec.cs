using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dotnetdashboard.Domain.Reservations;
using Microsoft.AspNetCore.DataProtection;

namespace Dotnetdashboard.Application.Authorization;

// Browser access only. Never consulted by capture settlement/webhooks.
public sealed class HotelCheckoutCapabilityCodec(IDataProtectionProvider protection, IConfiguration configuration, TimeProvider? clock = null)
{
    public const string SessionCookie = "SharannOS.Checkout.Session";
    public static string AccessCookie(string id) => "SharannOS.Checkout." + id;
    private readonly IDataProtector protector = protection.CreateProtector("SharannOS.Checkout.Capability.v1");
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record Payload(string Id, string Hold, int Property, string SessionHash, int Version, DateTimeOffset Created, DateTimeOffset Expires);
    private bool Settings(out TimeSpan lifetime, out int version)
    {
        lifetime = default;
        var valid = int.TryParse(configuration["Security:Checkout:LifetimeSeconds"], out var seconds) && seconds > 0;
        var versionValid = int.TryParse(configuration["Security:Checkout:RevocationVersion"], out version) && version > 0;
        if (valid) lifetime = TimeSpan.FromSeconds(seconds);
        return valid && versionValid;
    }
    public bool IsConfigured => Settings(out _, out _);
    private bool Revoked(string id) => !string.IsNullOrEmpty(configuration[$"Security:Checkout:RevokedIntentIds:{id}"]) &&
        !string.Equals(configuration[$"Security:Checkout:RevokedIntentIds:{id}"], "false", StringComparison.OrdinalIgnoreCase);
    public string Issue(ReservationPaymentIntent intent, string session)
    {
        if (!Settings(out var lifetime, out var version) || Revoked(intent.Id) || string.IsNullOrWhiteSpace(session) ||
            intent.PropertyId <= 0 || string.IsNullOrWhiteSpace(intent.Id) || string.IsNullOrWhiteSpace(intent.InventoryHoldId))
            throw new InvalidOperationException("Checkout access is unavailable or its lifecycle is not configured.");
        var created = new DateTimeOffset(DateTime.SpecifyKind(intent.CreatedAtUtc, DateTimeKind.Utc));
        var expires = created.Add(lifetime);
        if (created > time.GetUtcNow() || expires <= time.GetUtcNow()) throw new InvalidOperationException("Checkout access has expired.");
        return protector.Protect(JsonSerializer.Serialize(new Payload(intent.Id, intent.InventoryHoldId, intent.PropertyId,
            Hash(session), version, created, expires)));
    }
    public bool Allows(ReservationPaymentIntent intent, string? token, string? session)
    {
        if (!Settings(out var lifetime, out var version) || Revoked(intent.Id) || string.IsNullOrWhiteSpace(session) ||
            string.IsNullOrWhiteSpace(token) || token.Length > 4096) return false;
        try
        {
            var p = JsonSerializer.Deserialize<Payload>(protector.Unprotect(token));
            var created = new DateTimeOffset(DateTime.SpecifyKind(intent.CreatedAtUtc, DateTimeKind.Utc));
            return p != null && p.Id == intent.Id && p.Hold == intent.InventoryHoldId && p.Property == intent.PropertyId &&
                p.Version == version && p.Created == created && p.Created <= time.GetUtcNow() &&
                p.Expires > time.GetUtcNow() && p.Expires > p.Created && p.Expires - p.Created <= lifetime &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(p.SessionHash), Encoding.UTF8.GetBytes(Hash(session)));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException) { return false; }
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
