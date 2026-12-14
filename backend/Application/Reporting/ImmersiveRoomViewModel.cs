namespace Dotnetdashboard.Application.Reporting;

public class ImmersiveRoomGuestSummary
{
    public int StayId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public string VipTier { get; set; } = "Standard";
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }
    public string Preferences { get; set; } = string.Empty;
}

public class ImmersiveRoomActiveRequestSummary
{
    public int RequestId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Priority { get; set; } = "Normal";
    public string Status { get; set; } = "New";
    public int MinutesRemaining { get; set; }
    public bool IsOverdue { get; set; }
}

public class ImmersiveRoomFolioSummary
{
    public int? FolioId { get; set; }
    public decimal TotalCharges { get; set; }
    public decimal TotalPayments { get; set; }
    public decimal BalanceDue { get; set; }
    public int UnsettledFoodOrdersCount { get; set; }
}

/// <summary>
/// Authoritative data contract for the future immersive 3D/cinematic room reveal experience.
/// Pure operational state cleanly isolated from Three.js / WebGL rendering pipelines.
/// </summary>
public class ImmersiveRoomViewModel
{
    public int RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string RoomType { get; set; } = "Deluxe";
    public int Floor { get; set; } = 1;
    public string BedType { get; set; } = string.Empty;
    public int MaxOccupancy { get; set; } = 2;
    public int Adults { get; set; } = 2;
    public int Children { get; set; }
    public int ExtraAdultCapacity { get; set; }
    public int? Extension { get; set; }
    public decimal NightlyRate { get; set; }
    public string Amenities { get; set; } = string.Empty;
    public List<string> GalleryImages { get; set; } = new();

    // Authoritative Operational States
    public string OperationalStatus { get; set; } = "Available"; // Available, Occupied, Dirty, Cleaning, Inspected, Maintenance, OutOfService
    public string CleaningStatus { get; set; } = "Clean";
    public bool IsMaintenanceLocked { get; set; } = false;
    public string MaintenanceReason { get; set; } = string.Empty;

    // Active Stay & In-House Guest Details
    public bool HasResidentGuest { get; set; } = false;
    public ImmersiveRoomGuestSummary? Guest { get; set; }

    // Departmental Active Orders & Requests
    public List<ImmersiveRoomActiveRequestSummary> ActiveRequests { get; set; } = new();
    public int PendingFoodOrdersCount { get; set; }
    public int ActiveLaundryOrdersCount { get; set; }
    public int MinibarChargesCount { get; set; }

    // Financial State
    public ImmersiveRoomFolioSummary Folio { get; set; } = new();

    // Staff Permitted Actions
    public List<string> PermittedStaffActions { get; set; } = new(); // e.g. "CheckIn", "CheckOut", "AssignHousekeeper", "OrderRoomService", "LockMaintenance", "ViewBill"
}
