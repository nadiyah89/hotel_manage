using Dotnetdashboard.Domain.Automation;

namespace Dotnetdashboard.Application.Automation.Outbox;

public class OutboxMetrics
{
    public int AutomationsToday { get; set; }
    public int SentToday { get; set; }
    public int FailedCount { get; set; }
    public int PendingCount { get; set; }
    public int RetryingCount { get; set; }
    public bool EmailConfigured { get; set; }
    public string EmailProvider { get; set; } = "Sandbox";
    public bool WhatsAppConfigured { get; set; }
    public string WhatsAppProvider { get; set; } = "Not Configured";
}

public interface IAutomationOutboxService
{
    Task<bool> DeliverMessageAsync(int messageId, CancellationToken cancellationToken = default);
    Task<int> ProcessPendingQueueAsync(int batchSize = 20, CancellationToken cancellationToken = default);
    Task<int> RecoverStalledMessagesAsync(int batchSize = 20, CancellationToken cancellationToken = default);
    Task<bool> ResendMessageAsync(int messageId, string actor = "Staff", CancellationToken cancellationToken = default, int? authorizedPropertyId = null);
    Task<OutboxMetrics> GetMetricsAsync(int? propertyId = null);
}
