namespace Dotnetdashboard.Application.Automation.Email;

public class EmailAttachment
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/pdf";
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

public class EmailSendRequest
{
    public string To { get; set; } = string.Empty;
    public string? ToName { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public string? PlainTextBody { get; set; }
    public string? ReplyTo { get; set; }
    public List<EmailAttachment> Attachments { get; set; } = new();
    public int PropertyId { get; set; } = 1;
}

public class EmailDeliveryResult
{
    public bool Success { get; set; }
    public string? MessageId { get; set; }
    public string? ProviderResponse { get; set; }
    public string? ErrorMessage { get; set; }
    public bool IsTransientError { get; set; }
    public int DurationMs { get; set; }

    public static EmailDeliveryResult Succeeded(string? messageId = null, string? response = null, int durationMs = 0) =>
        new() { Success = true, MessageId = messageId, ProviderResponse = response, DurationMs = durationMs };

    public static EmailDeliveryResult Failed(string error, bool isTransient = true, string? response = null, int durationMs = 0) =>
        new() { Success = false, ErrorMessage = error, IsTransientError = isTransient, ProviderResponse = response, DurationMs = durationMs };

    public static EmailDeliveryResult Unconfigured(string reason = "Email provider not configured") =>
        new() { Success = false, ErrorMessage = reason, IsTransientError = false, ProviderResponse = "EMAIL: UNCONFIGURED" };
}
