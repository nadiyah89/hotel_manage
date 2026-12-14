using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Reservations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace SharannOS.Tests;

// Lifetimes below are explicit test inputs, never production defaults.
public sealed class ConfiguredCapabilityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private static IConfigurationRoot Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Security:Documents:LifetimeSeconds:TaxInvoice"] = "60",
        ["Security:Checkout:LifetimeSeconds"] = "120",
        ["Security:Checkout:RevocationVersion"] = "7"
    }).Build();
    private static DocumentArtifact Document(Clock clock) => new()
    {
        Id = 9, PropertyId = 11, DocumentType = DocumentTypes.TaxInvoice,
        SecureToken = Guid.NewGuid().ToString("N"), GeneratedAt = clock.Now.UtcDateTime
    };
    private static ReservationPaymentIntent Intent(Clock clock) => new()
    { Id = "intent-a", InventoryHoldId = "hold-a", PropertyId = 11, CreatedAtUtc = clock.Now.UtcDateTime };

    [Fact]
    public void DocumentExpiryNonceRotationVoidAndFreshCodecAreEnforced()
    {
        var clock = new Clock(); var config = Config(); var keys = new EphemeralDataProtectionProvider();
        var codec = new HotelDocumentCapabilityCodec(keys, config, clock);
        var doc = Document(clock); var token = codec.Issue(doc);
        Assert.True(new HotelDocumentCapabilityCodec(keys, config, clock).Allows(token, doc));
        Assert.Equal(doc.Id, codec.ReadDocumentId(token));
        doc.PropertyId++;
        Assert.False(codec.Allows(token, doc));
        doc.PropertyId--;
        clock.Now += TimeSpan.FromSeconds(60);
        Assert.False(codec.Allows(token, doc));
        var renewed = codec.Reissue(doc);
        Assert.True(codec.Allows(renewed, doc));
        Assert.False(codec.Allows(token, doc));
        Assert.False(codec.Allows(doc.SecureToken, doc)); // New nonces never become raw bearer links.
        HotelDocumentCapabilityCodec.Revoke(doc);
        Assert.False(codec.Allows(renewed, doc));
        renewed = codec.Reissue(doc);
        doc.IsVoided = true;
        Assert.False(codec.Allows(renewed, doc));
        Assert.Throws<InvalidOperationException>(() => codec.Reissue(doc));
    }
    [Fact]
    public void DocumentTypesRequireExplicitExpiryAndLegacyLinksCannotRenewThemselves()
    {
        var clock = new Clock(); var config = Config();
        var codec = new HotelDocumentCapabilityCodec(new EphemeralDataProtectionProvider(), config, clock);
        var doc = Document(clock);
        Assert.True(codec.Allows(doc.SecureToken, doc));
        clock.Now += TimeSpan.FromSeconds(60);
        Assert.False(codec.Allows(doc.SecureToken, doc));
        doc.DocumentType = DocumentTypes.PaymentReceipt;
        Assert.False(codec.Allows(doc.SecureToken, doc));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(doc));
        doc.DocumentType = DocumentTypes.TaxInvoice;
        config["Security:Documents:LifetimeSeconds:TaxInvoice"] = "invalid";
        Assert.False(codec.Allows(doc.SecureToken, doc));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(doc));
    }
    [Fact]
    public void CheckoutBindsBrowserIntentHoldPropertyAndDoesNotRenewOnRetry()
    {
        var clock = new Clock(); var config = Config(); var keys = new EphemeralDataProtectionProvider();
        var codec = new HotelCheckoutCapabilityCodec(keys, config, clock);
        var intent = Intent(clock); var token = codec.Issue(intent, "browser-a");
        Assert.True(new HotelCheckoutCapabilityCodec(keys, config, clock).Allows(intent, token, "browser-a"));
        Assert.False(codec.Allows(intent, token, "browser-b"));
        Assert.False(codec.Allows(intent, token + "tamper", "browser-a"));
        intent.PropertyId++;
        Assert.False(codec.Allows(intent, token, "browser-a"));
        intent.PropertyId--;
        intent.InventoryHoldId = "other";
        Assert.False(codec.Allows(intent, token, "browser-a"));
        intent.InventoryHoldId = "hold-a";
        intent.Id = "other";
        Assert.False(codec.Allows(intent, token, "browser-a"));
        intent.Id = "intent-a";
        clock.Now += TimeSpan.FromSeconds(120);
        Assert.False(codec.Allows(intent, token, "browser-a"));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(intent, "browser-a"));
        Assert.Equal(ReservationPaymentIntent.Created, intent.Status); // Access expiry is not settlement cancellation.
    }
    [Fact]
    public void CheckoutRevocationAndMissingConfigurationFailClosedWithoutMutatingPayments()
    {
        var clock = new Clock(); var config = Config();
        var codec = new HotelCheckoutCapabilityCodec(new EphemeralDataProtectionProvider(), config, clock);
        var intent = Intent(clock); var token = codec.Issue(intent, "browser");
        config["Security:Checkout:RevokedIntentIds:intent-a"] = "true";
        Assert.False(codec.Allows(intent, token, "browser"));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(intent, "browser"));
        config["Security:Checkout:RevokedIntentIds:intent-a"] = null;
        config["Security:Checkout:RevocationVersion"] = "8";
        Assert.False(codec.Allows(intent, token, "browser"));
        config["Security:Checkout:RevocationVersion"] = null;
        Assert.False(codec.IsConfigured);
        Assert.False(codec.Allows(intent, token, "browser"));
        Assert.Throws<InvalidOperationException>(() => codec.Issue(intent, "browser"));
        config["Security:Checkout:RevocationVersion"] = "7";
        config["Security:Checkout:LifetimeSeconds"] = "0";
        Assert.False(codec.IsConfigured);
        Assert.False(codec.Allows(intent, token, "browser"));
        Assert.Equal(ReservationPaymentIntent.Created, intent.Status);
    }
}
