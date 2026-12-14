using System.Diagnostics;
using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.Email;

public class SmtpHotelEmailSender : IHotelEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<SmtpHotelEmailSender> _logger;

    public SmtpHotelEmailSender(IConfiguration configuration, ILogger<SmtpHotelEmailSender> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public string ProviderName => "SMTP";

    public bool IsConfigured
    {
        get
        {
            var host = _configuration["AppSetting:EmailSeeting:SmtpServer"];
            var from = _configuration["AppSetting:EmailSeeting:From"];
            return !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(from);
        }
    }

    public async Task<EmailDeliveryResult> SendEmailAsync(EmailSendRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(request.To))
        {
            return EmailDeliveryResult.Failed("Recipient address is empty.", isTransient: false);
        }

        var enabled = _configuration.GetValue<bool>("Automation:Email:Enabled");
        var providerMode = _configuration["Automation:Email:Provider"] ?? "Sandbox";

        // Development safety: If not explicitly enabled or provider is Sandbox/Test, log and return safe sandbox outcome
        if (!enabled || providerMode.Equals("Sandbox", StringComparison.OrdinalIgnoreCase) || !IsConfigured)
        {
            sw.Stop();
            _logger.LogInformation("[SharannOS Email Sandbox] Mock send to {To} | Subject: '{Subject}' | Attachments: {Count}",
                request.To, request.Subject, request.Attachments.Count);
            return EmailDeliveryResult.Succeeded(
                messageId: $"SANDBOX-{Guid.NewGuid():N}",
                response: "EMAIL: SANDBOX/TEST (Simulated delivery, no external SMTP invoked)",
                durationMs: (int)sw.ElapsedMilliseconds);
        }

        try
        {
            var host = _configuration["AppSetting:EmailSeeting:SmtpServer"]!;
            var port = _configuration.GetValue<int>("AppSetting:EmailSeeting:Port");
            var enableSsl = _configuration.GetValue<bool>("AppSetting:EmailSeeting:EnableSSL");
            var from = _configuration["AppSetting:EmailSeeting:From"]!;
            var secretKey = _configuration["AppSetting:SecretKey"] ?? string.Empty;

            using var mailMessage = new MailMessage
            {
                From = new MailAddress(from, "Sharann Luxury Palace & Resorts"),
                Subject = request.Subject,
                Body = request.HtmlBody,
                IsBodyHtml = true,
                BodyEncoding = System.Text.Encoding.UTF8
            };

            mailMessage.To.Add(request.To);

            if (!string.IsNullOrWhiteSpace(request.ReplyTo))
            {
                mailMessage.ReplyToList.Add(new MailAddress(request.ReplyTo));
            }

            foreach (var att in request.Attachments)
            {
                var stream = new MemoryStream(att.Data);
                mailMessage.Attachments.Add(new Attachment(stream, att.FileName, att.ContentType));
            }

            using var client = new SmtpClient(host, port)
            {
                EnableSsl = enableSsl,
                Credentials = new NetworkCredential(from, secretKey)
            };

            await client.SendMailAsync(mailMessage, cancellationToken);
            sw.Stop();

            return EmailDeliveryResult.Succeeded(
                messageId: $"SMTP-{Guid.NewGuid():N}",
                response: "SMTP: 250 OK Delivered",
                durationMs: (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogError(ex, "[SharannOS Email] Delivery to {To} failed.", request.To);
            return EmailDeliveryResult.Failed(
                error: ex.Message,
                isTransient: true,
                response: "SMTP: Error",
                durationMs: (int)sw.ElapsedMilliseconds);
        }
    }
}
