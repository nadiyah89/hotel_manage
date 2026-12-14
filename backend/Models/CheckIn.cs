using Microsoft.EntityFrameworkCore;
using System;
using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models
{
    public class CheckIn
    {
        [Key]
        public int Id { get; set; }

        // Guest Info
        [Required]
        public string GuestName { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string CustomerName
        {
            get => GuestName;
            set => GuestName = value;
        }
        [Required]
        public string MobileNo { get; set; } = string.Empty;
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;
        [Required]
        public string IdentityProof { get; set; } = string.Empty;

        // Stay Info
        public DateTime CheckInDate { get; set; }
        public DateTime CheckOutDate { get; set; }

        // Other
        [Required]
        public string Remarks { get; set; } = string.Empty;

        // Billing
        public decimal TotalAmount { get; set; }
        public decimal AdvancePaid { get; set; }

        // Room & Property
        public int PropertyId { get; set; } = 1;
        [Range(1, int.MaxValue, ErrorMessage = "Please select a room.")]
        public int RoomId { get; set; }
        [Range(1, int.MaxValue, ErrorMessage = "Adults must be at least 1.")]
        public int Adults { get; set; }
        [Range(0, int.MaxValue)]
        public int Children { get; set; }

        // Board Plan & Breakfast Entitlement (Canonical: EP, CP, MAP, AP; historical is NULL)
        public string? BoardPlan { get; set; }
        public int IncludedAdultBreakfastCovers { get; set; } = 0;
        public int IncludedChildBreakfastCovers { get; set; } = 0;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

    }
}
