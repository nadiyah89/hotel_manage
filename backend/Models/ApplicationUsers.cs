using Microsoft.AspNetCore.Identity;

namespace Dotnetdashboard.Models
{
    public class ApplicationUsers:IdentityUser
    {
        public string status { get; set; } = "1";  // Default value of "1"
        public string? LastOtp { get; set; }
        public string? Name { get; set; }
        public int? TenantId { get; set; }
        public int? LastSelectedPropertyId { get; set; }
    }
}
