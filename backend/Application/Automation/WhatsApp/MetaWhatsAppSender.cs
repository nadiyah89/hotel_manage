using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.WhatsApp;

public class MetaWhatsAppSender : IWhatsAppSender
{
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<MetaWhatsAppSender> _logger;

    public MetaWhatsAppSender(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<MetaWhatsAppSender> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public string ProviderName => "Meta WhatsApp Cloud API";

    public bool IsConfigured
    {
        get
        {
            var phoneId = _configuration["Automation:WhatsApp:PhoneNumberId"];
            var token = _configuration["Automation:WhatsApp:AccessToken"];
            return !string.IsNullOrWhiteSpace(phoneId) && !string.IsNullOrWhiteSpace(token);
        }
    }

    public async Task<WhatsAppDeliveryResult> SendMessageAsync(WhatsAppMessageRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();

        if (string.IsNullOrWhiteSpace(request.RecipientPhone))
        {
            return WhatsAppDeliveryResult.Failed("Recipient phone number is required.", isTransient: false);
        }

        var enabled = _configuration.GetValue<bool>("Automation:WhatsApp:Enabled");
        var provider = _configuration["Automation:WhatsApp:Provider"] ?? "None";

        // If provider is None or credentials absent, return explicit unconfigured result per specification
        if (!IsConfigured && !provider.Equals("Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            sw.Stop();
            _logger.LogInformation("[SharannOS WhatsApp] WhatsApp not configured; outbound message skipped for {Phone}.", request.RecipientPhone);
            return WhatsAppDeliveryResult.Unconfigured("WHATSAPP NOT CONFIGURED");
        }

        // Safe Sandbox execution if explicitly enabled as Sandbox
        if (provider.Equals("Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            sw.Stop();
            _logger.LogInformation("[SharannOS WhatsApp Sandbox] Simulated send to {Phone} | Text: '{Text}'",
                request.RecipientPhone, request.MessageText);
            return WhatsAppDeliveryResult.Succeeded(
                messageId: $"WA-SANDBOX-{Guid.NewGuid():N}",
                response: "WHATSAPP: SANDBOX/TEST (Simulated delivery, no external API invoked)",
                durationMs: (int)sw.ElapsedMilliseconds);
        }

        if (!enabled)
        {
            sw.Stop();
            return WhatsAppDeliveryResult.Unconfigured("WHATSAPP NOT CONFIGURED (Disabled in configuration)");
        }

        try
        {
            var phoneNumberId = _configuration["Automation:WhatsApp:PhoneNumberId"]!;
            var accessToken = _configuration["Automation:WhatsApp:AccessToken"]!;
            var client = _httpClientFactory.CreateClient("WhatsAppClient");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            // Sanitize phone number (strip whitespace, hyphens, plus)
            var cleanPhone = new string(request.RecipientPhone.Where(char.IsDigit).ToArray());

            object payload;
            if (!string.IsNullOrWhiteSpace(request.TemplateName))
            {
                payload = new
                {
                    messaging_product = "whatsapp",
                    to = cleanPhone,
                    type = "template",
                    template = new
                    {
                        name = request.TemplateName,
                        language = new { code = "en" },
                        components = new[]
                        {
                            new
                            {
                                type = "body",
                                parameters = request.TemplateParameters.Select(p => new { type = "text", text = p.Value }).ToArray()
                            }
                        }
                    }
                };
            }
            else
            {
                payload = new
                {
                    messaging_product = "whatsapp",
                    recipient_type = "individual",
                    to = cleanPhone,
                    type = "text",
                    text = new { preview_url = false, body = request.MessageText }
                };
            }

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var url = $"https://graph.facebook.com/v20.0/{phoneNumberId}/messages";
            var response = await client.PostAsync(url, content, cancellationToken);
            sw.Stop();

            var respText = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return WhatsAppDeliveryResult.Succeeded(
                    messageId: $"WA-{Guid.NewGuid():N}",
                    response: respText,
                    durationMs: (int)sw.ElapsedMilliseconds);
            }

            return WhatsAppDeliveryResult.Failed(
                error: $"Meta WhatsApp API error: {(int)response.StatusCode} {response.ReasonPhrase}",
                isTransient: (int)response.StatusCode >= 500,
                response: respText,
                durationMs: (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogError(ex, "[SharannOS WhatsApp] Failed to send message to {Phone}.", request.RecipientPhone);
            return WhatsAppDeliveryResult.Failed(
                error: ex.Message,
                isTransient: true,
                durationMs: (int)sw.ElapsedMilliseconds);
        }
    }
}
