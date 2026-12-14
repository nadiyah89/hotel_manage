using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.DataProtection;

namespace Dotnetdashboard.Application.Authorization;

/// <summary>The document's current persisted nonce/void state is mandatory on every read. No memory grants.</summary>
public sealed class HotelBookingCapabilityCodec(IDataProtectionProvider protection, TimeProvider? clock = null)
{
    // Access-token lifetime, not a booking/cancellation business rule. Reissue requires scoped staff authorization.
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private readonly IDataProtector protector = protection.CreateProtector("SharannOS.BookingConfirmation.Capability.v1");
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record Payload(int DocumentId, int BookingId, int PropertyId, string Nonce, DateTimeOffset ExpiresAt);

    public string Issue(DocumentArtifact document)
        => IssueUntil(document, time.GetUtcNow().Add(Lifetime));

    private string IssueUntil(DocumentArtifact document, DateTimeOffset expiresAt)
    {
        if (!IsBookingDocument(document, out var bookingId)) throw new InvalidOperationException("A live booking confirmation document is required.");
        return protector.Protect(JsonSerializer.Serialize(new Payload(document.Id, bookingId, document.PropertyId,
            document.SecureToken, expiresAt)));
    }

    public string? ForGuestDocument(string? capability, DocumentArtifact document, int bookingId)
    {
        if (!IsBookingDocument(document, out var actualBooking) || actualBooking != bookingId) return null;
        if (Allows(capability, document, bookingId)) return capability; // Never extend a guest's lifetime by viewing.
        if (!AllowsLegacy(capability, document)) return null;
        return IssueUntil(document, new DateTimeOffset(DateTime.SpecifyKind(document.GeneratedAt, DateTimeKind.Utc)).Add(Lifetime));
    }

    public bool Allows(string? capability, DocumentArtifact document, int bookingId)
    {
        if (string.IsNullOrWhiteSpace(capability) || capability.Length > 4096 ||
            !IsBookingDocument(document, out var actualBooking) || actualBooking != bookingId) return false;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(protector.Unprotect(capability));
            return payload != null && payload.DocumentId == document.Id && payload.BookingId == bookingId &&
                payload.PropertyId == document.PropertyId && payload.ExpiresAt > time.GetUtcNow() &&
                payload.ExpiresAt <= time.GetUtcNow().Add(Lifetime) && Same(payload.Nonce, document.SecureToken);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException) { return false; }
    }

    public bool AllowsLegacy(string? token, DocumentArtifact document)
    {
        // Bounded transition for already-issued links only. Older bookings require staff reissue;
        // a numeric booking ID, guest phone/email or a legacy role is never proof of ownership.
        if (!IsBookingDocument(document, out _) || !Guid.TryParseExact(token, "N", out _)) return false;
        var generated = new DateTimeOffset(DateTime.SpecifyKind(document.GeneratedAt, DateTimeKind.Utc));
        return generated <= time.GetUtcNow() && generated.Add(Lifetime) > time.GetUtcNow() && Same(token!, document.SecureToken);
    }

    public bool IsBookingDocument(DocumentArtifact document, out int bookingId)
    {
        bookingId = 0;
        return !document.IsVoided && document.Id > 0 && document.PropertyId > 0 &&
            document.DocumentType == DocumentTypes.BookingConfirmation && document.EntityName == nameof(GuestBooking) &&
            int.TryParse(document.EntityId, NumberStyles.None, CultureInfo.InvariantCulture, out bookingId) && bookingId > 0 &&
            !string.IsNullOrWhiteSpace(document.SecureToken);
    }

    // This opaque encrypted envelope is only a lookup hint; the persisted document and its parent booking must be rechecked.
    public int? ReadDocumentId(string? capability)
    {
        if (string.IsNullOrWhiteSpace(capability) || capability.Length > 4096) return null;
        try { return JsonSerializer.Deserialize<Payload>(protector.Unprotect(capability))?.DocumentId; }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException) { return null; }
    }

    public static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static bool Same(string left, string right) => CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
}
