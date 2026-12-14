using Dotnetdashboard.Application.Automation.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.Background;

public class AutomationBackgroundWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<AutomationBackgroundWorker> _logger;

    public AutomationBackgroundWorker(
        IServiceProvider serviceProvider,
        ILogger<AutomationBackgroundWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("[SharannOS Automation Worker] Background queue processor started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<IAutomationOutboxService>();
                var interrupted = await outbox.RecoverStalledMessagesAsync(batchSize: 20, stoppingToken);
                if (interrupted > 0)
                    _logger.LogWarning("[SharannOS Automation Worker] {Count} interrupted deliveries need provider verification before replay.", interrupted);
                var processed = await outbox.ProcessPendingQueueAsync(batchSize: 20, stoppingToken);

                if (processed > 0)
                {
                    _logger.LogInformation("[SharannOS Automation Worker] Dispatched {Count} pending outbound communication messages.", processed);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "[SharannOS Automation Worker] Error in background dispatch cycle.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("[SharannOS Automation Worker] Background queue processor stopped.");
    }
}
