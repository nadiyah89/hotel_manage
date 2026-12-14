using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models.Room
{
    public class RoomCategory
    {
        [Key]
        public int Id { get; set; }

        public int PropertyId { get; set; } = 1;

        [Required]
        [MaxLength(100)]
        public string CategoryName { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ShortCode { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        [MaxLength(50)]
        public string BedType { get; set; } = "King Bed";

        public decimal BasePrice { get; set; }

        public int StandardOccupancy { get; set; } = 2;
        public int MaxAdults { get; set; } = 3;
        public int MaxChildren { get; set; } = 2;

        // Future-proofing fields for luxury operations
        public int AreaSqFt { get; set; } = 450;
        public int AreaSqM { get; set; } = 42;

        [MaxLength(100)]
        public string ViewType { get; set; } = "Courtyard";

        [MaxLength(50)]
        public string SmokingPolicy { get; set; } = "Non-Smoking";

        [MaxLength(255)]
        public string AccessibilityNotes { get; set; } = string.Empty;

        public bool ClubEligible { get; set; } = false;

        public int UpgradeRank { get; set; } = 1;

        // Authoritative Category Media Slots
        [MaxLength(500)]
        public string HeroImage { get; set; } = string.Empty;

        [MaxLength(500)]
        public string BedroomImage { get; set; } = string.Empty;

        [MaxLength(500)]
        public string BathroomImage { get; set; } = string.Empty;

        [MaxLength(500)]
        public string ViewImage { get; set; } = string.Empty;

        [MaxLength(500)]
        public string LivingImage { get; set; } = string.Empty;

        [MaxLength(500)]
        public string FloorPlanImage { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
        public int SortOrder { get; set; } = 0;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        // Navigation
        [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
        public ICollection<Room> Rooms { get; set; } = new List<Room>();
    }
}
