using System.ComponentModel.DataAnnotations;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.ViewModels.Mobility;

public class MobilityDashboardViewModel
{
    public PropertyFeatureSettings Settings { get; set; } = new();
    public string ActiveTab { get; set; } = "valet"; // valet, transport, history

    // Authoritative KPI Ribbon Metrics (Database-Backed)
    public int ActiveValetParkedCount { get; set; }
    public int RetrievalRequestsCount { get; set; }
    public int TodayAirportTransportsCount { get; set; }
    public int DispatchedChauffeursCount { get; set; }
    public int OccupiedValetBaysCount { get; set; }
    public decimal ValetRevenueToday { get; set; }

    // Active Tab Lists
    public List<ValetRecordItemViewModel> ActiveValetRecords { get; set; } = [];
    public List<OperationalAttentionItem> ValetReservations { get; set; } = [];
    public List<TransportBookingItemViewModel> ActiveTransports { get; set; } = [];

    // Historical & Search Lists
    public List<ValetRecordItemViewModel> HistoricalValetRecords { get; set; } = [];
    public List<TransportBookingItemViewModel> HistoricalTransports { get; set; } = [];
    public string? SearchQuery { get; set; }

    // Stay selection for intake modals
    public List<ActiveStayOptionViewModel> ActiveStays { get; set; } = [];

    // Authorization & Role context
    public bool IsAdminOrManager { get; set; }
    public bool CanBillFolio { get; set; }
    public string CurrentUserRole { get; set; } = "Staff";
}

public class ValetRecordItemViewModel
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;

    public string VehicleNumber { get; set; } = string.Empty;
    public string VehicleMakeModel { get; set; } = string.Empty;
    public string TicketNumber { get; set; } = string.Empty;
    public string ParkingBay { get; set; } = string.Empty;

    public DateTime ReceivedTime { get; set; }
    public DateTime? RequestedRetrievalTime { get; set; }
    public DateTime? DeliveredTime { get; set; }

    public string AssignedValet { get; set; } = string.Empty;
    public string KeyStatus { get; set; } = "AtKiosk"; // AtKiosk, WithDriver, InVehicle, Delivered
    public string Status { get; set; } = "Parked"; // Parked, RetrievalRequested, InTransit, DeliveredToPorch

    public decimal FeeAmount { get; set; }
    public bool IsBilledToFolio { get; set; }
    public int? FolioItemId { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public int ElapsedRetrievalMinutes =>
        RequestedRetrievalTime.HasValue && Status != "DeliveredToPorch"
            ? (int)Math.Max(0, (DateTime.UtcNow - RequestedRetrievalTime.Value).TotalMinutes)
            : 0;

    public bool IsOverdueRetrieval => ElapsedRetrievalMinutes > 10;
}

public class TransportBookingItemViewModel
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string ContactNumber { get; set; } = string.Empty;

    public string BookingType { get; set; } = "AirportPickup";
    public string PickupLocation { get; set; } = string.Empty;
    public string DropLocation { get; set; } = string.Empty;
    public DateTime ScheduledDateTime { get; set; }

    public int PassengerCount { get; set; } = 1;
    public string FlightOrTrainNumber { get; set; } = string.Empty;

    public string VehicleType { get; set; } = "LuxurySedan";
    public string VehicleNumber { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string DriverContact { get; set; } = string.Empty;

    public decimal EstimatedAmount { get; set; }
    public string Status { get; set; } = "Scheduled"; // Scheduled, Dispatched, InProgress, Completed, Cancelled
    public string Notes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string CreatedBy { get; set; } = "FrontDesk";

    public bool IsBilledToFolio { get; set; }
    public int? FolioItemId { get; set; }
}

public class ValetIntakeInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string? RoomName { get; set; }

    [Required(ErrorMessage = "Guest name is required.")]
    public string GuestName { get; set; } = string.Empty;

    public string? MobileNo { get; set; }

    [Required(ErrorMessage = "Vehicle license plate number is required.")]
    public string VehicleNumber { get; set; } = string.Empty;

    public string? VehicleMakeModel { get; set; }
    public string? ParkingBay { get; set; }
    public decimal FeeAmount { get; set; } = 0m;
    public string? Notes { get; set; }
}

public class TransportBookingInput
{
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string? RoomName { get; set; }

    [Required(ErrorMessage = "Guest name is required.")]
    public string GuestName { get; set; } = string.Empty;

    public string? ContactNumber { get; set; }

    [Required]
    public string BookingType { get; set; } = "AirportPickup";

    [Required(ErrorMessage = "Pickup location is required.")]
    public string PickupLocation { get; set; } = string.Empty;

    [Required(ErrorMessage = "Drop location is required.")]
    public string DropLocation { get; set; } = string.Empty;

    [Required(ErrorMessage = "Scheduled date and time are required.")]
    public DateTime ScheduledDateTime { get; set; } = DateTime.UtcNow.AddHours(2);

    [Range(1, 20)]
    public int PassengerCount { get; set; } = 1;

    public string? FlightOrTrainNumber { get; set; }
    public string VehicleType { get; set; } = "LuxurySedan";
    public decimal EstimatedAmount { get; set; } = 0m;
    public string? Notes { get; set; }
}

public class AssignDriverInput
{
    [Required]
    public int BookingId { get; set; }

    [Required(ErrorMessage = "Driver name is required.")]
    public string DriverName { get; set; } = string.Empty;

    public string? DriverContact { get; set; }

    [Required(ErrorMessage = "Vehicle plate number is required.")]
    public string VehicleNumber { get; set; } = string.Empty;
}

public class CancelTransportInput
{
    [Required]
    public int BookingId { get; set; }

    [Required(ErrorMessage = "Cancellation reason is required.")]
    public string Reason { get; set; } = string.Empty;
}

public class ActiveStayOptionViewModel
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string? ContactNumber { get; set; }
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
}

/// <summary>
/// Strict sanitized projection for mobility/valet lookups.
/// Excludes IdentityProof, Aadhaar/passport, AdvancePaid, Folio balances,
/// Credit Card details, and Lifetime spend.
/// </summary>
public class SanitizedStayContextViewModel
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string ContactNumber { get; set; } = string.Empty;
    public string VipTier { get; set; } = "Standard";
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public string SpecialRequests { get; set; } = string.Empty;
}
