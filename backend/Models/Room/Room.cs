using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dotnetdashboard.Models.Room
{
    public class Room
    {
        public int ID { get; set; }

        public int PropertyId { get; set; } = 1;

        public int? RoomCategoryId { get; set; }
        public RoomCategory? RoomCategory { get; set; }

        [NotMapped]
        public RoomCategory? Category
        {
            get => RoomCategory;
            set => RoomCategory = value;
        }

        [Required(ErrorMessage = "Room number is required")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Floor is required")]
        public int? Floor { get; set; } = 1;

        [Required(ErrorMessage = "Room type is required")]
        public string RoomType { get; set; } = "Deluxe Room";

        [Required(ErrorMessage = "Bed Type is required")]
        public string BedType { get; set; } = "King";

        [Required(ErrorMessage = "Occupancy is required")]
        public int? Occupancy { get; set; } = 2;

        [Required(ErrorMessage = "Price is required")]
        public int? Price { get; set; } = 5000;

        [Required(ErrorMessage = "Extension number is required")]
        public int? Extension { get; set; } = 101;

        [Required(ErrorMessage = "Adults count is required")]
        public int? Adult { get; set; } = 2;

        [Required(ErrorMessage = "Children count is required")]
        public int? Children { get; set; } = 0;

        [Required(ErrorMessage = "Extra adult count is required")]
        public int? ExtraAdult { get; set; } = 0;

        [Required(ErrorMessage = "Amenity name is required")]
        public string Amenity { get; set; } = "Wi-Fi, Air Conditioning, Safe";

        public string RoomImage1 { get; set; } = string.Empty;
        public string RoomImage2 { get; set; } = string.Empty;
        public string RoomImage3 { get; set; } = string.Empty;
        public string RoomImage4 { get; set; } = string.Empty;

        [NotMapped]
        public IFormFile? ImageFile1 { get; set; }
        [NotMapped]
        public IFormFile? ImageFile2 { get; set; }
        [NotMapped]
        public IFormFile? ImageFile3 { get; set; }
        [NotMapped]
        public IFormFile? ImageFile4 { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; }

        [BindNever]
        public string CreatedBy { get; set; } = string.Empty;
        public int Status { get; set; } = 1; // 1 = Active, 2 = Inactive, 3 = Deleted
        public int QrKeyVersion { get; set; } = 1;

        // Effective media resolution: Physical room specific override takes precedence over category defaults
        [NotMapped]
        public string EffectiveHeroImage =>
            !string.IsNullOrWhiteSpace(RoomImage1) ? RoomImage1 : (RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.HeroImage) ? RoomCategory.HeroImage : "/uploads/palace/suite.jpg");

        [NotMapped]
        public string EffectiveBedroomImage =>
            !string.IsNullOrWhiteSpace(RoomImage2) ? RoomImage2 : (RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.BedroomImage) ? RoomCategory.BedroomImage : "/uploads/palace/hero-palace.jpg");

        [NotMapped]
        public string EffectiveBathroomImage =>
            !string.IsNullOrWhiteSpace(RoomImage3) ? RoomImage3 : (RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.BathroomImage) ? RoomCategory.BathroomImage : "/uploads/palace/property-udaipur.jpg");

        public string GetEffectiveHeroImage() => EffectiveHeroImage;

        public string GetEffectiveBedroomImage() => EffectiveBedroomImage;

        public string GetEffectiveBathroomImage() => EffectiveBathroomImage;

        public string GetEffectiveViewImage() =>
            !string.IsNullOrWhiteSpace(RoomImage4) ? RoomImage4 : (RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.ViewImage) ? RoomCategory.ViewImage : "/uploads/palace/property-jaipur.jpg");

        public string GetEffectiveLivingImage() =>
            RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.LivingImage) ? RoomCategory.LivingImage : "/uploads/palace/suite.jpg";

        public string GetEffectiveFloorPlanImage() =>
            RoomCategory != null && !string.IsNullOrWhiteSpace(RoomCategory.FloorPlanImage) ? RoomCategory.FloorPlanImage : "";
    }
}
