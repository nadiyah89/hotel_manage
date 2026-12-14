using System.Diagnostics;
using Dotnetdashboard.Application.Automation.Email;
using Dotnetdashboard.Application.Automation.WhatsApp;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.Outbox;

public class AutomationOutboxService : IAutomationOutboxService
{
    private readonly ApplicationDbContext _db;
    private readonly IHotelEmailSender _emailSender;
    private readonly IWhatsAppSender _whatsAppSender;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AutomationOutboxService> _logger;

    public AutomationOutboxService(
        ApplicationDbContext db,
        IHotelEmailSender emailSender,
        IWhatsAppSender whatsAppSender,
        IConfiguration configuration,
        ILogger<AutomationOutboxService> logger)
    {
        _db = db;
        _emailSender = emailSender;
        _whatsAppSender = whatsAppSender;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<bool> DeliverMessageAsync(int messageId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var leaseUntil = now.AddMinutes(30);
        var claimed = await _db.CommunicationMessages
            .Where(m => m.Id == messageId &&
                (m.Status == DeliveryStatus.Queued ||
                 (m.Status == DeliveryStatus.Retrying && m.NextAttemptAt <= now)))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.Status, DeliveryStatus.Processing)
                .SetProperty(m => m.NextAttemptAt, leaseUntil), cancellationToken);
        if (claimed == 0)
        {
            var status = await _db.CommunicationMessages.AsNoTracking()
                .Where(m => m.Id == messageId).Select(m => m.Status)
                .FirstOrDefaultAsync(cancellationToken);
            return status is DeliveryStatus.Sent or DeliveryStatus.Cancelled;
        }

        var msg = await _db.CommunicationMessages
            .Include(m => m.DocumentArtifact)
            .Include(m => m.Execution)
            .FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);

        if (msg == null) return false;
        // ExecuteUpdate bypasses tracked entities, including a newly queued message in this DbContext.
        msg.Status = DeliveryStatus.Processing;
        msg.NextAttemptAt = leaseUntil;
        await _db.SaveChangesAsync(cancellationToken);

        var sw = Stopwatch.StartNew();
        bool success = false;
        string? providerResponse = null;
        string? errorMessage = null;
        bool isTransient = true;

        try
        {
            if (msg.Channel.Equals(AutomationChannels.Email, StringComparison.OrdinalIgnoreCase))
            {
                var attachments = new List<EmailAttachment>();
                if (msg.DocumentArtifact != null && msg.DocumentArtifact.BinaryData != null)
                {
                    attachments.Add(new EmailAttachment
                    {
                        FileName = msg.DocumentArtifact.FileName,
                        ContentType = msg.DocumentArtifact.ContentType,
                        Data = msg.DocumentArtifact.BinaryData
                    });
                }

                var emailReq = new EmailSendRequest
                {
                    To = msg.Recipient,
                    ToName = msg.RecipientName,
                    Subject = msg.Subject,
                    HtmlBody = msg.Body,
                    Attachments = attachments,
                    PropertyId = msg.PropertyId
                };

                var res = await _emailSender.SendEmailAsync(emailReq, cancellationToken);
                success = res.Success;
                msg.ProviderMessageId = res.MessageId;
                providerResponse = res.ProviderResponse;
                errorMessage = res.ErrorMessage;
                isTransient = res.IsTransientError;
            }
            else if (msg.Channel.Equals(AutomationChannels.WhatsApp, StringComparison.OrdinalIgnoreCase))
            {
                var waReq = new WhatsAppMessageRequest
                {
                    RecipientPhone = msg.Recipient,
                    RecipientName = msg.RecipientName,
                    MessageText = msg.Body,
                    PropertyId = msg.PropertyId
                };

                if (msg.DocumentArtifact != null)
                {
                    waReq.DocumentFileName = msg.DocumentArtifact.FileName;
                }

                var res = await _whatsAppSender.SendMessageAsync(waReq, cancellationToken);
                success = res.Success;
                msg.ProviderMessageId = res.MessageId;
                providerResponse = res.ProviderResponse;
                errorMessage = res.ErrorMessage;
                isTransient = res.IsTransientError;
            }
            else if (msg.Channel.Equals(AutomationChannels.InApp, StringComparison.OrdinalIgnoreCase))
            {
                // In-App message is implicitly stored in DB communication ledger
                success = true;
                providerResponse = "In-App delivery recorded in SharannOS activity stream.";
            }
            else
            {
                errorMessage = $"Unsupported channel: {msg.Channel}";
                isTransient = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SharannOS Outbox] Delivery error for message #{MessageId} ({Channel})", msg.Id, msg.Channel);
            errorMessage = ex.Message;
            isTransient = true;
        }
        finally
        {
            sw.Stop();
        }

        // Record attempt
        var attempt = new DeliveryAttempt
        {
            CommunicationMessageId = msg.Id,
            Channel = msg.Channel,
            AttemptNumber = msg.RetryCount + 1,
            AttemptedAt = DateTime.UtcNow,
            Status = success ? DeliveryStatus.Sent : DeliveryStatus.Failed,
            ProviderResponse = providerResponse,
            ErrorMessage = errorMessage,
            DurationMs = (int)sw.ElapsedMilliseconds
        };
        _db.DeliveryAttempts.Add(attempt);

        if (success)
        {
            msg.Status = DeliveryStatus.Sent;
            msg.SentAt = DateTime.UtcNow;
            msg.NextAttemptAt = null;
            msg.ProviderResponse = providerResponse;
            if (msg.Execution != null)
            {
                msg.Execution.Status = DeliveryStatus.Sent;
                msg.Execution.CompletedAt = DateTime.UtcNow;
            }
        }
        else
        {
            msg.RetryCount++;
            msg.ProviderResponse = providerResponse;

            if (isTransient && msg.RetryCount < msg.MaxRetries)
            {
                msg.Status = DeliveryStatus.Retrying;
                // Bounded exponential backoff: attempt 1 = 1m, attempt 2 = 5m, attempt 3 = 30m
                var delayMinutes = msg.RetryCount switch
                {
                    1 => 1,
                    2 => 5,
                    _ => 30
                };
                msg.NextAttemptAt = DateTime.UtcNow.AddMinutes(delayMinutes);
            }
            else
            {
                msg.Status = DeliveryStatus.Failed;
                msg.NextAttemptAt = null;
                if (msg.Execution != null)
                {
                    msg.Execution.Status = DeliveryStatus.Failed;
                    msg.Execution.ErrorMessage = errorMessage;
                }
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        return success;
    }

    public async Task<int> ProcessPendingQueueAsync(int batchSize = 20, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var pending = await _db.CommunicationMessages
            .Where(m => (m.Status == DeliveryStatus.Queued) ||
                        (m.Status == DeliveryStatus.Retrying && m.NextAttemptAt <= now))
            .OrderBy(m => m.CreatedAt)
            .Take(batchSize)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        int processed = 0;
        foreach (var id in pending)
        {
            if (cancellationToken.IsCancellationRequested) break;
            await DeliverMessageAsync(id, cancellationToken);
            processed++;
        }

        return processed;
    }

    public async Task<int> RecoverStalledMessagesAsync(int batchSize = 20, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var stalled = await _db.CommunicationMessages.AsNoTracking()
            .Where(m => m.Status == DeliveryStatus.Processing &&
                (m.NextAttemptAt == null || m.NextAttemptAt <= now))
            .OrderBy(m => m.CreatedAt)
            .Take(batchSize)
            .Select(m => new { m.Id, m.Channel, m.RetryCount, m.ExecutionId })
            .ToListAsync(cancellationToken);

        var recovered = 0;
        foreach (var candidate in stalled)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            var changed = await _db.CommunicationMessages
                .Where(m => m.Id == candidate.Id && m.Status == DeliveryStatus.Processing &&
                    (m.NextAttemptAt == null || m.NextAttemptAt <= now))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.Status, DeliveryStatus.Failed)
                    .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                    .SetProperty(m => m.RetryCount, m => m.RetryCount + 1)
                    .SetProperty(m => m.ProviderResponse,
                        "Delivery outcome unknown after interrupted processing. Verify with the provider before resending."),
                    cancellationToken);
            if (changed == 0) continue;

            _db.DeliveryAttempts.Add(new DeliveryAttempt
            {
                CommunicationMessageId = candidate.Id,
                Channel = candidate.Channel,
                AttemptNumber = candidate.RetryCount + 1,
                AttemptedAt = now,
                Status = DeliveryStatus.Failed,
                ErrorMessage = "Delivery outcome unknown after interrupted processing."
            });
            if (candidate.ExecutionId.HasValue)
            {
                await _db.AutomationExecutions
                    .Where(e => e.Id == candidate.ExecutionId.Value)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(e => e.Status, DeliveryStatus.Failed)
                        .SetProperty(e => e.ErrorMessage, "Delivery outcome unknown after interrupted processing."),
                        cancellationToken);
            }
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            recovered++;
        }
        return recovered;
    }

    public async Task<bool> ResendMessageAsync(int messageId, string actor = "Staff", CancellationToken cancellationToken = default, int? authorizedPropertyId = null)
    {
        var msg = await _db.CommunicationMessages.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (msg == null) return false;
        if (authorizedPropertyId.HasValue && msg.PropertyId != authorizedPropertyId.Value)
        {
            throw new UnauthorizedAccessException($"Message #{messageId} belongs to Property #{msg.PropertyId}, but caller requested authorization for Property #{authorizedPropertyId.Value}.");
        }

        if (msg.Status != DeliveryStatus.Failed) return false;
        var reset = await _db.CommunicationMessages
            .Where(m => m.Id == messageId && m.PropertyId == msg.PropertyId && m.Status == DeliveryStatus.Failed)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.Status, DeliveryStatus.Queued)
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null), cancellationToken);
        if (reset == 0) return false;

        _logger.LogInformation("[SharannOS Outbox] Message {MessageId} manually retried by {Actor}.", messageId, actor);
        return await DeliverMessageAsync(messageId, cancellationToken);
    }

    public async Task<OutboxMetrics> GetMetricsAsync(int? propertyId = null)
    {
        var today = DateTime.UtcNow.Date;
        var automationsToday = await _db.AutomationExecutions.CountAsync(e => e.TriggeredAt >= today && (!propertyId.HasValue || e.PropertyId == propertyId.Value));
        var sentToday = await _db.CommunicationMessages.CountAsync(m => m.Status == DeliveryStatus.Sent && m.SentAt >= today && (!propertyId.HasValue || m.PropertyId == propertyId.Value));
        var failedCount = await _db.CommunicationMessages.CountAsync(m =>
            m.Status == DeliveryStatus.Failed && (!propertyId.HasValue || m.PropertyId == propertyId.Value));
        var pending = await _db.CommunicationMessages.CountAsync(m => m.Status == DeliveryStatus.Queued && (!propertyId.HasValue || m.PropertyId == propertyId.Value));
        var retrying = await _db.CommunicationMessages.CountAsync(m => m.Status == DeliveryStatus.Retrying && (!propertyId.HasValue || m.PropertyId == propertyId.Value));

        var waConfigured = _whatsAppSender?.IsConfigured ?? false;
        var emailConfigured = _emailSender?.IsConfigured ?? false;

        return new OutboxMetrics
        {
            AutomationsToday = automationsToday,
            SentToday = sentToday,
            FailedCount = failedCount,
            PendingCount = pending,
            RetryingCount = retrying,
            EmailConfigured = emailConfigured,
            EmailProvider = _emailSender?.ProviderName ?? "None",
            WhatsAppConfigured = waConfigured,
            WhatsAppProvider = _whatsAppSender?.ProviderName ?? "None"
        };
    }
}
