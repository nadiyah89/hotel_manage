using Dotnetdashboard.Models.Email;
using Dotnetdashboard.Repository.Interface;
using System.Net;
using System.Net.Mail;

namespace Dotnetdashboard.Repository.Service
{
    public class EmailSender : IEmailSender
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailSender> _logger;

        public EmailSender(IConfiguration configuration, ILogger<EmailSender> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<bool> EmailSendAsync(string email, string Subject, string message)
        {
            try
            {
                var getEmailSetting = new GetEmailSetting()
                {
                    SecretKey = _configuration.GetValue<string>("AppSetting:SecretKey") ?? string.Empty,
                    From = _configuration.GetValue<string>("AppSetting:EmailSeeting:From") ?? string.Empty,
                    SmtpServer = _configuration.GetValue<string>("AppSetting:EmailSeeting:SmtpServer") ?? string.Empty,
                    Port = _configuration.GetValue<int>("AppSetting:EmailSeeting:Port"),
                    EnableSSL = _configuration.GetValue<bool>("AppSetting:EmailSeeting:EnableSSL"),
                };

                if (string.IsNullOrWhiteSpace(email) ||
                    string.IsNullOrWhiteSpace(getEmailSetting.From) ||
                    string.IsNullOrWhiteSpace(getEmailSetting.SmtpServer))
                {
                    _logger.LogWarning("Email not sent: missing recipient ({Email}), From address, or SMTP server in configuration.", email);
                    return false;
                }

                using var mailMessage = new MailMessage()
                {
                    From = new MailAddress(getEmailSetting.From),
                    Subject = Subject,
                    Body = message,
                    BodyEncoding = System.Text.Encoding.UTF8,
                    IsBodyHtml = true
                };
                mailMessage.To.Add(email);

                using var smtpClient = new SmtpClient(getEmailSetting.SmtpServer)
                {
                    Port = getEmailSetting.Port,
                    Credentials = new NetworkCredential(getEmailSetting.From, getEmailSetting.SecretKey),
                    EnableSsl = getEmailSetting.EnableSSL
                };

                await smtpClient.SendMailAsync(mailMessage);
                return true;
            }
            catch (Exception ex)
            {
                // Log the failure without exposing secrets or stack traces externally
                _logger.LogError(ex, "Failed to send email to {Recipient} with subject '{Subject}'.", email, Subject);
                return false;
            }
        }
    }
}
