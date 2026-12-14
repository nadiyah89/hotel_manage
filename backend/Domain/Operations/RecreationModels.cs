using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

public class RecreationFacility
{
    public int Id { get; set; }
    [Required] public string FacilityName { get; set; } = string.Empty;
    public string OpeningTime { get; set; } = "06:00";
    public string ClosingTime { get; set; } = "22:00";
    public string Status { get; set; } = "Open"; // Open, Maintenance, Closed
    public string MaintenanceReason { get; set; } = string.Empty;
    public int Capacity { get; set; } = 30;
    public int CurrentOccupancy { get; set; } = 0;
}

public class PoolPass
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    [Required] public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string PassType { get; set; } = "ResidentGuest"; // ResidentGuest, VisitorDayPass
    public int GuestCount { get; set; } = 1;
    public string LockersAssigned { get; set; } = string.Empty;
    public int TowelsIssued { get; set; } = 1;
    public decimal FeeAmount { get; set; } = 0m;
    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
}

public class BusinessCenterBooking
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    [Required] public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string ServiceType { get; set; } = "PrivatePod"; // PrivatePod, ConferencePod, PrintingScanning, Secretarial
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public decimal FeeAmount { get; set; } = 0m;
    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public string Status { get; set; } = "Confirmed"; // Confirmed, Completed, Cancelled
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
