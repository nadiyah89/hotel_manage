using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Models.Wellness;

public class SpaDeskViewModel
{
    public bool IsSpaModuleEnabled { get; set; } = true;
    public bool CanManageMasterData { get; set; }
    public bool CanPerformTreatmentActions { get; set; }
    public bool CanBook { get; set; } = true;
    public bool CanCancel { get; set; }

    public DateTime SelectedDate { get; set; } = DateTime.Today;
    public string ActiveTab { get; set; } = "timeline"; // timeline, catalogue, facilities

    public SpaWellnessPulse Pulse { get; set; } = new();

    public List<SpaBookingItemViewModel> Appointments { get; set; } = [];
    public List<SpaRequestItemViewModel> BookingRequests { get; set; } = [];
    public List<InHouseStayPickerItem> InHouseStays { get; set; } = [];
    public List<SpaServiceItemPicker> ServiceCatalogue { get; set; } = [];
    public List<SpaTherapistPicker> Therapists { get; set; } = [];
    public List<SpaTreatmentRoomPicker> TreatmentRooms { get; set; } = [];

    public SpaBookingInputModel BookingInput { get; set; } = new();
    public string? ErrorMessage { get; set; }
    public string? SuccessMessage { get; set; }
}

public class SpaRequestItemViewModel
{
    public int SnapshotId { get; set; }
    public int? CheckInId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string Treatment { get; set; } = string.Empty;
    public string? GuestNotes { get; set; }
    public DateTime ArrivalDate { get; set; }
}

public class SpaWellnessPulse
{
    public int AppointmentsToday { get; set; }
    public int InService { get; set; }
    public int CompletedToday { get; set; }
    public int Upcoming { get; set; }
    public int ActiveTherapists { get; set; }
    public int ActiveTreatmentRooms { get; set; }
    public decimal SpaChargesPosted { get; set; }
}

public class SpaBookingItemViewModel
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public bool IsInHouse => CheckInId.HasValue && CheckInId.Value > 0;

    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;

    public int ServiceItemId { get; set; }
    public string ServiceName { get; set; } = string.Empty;

    public int? TherapistId { get; set; }
    public string TherapistName { get; set; } = string.Empty;

    public int? TreatmentRoomId { get; set; }
    public string TreatmentRoomName { get; set; } = string.Empty;

    public DateTime ScheduledStartTime { get; set; }
    public int DurationMinutes { get; set; }
    public int BufferMinutes { get; set; }
    public DateTime ScheduledEndTime { get; set; }

    public decimal Price { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public string Status { get; set; } = "Requested";
    public bool IsBilledToFolio { get; set; }
    public int? FolioItemId { get; set; }

    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string HandledBy { get; set; } = string.Empty;
}

public class InHouseStayPickerItem
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
}

public class SpaServiceItemPicker
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public int BufferMinutes { get; set; }
    public decimal BasePrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public bool RequiresTreatmentRoom { get; set; }
    public bool IsActive { get; set; }
}

public class SpaTherapistPicker
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Specialization { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int TodayAppointmentsCount { get; set; }
}

public class SpaTreatmentRoomPicker
{
    public int Id { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public string Status { get; set; } = "Active";
    public int TodayAppointmentsCount { get; set; }
}

public class SpaBookingInputModel
{
    public int? EnhancementSnapshotId { get; set; }
    public string GuestType { get; set; } = "InHouse"; // InHouse, WalkIn

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Guest Name is required.")]
    public string GuestName { get; set; } = string.Empty;

    public string MobileNo { get; set; } = string.Empty;

    [Range(1, int.MaxValue, ErrorMessage = "Please select a Treatment.")]
    public int ServiceItemId { get; set; }

    public int? TherapistId { get; set; }
    public int? TreatmentRoomId { get; set; }

    [Required(ErrorMessage = "Date is required.")]
    public DateTime AppointmentDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Start Time is required.")]
    public string StartTime { get; set; } = "10:00";

    public string Notes { get; set; } = string.Empty; // Service Notes / Guest Preferences
}
