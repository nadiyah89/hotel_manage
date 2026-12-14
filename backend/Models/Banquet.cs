using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models
{
    public class Banquet
    {
        [Key]
        [Required]

        public int Id { get; set; }
        [Required]
        [Display(Name ="Rate Plan")]
        public string Rate_Plan { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Date")]
        public DateOnly Date { get; set; }
        [Required]
        [Display(Name = "Status")]
        public string Status { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Ledger")]
        public string Ledger { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Note")]
        public string Note { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Net Amount")]
        public decimal Net_Amount { get; set; }
        [Required]
        [Display(Name = "Round-Off Amounnt")]
        public decimal RoundOff_Amount { get; set; }
        [Required]
        [Display(Name = "Total Amount")]
        public decimal Total_Amount  { get; set; }
        [Required]
        [Display(Name = "Mode Off Payment")]

        public string Mode_Of_Payment { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Room")]
        public string Room { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Guest Name")]
        public string Guest_Name { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Phone Number")]
        public string Phone_Number { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Address")]
        public string Address { get; set; } = string.Empty;
        [Required]
        [Display(Name = "Organisation")]
        public string Organisation { get; set; } = string.Empty;
        [Required]
        [Display(Name = "GST#")]
        public string GST { get; set; } = string.Empty;
        [Required]
        [Display(Name = "PAN#")]
        public string PAN { get; set; } = string.Empty;
    }
}
