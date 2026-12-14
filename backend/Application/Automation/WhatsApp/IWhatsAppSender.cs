namespace Dotnetdashboard.Application.Automation.WhatsApp;

public interface IWhatsAppSender
{
    Task<WhatsAppDeliveryResult> SendMessageAsync(WhatsAppMessageRequest request, CancellationToken cancellationToken = default);
    bool IsConfigured { get; }
    string ProviderName { get; }
}
