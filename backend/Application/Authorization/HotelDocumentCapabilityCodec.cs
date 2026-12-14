using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dotnetdashboard.Domain.Automation;
using Microsoft.AspNetCore.DataProtection;

namespace Dotnetdashboard.Application.Authorization;

public sealed class HotelDocumentCapabilityCodec(IDataProtectionProvider protection, IConfiguration configuration, TimeProvider? clock = null)
{
    private readonly IDataProtector protector = protection.CreateProtector("SharannOS.Document.Capability.v1");
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record Payload(int Id, int Property, string Type, string Nonce, DateTimeOffset Issued, DateTimeOffset Expires);

    public bool IsConfigured(string type) => Lifetime(type).HasValue;
    private TimeSpan? Lifetime(string type) =>
        int.TryParse(configuration[$"Security:Documents:LifetimeSeconds:{type}"], out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds) : null;
    private static bool Live(DocumentArtifact d) => d.Id > 0 && d.PropertyId > 0 && !d.IsVoided &&
        d.DocumentType != DocumentTypes.BookingConfirmation && !string.IsNullOrWhiteSpace(d.SecureToken);
    public string Issue(DocumentArtifact document)
    {
        var lifetime = Lifetime(document.DocumentType);
        if (!Live(document) || lifetime == null) throw new InvalidOperationException("Document capability expiry is not configured or the document is unavailable.");
        var now = time.GetUtcNow();
        return protector.Protect(JsonSerializer.Serialize(new Payload(document.Id, document.PropertyId, document.DocumentType,
            document.SecureToken, now, now.Add(lifetime.Value))));
    }
    public int? ReadDocumentId(string token) => Read(token)?.Id;
    private Payload? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096) return null;
        try { return JsonSerializer.Deserialize<Payload>(protector.Unprotect(token)); }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException) { return null; }
    }
    public bool Allows(string? token, DocumentArtifact document)
    {
        var lifetime = Lifetime(document.DocumentType);
        if (!Live(document) || lifetime == null) return false;
        var now = time.GetUtcNow();
        var payload = Read(token);
        if (payload != null)
            return payload.Id == document.Id && payload.Property == document.PropertyId && payload.Type == document.DocumentType &&
                payload.Issued <= now && payload.Expires > now && payload.Expires > payload.Issued &&
                payload.Expires - payload.Issued <= lifetime.Value && Same(payload.Nonce, document.SecureToken);
        // Existing random links retain only their configured original lifetime; opening never extends it.
        var generated = new DateTimeOffset(DateTime.SpecifyKind(document.GeneratedAt, DateTimeKind.Utc));
        return Guid.TryParseExact(token, "N", out _) && generated <= now && now - generated < lifetime.Value &&
            Same(token!, document.SecureToken);
    }
    public string Reissue(DocumentArtifact document)
    {
        if (!Live(document) || !IsConfigured(document.DocumentType))
            throw new InvalidOperationException("Document capability expiry is not configured or the document is unavailable.");
        document.SecureToken = HotelBookingCapabilityCodec.NewNonce();
        return Issue(document);
    }
    public static void Revoke(DocumentArtifact document) => document.SecureToken = HotelBookingCapabilityCodec.NewNonce();
    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
