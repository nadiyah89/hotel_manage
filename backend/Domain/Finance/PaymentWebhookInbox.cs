namespace Dotnetdashboard.Domain.Finance;

public sealed class PaymentWebhookInbox
{
    public string Id { get; set; } = string.Empty;
    public string Provider { get; set; } = "Cashfree";
    public string OrderId { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public string RawBody { get; set; } = string.Empty;
    public string WebhookTimestamp { get; set; } = string.Empty;
    public string ProcessingStatus { get; set; } = "Received";
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
}
