namespace Dotnetdashboard.Application.Automation.Email;

public interface IHotelEmailSender
{
    Task<EmailDeliveryResult> SendEmailAsync(EmailSendRequest request, CancellationToken cancellationToken = default);
    bool IsConfigured { get; }
    string ProviderName { get; }
}
