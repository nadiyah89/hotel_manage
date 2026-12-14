namespace Dotnetdashboard.Models
{
    public class CashfreeOptions
    {
        public bool Enabled { get; set; }
        public bool RefundsEnabled { get; set; }
        public string Environment { get; set; } = "sandbox";
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;
        public string ApiVersion { get; set; } = "2025-01-01";
    }
}
