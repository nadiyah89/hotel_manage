namespace Dotnetdashboard.Application.Automation.WhatsApp;

public class WhatsAppMessageRequest
{
    public string RecipientPhone { get; set; } = string.Empty;
    public string? RecipientName { get; set; }
    public string MessageText { get; set; } = string.Empty;
    public string? TemplateName { get; set; }
    public Dictionary<string, string> TemplateParameters { get; set; } = new();
    public string? MediaUrl { get; set; }
    public string? DocumentFileName { get; set; }
    public int PropertyId { get; set; } = 1;
}

public class WhatsAppDeliveryResult
{
    public bool Success { get; set; }
    public string? MessageId { get; set; }
    public string? ProviderResponse { get; set; }
    public string? ErrorMessage { get; set; }
    public bool IsTransientError { get; set; }
    public int DurationMs { get; set; }

    public static WhatsAppDeliveryResult Succeeded(string? messageId = null, string? response = null, int durationMs = 0) =>
        new() { Success = true, MessageId = messageId, ProviderResponse = response, DurationMs = durationMs };

    public static WhatsAppDeliveryResult Failed(string error, bool isTransient = true, string? response = null, int durationMs = 0) =>
        new() { Success = false, ErrorMessage = error, IsTransientError = isTransient, ProviderResponse = response, DurationMs = durationMs };

    public static WhatsAppDeliveryResult Unconfigured(string reason = "WHATSAPP NOT CONFIGURED") =>
        new() { Success = false, ErrorMessage = reason, IsTransientError = false, ProviderResponse = "WHATSAPP NOT CONFIGURED" };
}
