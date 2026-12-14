using System.Security.Cryptography;
using System.Text;
using Dotnetdashboard.Models;
using Dotnetdashboard.Repository.Service;
using Microsoft.Extensions.Options;

namespace SharannOS.Tests;

// Signature verification only; no HTTP requests, database, host or provider account.
public sealed class CashfreeWebhookSignatureTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<string> Keys { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Keys.Add(request.Headers.GetValues("x-idempotency-key").Single());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }

    [Fact]
    public async Task RepeatedCheckoutCallsUseStableProviderIdempotencyWithoutRealHttp()
    {
        var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var service = new CashfreePaymentService(http, Options.Create(new CashfreeOptions
        { Enabled = true, ClientId = "offline-test", ClientSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) }));
        foreach (var order in new[] { "same-order", "same-order", "different-order" })
            Assert.Null(await service.CreateReservationOrderAsync(order, 100m, "Test", "9999999999", string.Empty, "https://example.test/return", "https://example.test/notify"));
        Assert.Equal(handler.Keys[0], handler.Keys[1]);
        Assert.NotEqual(handler.Keys[0], handler.Keys[2]);
    }

    private static string Signature(string secret, string timestamp, string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + body)));
    }

    [Fact]
    public void SignatureAuthenticatesBothTimestampAndUnmodifiedBody()
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var http = new HttpClient();
        var service = new CashfreePaymentService(http, Options.Create(new CashfreeOptions
        { Enabled = true, ClientId = "offline-test", ClientSecret = secret }));
        const string timestamp = "1797033600000";
        const string body = "{\"order_id\":\"offline-order\"}";
        var signature = Signature(secret, timestamp, body);
        Assert.True(service.VerifyWebhookSignature(signature, body, timestamp));
        Assert.False(service.VerifyWebhookSignature(signature, body, timestamp + "1"));
        Assert.False(service.VerifyWebhookSignature(signature, body + " ", timestamp));
        Assert.False(service.VerifyWebhookSignature("invalid-base64", body, timestamp));
        Assert.False(service.VerifyWebhookSignature(signature, body, null));
        Assert.False(service.VerifyWebhookSignature(Signature("different-test-secret", timestamp, body), body, timestamp));
    }

    [Fact]
    public void MissingConfigurationRejectsEvenCryptographicallyValidMessages()
    {
        using var http = new HttpClient();
        var service = new CashfreePaymentService(http, Options.Create(new CashfreeOptions()));
        Assert.False(service.VerifyWebhookSignature(Signature("test-only", "1", "{}"), "{}", "1"));
    }
}
