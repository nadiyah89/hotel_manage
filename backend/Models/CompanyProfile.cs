using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models
{
    public class CompanyProfile
    {
        [Key]
        public int Id { get; set; }
        public int PropertyId { get; set; } = 1;

        // Required
        [Required]
        public string HotelName { get; set; } = string.Empty;

        [Required]
        public string Address { get; set; } = string.Empty;

        // Optional fields
        public string? District { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Pincode { get; set; }

        public string? ContactNo { get; set; }

        public string? AlternateContactNo { get; set; }

        public string? Email { get; set; }
        public string? Web { get; set; }

        public string? RegdNo { get; set; }
        public string? PanNo { get; set; }
        public string? GstNo { get; set; }

        public string? LogoPath { get; set; }

        // Legal & Location
        public string? LegalName { get; set; }
        public string Country { get; set; } = "India";
        public string Timezone { get; set; } = "Asia/Kolkata";
        public string Currency { get; set; } = "INR";

        // Stay Policies
        public string CheckInTime { get; set; } = "14:00";
        public string CheckOutTime { get; set; } = "11:00";

        // Finance & Numbering
        public string InvoicePrefix { get; set; } = "INV";

        // Property-specific Tax Rates (Configured via UI without code changes)
        public decimal RoomStandardTaxRate { get; set; } = 12.0m;
        public decimal RoomLuxuryTaxRate { get; set; } = 18.0m;
        public decimal LuxuryTaxThreshold { get; set; } = 7500.0m;
        public decimal FoodTaxRate { get; set; } = 5.0m;
        public decimal ServiceTaxRate { get; set; } = 18.0m;
    }
}
