using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.DataProtection;

namespace SharannOS.Tests;

public class BookingCapabilityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private static DocumentArtifact Document(Clock clock) => new()
    {
        Id = 9, PropertyId = 11, EntityName = "GuestBooking", EntityId = "7",
        DocumentType = DocumentTypes.BookingConfirmation, SecureToken = Guid.NewGuid().ToString("N"),
        GeneratedAt = clock.Now.UtcDateTime
    };

    [Fact]
    public void CapabilityIsProtectedBookingSpecificAndBoundToPersistedDocument()
    {
        var clock = new Clock();
        var provider = new EphemeralDataProtectionProvider();
        var codec = new HotelBookingCapabilityCodec(provider, clock);
        var doc = Document(clock);
        var token = codec.Issue(doc);
        Assert.DoesNotContain(doc.SecureToken, token);
        Assert.True(codec.Allows(token, doc, 7));
        Assert.False(codec.Allows(token, doc, 8));
        Assert.Null(codec.ForGuestDocument(doc.SecureToken, doc, 8));
        Assert.Equal(9, codec.ReadDocumentId(token));
        Assert.False(new HotelBookingCapabilityCodec(new EphemeralDataProtectionProvider(), clock).Allows(token, doc, 7));
        // A separate codec with the same key provider and the same persisted row works; no grant lives in memory.
        Assert.True(new HotelBookingCapabilityCodec(provider, clock).Allows(token, doc, 7));
        doc.PropertyId++;
        Assert.False(codec.Allows(token, doc, 7));
        doc.PropertyId--;
        doc.Id++;
        Assert.False(codec.Allows(token, doc, 7));
        Assert.False(codec.Allows(token + "tamper", doc, 7));
    }

    [Fact]
    public void ExpiryCannotBeExtendedByOpeningTheConfirmationOrDocument()
    {
        var clock = new Clock();
        var codec = new HotelBookingCapabilityCodec(new EphemeralDataProtectionProvider(), clock);
        var doc = Document(clock);
        var token = codec.Issue(doc);
        clock.Now += TimeSpan.FromHours(23);
        Assert.Equal(token, codec.ForGuestDocument(token, doc, 7));
        clock.Now += TimeSpan.FromHours(1);
        Assert.False(codec.Allows(token, doc, 7));
        Assert.Null(codec.ForGuestDocument(token, doc, 7));
    }

    [Fact]
    public void RotatingPersistedNonceOrVoidingDocumentRevokesOutstandingTokens()
    {
        var clock = new Clock();
        var codec = new HotelBookingCapabilityCodec(new EphemeralDataProtectionProvider(), clock);
        var doc = Document(clock);
        var original = codec.Issue(doc);
        doc.SecureToken = HotelBookingCapabilityCodec.NewNonce();
        Assert.Equal(64, doc.SecureToken.Length);
        Assert.False(codec.Allows(original, doc, 7));
        var reissued = codec.Issue(doc);
        Assert.True(codec.Allows(reissued, doc, 7));
        doc.IsVoided = true;
        Assert.False(codec.Allows(reissued, doc, 7));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(doc));
    }

    [Fact]
    public void LegacyLinkTransitionIsBoundedAndDoesNotResetExpiry()
    {
        var clock = new Clock();
        var codec = new HotelBookingCapabilityCodec(new EphemeralDataProtectionProvider(), clock);
        var doc = Document(clock);
        var legacy = doc.SecureToken;
        clock.Now += TimeSpan.FromHours(23);
        Assert.True(codec.AllowsLegacy(legacy, doc));
        var upgraded = codec.ForGuestDocument(legacy, doc, 7);
        Assert.NotNull(upgraded);
        Assert.True(codec.Allows(upgraded, doc, 7));
        clock.Now += TimeSpan.FromHours(1);
        Assert.False(codec.AllowsLegacy(legacy, doc));
        Assert.False(codec.Allows(upgraded, doc, 7));
        Assert.False(codec.AllowsLegacy("7", doc));
        Assert.False(codec.AllowsLegacy(Guid.NewGuid().ToString("N"), doc));
    }

    [Fact]
    public void NonBookingAndUnpersistedArtifactsCannotBecomeBookingCapabilities()
    {
        var clock = new Clock();
        var codec = new HotelBookingCapabilityCodec(new EphemeralDataProtectionProvider(), clock);
        var doc = Document(clock);
        doc.DocumentType = DocumentTypes.TaxInvoice;
        Assert.Throws<InvalidOperationException>(() => codec.Issue(doc));
        doc.DocumentType = DocumentTypes.BookingConfirmation;
        doc.Id = 0;
        Assert.Throws<InvalidOperationException>(() => codec.Issue(doc));
    }

    [Theory]
    [InlineData(4, 11, 1, 2, true)]
    [InlineData(4, 21, 1, 2, false)]
    [InlineData(5, 11, 1, 2, false)]
    [InlineData(4, 11, 0, 2, false)]
    [InlineData(4, 11, 1, 3, false)]
    public void CurrentServerRoomAndKeyMustMatchGuestCapability(int room, int property, int status, int key, bool allowed)
    {
        var payload = new GuestAccessTokenPayload { RoomId = 4, PropertyId = 11, QrKeyVersion = 2 };
        Assert.Equal(allowed, HotelGuestRoomCapabilityRules.Validate(payload, room, property, status, key) == null);
    }
}
