using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.ViewModels.Booking;

public class BookingSearchViewModel
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyCity { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";

    [Required]
    [DataType(DataType.Date)]
    public DateTime CheckInDate { get; set; } = DateTime.Today;

    [Required]
    [DataType(DataType.Date)]
    public DateTime CheckOutDate { get; set; } = DateTime.Today.AddDays(1);

    [Range(1, 10, ErrorMessage = "Adults must be between 1 and 10.")]
    public int Adults { get; set; } = 1;

    [Range(0, 8, ErrorMessage = "Children must be between 0 and 8.")]
    public int Children { get; set; } = 0;

    public int Nights => Math.Max(1, (CheckOutDate.Date - CheckInDate.Date).Days);
}

public class BookingCategorySelectionViewModel
{
    public BookingSearchViewModel Search { get; set; } = new();
    public List<AvailableCategoryViewModel> AvailableCategories { get; set; } = new();
    public int? SelectedCategoryId { get; set; }
}

public class SelectedEnhancementItemInput
{
    public int EnhancementId { get; set; }
    public int Quantity { get; set; } = 1;
    public string? GuestNotes { get; set; }
}

public class BookingEnhancementSelectionViewModel
{
    public BookingSearchViewModel Search { get; set; } = new();
    public int RoomCategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal RoomBasePricePerNight { get; set; }
    public decimal RoomTotalAmount { get; set; }
    public List<PropertyBookingEnhancement> AvailableEnhancements { get; set; } = new();
    public List<SelectedEnhancementItemInput> SelectedEnhancements { get; set; } = new();
}

public class BookingGuestDetailsViewModel
{
    public string ReviewKey { get; set; } = string.Empty;
    public BookingSearchViewModel Search { get; set; } = new();
    public int RoomCategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal RoomBasePricePerNight { get; set; }
    public List<SelectedEnhancementItemInput> SelectedEnhancements { get; set; } = new();

    [Required(ErrorMessage = "Full Name is required.")]
    [StringLength(100)]
    public string GuestName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Mobile Number is required.")]
    [Phone(ErrorMessage = "Valid contact number required.")]
    public string MobileNo { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Valid email address required.")]
    public string Email { get; set; } = string.Empty;

    public string? SpecialRequest { get; set; }
    public string? ArrivalEstimatedTime { get; set; }
    public string? BedPreference { get; set; }
    public string? FloorPreference { get; set; }
}

public class BookingReviewViewModel
{
    public int PropertyId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyAddress { get; set; } = string.Empty;
    public string PropertyCity { get; set; } = string.Empty;

    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Nights { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }

    public int RoomCategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal NightlyRoomTariff { get; set; }
    public decimal RoomSubTotal { get; set; }
    public decimal RoomTaxAmount { get; set; }

    public List<BookingEnhancementLineItemViewModel> ConfirmedEnhancements { get; set; } = new();
    public List<BookingEnhancementLineItemViewModel> RequestedEnhancements { get; set; } = new();

    public decimal EnhancementsSubTotal { get; set; }
    public decimal EnhancementsTaxAmount { get; set; }

    public decimal SubTotal { get; set; }
    public decimal TotalTaxAmount { get; set; }
    public decimal GrandTotal { get; set; }

    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? SpecialRequest { get; set; }
    public string? PreferencesSummary { get; set; }

    public string PaymentGuaranteeType { get; set; } = "PayAtHotel";
    public string CancellationTerms { get; set; } = string.Empty;
}

public class BookingEnhancementLineItemViewModel
{
    public int EnhancementId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string PricingType { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal BasePrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public bool IsGuaranteed { get; set; }
    public string? Notes { get; set; }
}

public class CreateBookingSubmissionModel
{
    public string InventoryHoldId { get; set; } = string.Empty;

    [Required]
    public int PropertyId { get; set; }

    [Required]
    public int RoomCategoryId { get; set; }

    [Required]
    public DateTime CheckInDate { get; set; }

    [Required]
    public DateTime CheckOutDate { get; set; }

    [Range(1, 10)]
    public int Adults { get; set; } = 1;

    [Range(0, 8)]
    public int Children { get; set; } = 0;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    [Required]
    public string MobileNo { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string? SpecialRequest { get; set; }
    public string? ArrivalEstimatedTime { get; set; }
    public string? BedPreference { get; set; }
    public string? FloorPreference { get; set; }

    public string PaymentGuaranteeType { get; set; } = "PayAtHotel";

}

public class BookingConfirmationViewModel
{
    public int BookingId { get; set; }
    public string BookingReference { get; set; } = string.Empty;
    public string Status { get; set; } = "Confirmed";
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyAddress { get; set; } = string.Empty;
    public string PropertyCity { get; set; } = string.Empty;
    public string PropertyPhone { get; set; } = string.Empty;

    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Nights { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }

    public string RoomCategoryName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal EnhancementsTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public string PaymentGuaranteeType { get; set; } = "PayAtHotel";
    public string PaymentStatus { get; set; } = "Pending";
    public string? CancellationTerms { get; set; }

    public List<BookingEnhancementSnapshot> ConfirmedEnhancements { get; set; } = new();
    public List<BookingEnhancementSnapshot> RequestedEnhancements { get; set; } = new();

    public string? DocumentSecureToken { get; set; }
}
