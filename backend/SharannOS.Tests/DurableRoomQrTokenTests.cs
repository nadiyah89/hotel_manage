using System.Security.Cryptography;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.GuestPortal;
using Dotnetdashboard.ViewModels.GuestPortal;

namespace SharannOS.Tests;

// Pure capability and authorization rules: no host, database, files or external secrets.
public sealed class DurableRoomQrTokenTests
{
    private static string Key() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static GuestAccessTokenPayload Payload(DateTime expiry) => new()
    {
        TokenVersion = 2, Mode = GuestPortalQrModes.TentCard, Context = "Room",
        PropertyId = 11, RoomId = 7, QrKeyVersion = 3, ExpiresAtUtc = expiry
    };

    [Fact]
    public void SignedExpirySurvivesUtcMidnightAndReconstructionWithoutProcessState()
    {
        var key = Key();
        var issued = new DateTime(2026, 12, 12, 23, 59, 59, DateTimeKind.Utc);
        var expiry = issued.Date.AddDays(1825);
        var token = DurableRoomQrToken.Issue(Payload(expiry), key);
        Assert.True(DurableRoomQrToken.TryRead(token, issued.AddDays(2), out var readExpiry, out var signature));
        Assert.Equal(expiry, readExpiry);
        // Fresh payload uses only token expiry and current server-owned room facts, as after a restart.
        Assert.True(DurableRoomQrToken.Matches(Payload(readExpiry!.Value), signature, key));
        // Subsequent configuration changes cannot extend the expiry already signed into the card.
        Assert.False(DurableRoomQrToken.Matches(Payload(expiry.AddDays(1)), signature, key));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ExpiredOrExactlyExpiredTokensAreRejected(int secondsAfterExpiry)
    {
        var expiry = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
        var token = DurableRoomQrToken.Issue(Payload(expiry), Key());
        Assert.False(DurableRoomQrToken.TryRead(token, expiry.AddSeconds(secondsAfterExpiry), out _, out _));
    }

    [Fact]
    public void TamperedExpirySignatureOrSigningKeyCannotAuthorize()
    {
        var key = Key();
        var expiry = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        var token = DurableRoomQrToken.Issue(Payload(expiry), key);
        var parts = token.Split('.');
        parts[1] = expiry.AddDays(5).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(DurableRoomQrToken.TryRead(string.Join('.', parts), expiry, out var tamperedExpiry, out var signature));
        Assert.False(DurableRoomQrToken.Matches(Payload(tamperedExpiry!.Value), signature, key));
        Assert.False(DurableRoomQrToken.Matches(Payload(expiry), signature, Key()));
        var altered = (signature[0] == 'A' ? "B" : "A") + signature[1..];
        Assert.False(DurableRoomQrToken.Matches(Payload(expiry), altered, key));
    }

    [Fact]
    public void SignatureBindsRoomPropertyServiceAndRevocationVersion()
    {
        var key = Key();
        var payload = Payload(new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc));
        var signature = DurableRoomQrToken.Sign(payload, key);
        payload.RoomId++;
        Assert.False(DurableRoomQrToken.Matches(payload, signature, key));
        payload.RoomId--;
        payload.PropertyId++;
        Assert.False(DurableRoomQrToken.Matches(payload, signature, key));
        payload.PropertyId--;
        payload.Context = "Laundry";
        Assert.False(DurableRoomQrToken.Matches(payload, signature, key));
        payload.Context = "Room";
        Assert.Null(HotelGuestRoomCapabilityRules.Validate(payload, 7, 11, 1, 3));
        Assert.NotNull(HotelGuestRoomCapabilityRules.Validate(payload, 7, 11, 1, 4));
        Assert.NotNull(HotelGuestRoomCapabilityRules.Validate(payload, 7, 12, 1, 3));
        Assert.NotNull(HotelGuestRoomCapabilityRules.Validate(payload, 7, 11, 0, 3));
    }

    [Fact]
    public void LegacySignatureOnlyFormatRetainsItsExistingCanonicalSignature()
    {
        var key = Key();
        var payload = Payload(new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc));
        var signature = DurableRoomQrToken.Sign(payload, key);
        Assert.True(DurableRoomQrToken.TryRead("r2." + signature, payload.ExpiresAtUtc.AddDays(-1), out var expiry, out var readSignature));
        Assert.Null(expiry); // No issuance date exists in old cards; do not invent one.
        Assert.True(DurableRoomQrToken.Matches(payload, readSignature, key));
    }

    [Theory]
    [InlineData("r2..invalid")]
    [InlineData("r2.3155378976000000000.invalid")]
    [InlineData("r2.-1.invalid")]
    [InlineData("r2.1.invalid.extra")]
    [InlineData("r2.invalid")]
    public void MalformedCardsAreRejected(string token) =>
        Assert.False(DurableRoomQrToken.TryRead(token, DateTime.UtcNow, out _, out _));

    [Fact]
    public void DefaultKeyIsAbsentAndRuntimeSigningRejectsKnownDefaultAndWeakKeys()
    {
        Assert.Empty(new GuestPortalLinkOptions().DurableQrSigningKey);
        foreach (var key in new[] { "", "short", "SharannOS.GuestPortal.DurablePhysicalQr.v1", new string('a', 32) })
            Assert.Throws<InvalidOperationException>(() => DurableRoomQrToken.Issue(Payload(DateTime.UtcNow.AddDays(1)), key));
    }
}
