using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Dotnetdashboard.Domain.Dining;
using Microsoft.AspNetCore.Http;

namespace Dotnetdashboard.Models
{
    public class GuestBooking
    {
        public int Id { get; set; }
        public int? RoomId { get; set; }
        public string RoomName { get; set; } = string.Empty;

        [Required]
        public string GuestName { get; set; } = string.Empty;

        [Required]
        public string MobileNo { get; set; } = string.Empty;

        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        public DateTime CheckInDate { get; set; } = DateTime.Today;
        public DateTime CheckOutDate { get; set; } = DateTime.Today.AddDays(1);

        [Range(1, int.MaxValue, ErrorMessage = "Adults must be at least 1.")]
        public int Adults { get; set; } = 1;

        [Range(0, int.MaxValue)]
        public int Children { get; set; }
        public string SpecialRequest { get; set; } = string.Empty;
        public string Status { get; set; } = BookingStatus.Pending;
        [MaxLength(30)]
        public string Source { get; set; } = ReservationSource.Unknown;
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        // Lifecycle & Assignment additions
        public int? AssignedRoomId { get; set; }
        public string AssignedRoomName { get; set; } = string.Empty;
        public string? CancellationReason { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string? CancelledBy { get; set; }
        public int? GuestProfileId { get; set; }

        public int PropertyId { get; set; } = 1;
        public string? BoardPlan { get; set; }
        public int IncludedAdultBreakfastCovers { get; set; } = 0;
        public int IncludedChildBreakfastCovers { get; set; } = 0;

        // Premium Booking Journey & Enhancements
        public int? RoomCategoryId { get; set; }
        public decimal SubTotal { get; set; } = 0m;
        public decimal TaxAmount { get; set; } = 0m;
        public decimal EnhancementsTotal { get; set; } = 0m;
        public decimal GrandTotal { get; set; } = 0m;
        public string PaymentGuaranteeType { get; set; } = "PayAtHotel";
        public string PaymentStatus { get; set; } = "Pending";
        public string? GuestPreferences { get; set; }
        public string? ArrivalEstimatedTime { get; set; }

        public ICollection<Dotnetdashboard.Domain.Operations.BookingEnhancementSnapshot> EnhancementSnapshots { get; set; } = new List<Dotnetdashboard.Domain.Operations.BookingEnhancementSnapshot>();
    }

    public static class BookingStatus
    {
        public const string Pending = "Pending";
        public const string Confirmed = "Confirmed";
        public const string CheckedIn = "Checked in";
        public const string CheckedOut = "Checked out";
        public const string Cancelled = "Cancelled";
        public const string NoShow = "No-show";
    }

    public static class ReservationSource
    {
        public const string Unknown = "Unknown";
        public const string DirectWeb = "DirectWeb";
        public const string GuestRoomRequest = "GuestRoomRequest";
        public const string FrontDesk = "FrontDesk";
        public const string Phone = "Phone";
        public const string Email = "Email";
        public const string WalkIn = "WalkIn";
        public const string Corporate = "Corporate";
        public const string TravelAgent = "TravelAgent";
        public const string Ota = "Ota";

        public static readonly string[] StaffSelectable =
            [FrontDesk, Phone, Email, WalkIn, Corporate, TravelAgent, Ota];

        public static readonly string[] All =
            [Unknown, DirectWeb, GuestRoomRequest, ..StaffSelectable];

        public static string Label(string? source) => source switch
        {
            DirectWeb => "Direct website",
            GuestRoomRequest => "Room request",
            FrontDesk => "Front desk",
            Phone => "Phone",
            Email => "Email",
            WalkIn => "Walk-in",
            Corporate => "Corporate",
            TravelAgent => "Travel agent",
            Ota => "OTA",
            _ => "Unknown"
        };
    }

    public class FoodItem
    {
        public int Id { get; set; }

        [Required]
        public string Name { get; set; } = string.Empty;

        // Legacy string categories preserved for backward compatibility
        public string Category { get; set; } = "Food";
        public string MealPeriod { get; set; } = "All Day";
        public string Description { get; set; } = string.Empty;

        [Range(0, double.MaxValue, ErrorMessage = "Price cannot be negative.")]
        public decimal Price { get; set; }
        public string ImagePath { get; set; } = string.Empty;

        // Backward-compatible boolean property
        public bool IsVegetarian { get; set; } = true;
        public bool IsAvailable { get; set; } = true;
        public bool IsFeatured { get; set; }
        public int PrepMinutes { get; set; } = 20;
        public int SortOrder { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [NotMapped]
        public IFormFile? ImageFile { get; set; }

        // --- Gate 1 Normalized Hierarchy & Classifications ---
        public int? VenueId { get; set; }
        public DiningVenue? Venue { get; set; }

        public int? MenuId { get; set; }
        public DiningMenu? Menu { get; set; }

        public int? CategoryId { get; set; }
        public MenuCategory? MenuCategory { get; set; }

        public BaseFoodType BaseFoodType { get; set; } = BaseFoodType.Vegetarian;
        public DietaryFlags DietaryFlags { get; set; } = DietaryFlags.None;
        public AllergenFlags AllergenFlags { get; set; } = AllergenFlags.None;
        public SpiceLevel SpiceLevel { get; set; } = SpiceLevel.None;

        public bool IsSoldOut { get; set; } // 86'd - temporarily out of stock
        public bool IsArchived { get; set; } // soft-deleted
        public bool IsChefSignature { get; set; }
        public bool IsRoomServiceEligible { get; set; } = true;
        public bool IsTakeawayEligible { get; set; }
        public bool IsBanquetEligible { get; set; }
        public bool IsDineInEligible { get; set; } = true;

        [MaxLength(100)]
        public string KitchenStation { get; set; } = "Main Kitchen";

        [MaxLength(50)]
        public string ServingSize { get; set; } = string.Empty;

        public List<MenuItemModifierGroup> ModifierGroups { get; set; } = new();
    }

    public class FoodOrder
    {
        public int Id { get; set; }
        public int PropertyId { get; set; } = 1;
        public int? VenueId { get; set; }
        public int? DiningTableId { get; set; }
        public int? RoomId { get; set; }
        public string RoomName { get; set; } = string.Empty;
        public string TableNumber { get; set; } = string.Empty;
        public string OrderSource { get; set; } = "InRoomDining";

        [Required]
        public string GuestName { get; set; } = string.Empty;

        [Required]
        public string MobileNo { get; set; } = string.Empty;

        public string Notes { get; set; } = string.Empty;
        public decimal SubTotal { get; set; }
        public decimal ServiceCharge { get; set; }
        public decimal TotalAmount { get; set; }
        public string PaymentMethod { get; set; } = "Pay At Hotel";
        public string PaymentStatus { get; set; } = "Pending";
        public string PaymentReference { get; set; } = string.Empty;
        public string PublicToken { get; set; } = Guid.NewGuid().ToString("N");
        public string CashfreeOrderId { get; set; } = string.Empty;
        public string CashfreePaymentSessionId { get; set; } = string.Empty;
        public string CashfreeOrderStatus { get; set; } = string.Empty;
        public string Status { get; set; } = "New";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public List<FoodOrderItem> Items { get; set; } = new();

        // Tray / Clearance Lifecycle (distinct from financial & kitchen status)
        public TrayClearanceStatus TrayStatus { get; set; } = TrayClearanceStatus.NotRequired;
        public DateTime? TrayRequestedAt { get; set; }
        public DateTime? TrayCollectedAt { get; set; }
        public string TrayCollectedBy { get; set; } = string.Empty;

        // --- Gate 3 IRD Dispatch & Runner Persistence ---
        public string AssignedRunnerName { get; set; } = string.Empty;
        public DateTime? DispatchedAt { get; set; }
    }

    public class FoodOrderItem
    {
        public int Id { get; set; }
        public int FoodOrderId { get; set; }
        public FoodOrder? FoodOrder { get; set; }
        public int FoodItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int Quantity { get; set; }
        public decimal Amount { get; set; }

        // --- Gate 1 Historical Order Snapshot Integrity ---
        public decimal BasePrice { get; set; }
        public decimal ModifierTotal { get; set; }
        public string SelectedModifiersJson { get; set; } = "[]";
        public string SpecialInstructions { get; set; } = string.Empty;

        // --- Gate 3 Item-Level Kitchen Execution & Course Routing ---
        public string KitchenStatus { get; set; } = "Queued";
        public string? KitchenStationSnapshot { get; set; }
        public string CourseType { get; set; } = "Main";
        public DateTime? PreparationStartedAt { get; set; }
        public DateTime? ReadyAt { get; set; }
    }
}
