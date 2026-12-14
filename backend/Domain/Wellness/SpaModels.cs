using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Wellness;

public class SpaTreatmentRoom
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string RoomName { get; set; } = string.Empty;
    public int Capacity { get; set; } = 1;
    public string Status { get; set; } = "Active"; // Active, Maintenance
}

public class SpaTherapist
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string Name { get; set; } = string.Empty;
    public string Specialization { get; set; } = "General"; // Massage, Facial, Ayurveda, Hydrotherapy
    public bool IsActive { get; set; } = true;
}

public class SpaServiceItem
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Massage"; // Massage, Facial, BodyScrub, Ayurveda
    public int DurationMinutes { get; set; } = 60;
    public int BufferMinutes { get; set; } = 15;
    public decimal Price { get; set; }
    public bool RequiresTreatmentRoom { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public class SpaBooking
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required] public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;

    public int ServiceItemId { get; set; }
    public string ServiceName { get; set; } = string.Empty;

    public int? TherapistId { get; set; }
    public string TherapistName { get; set; } = string.Empty;

    public int? TreatmentRoomId { get; set; }
    public string TreatmentRoomName { get; set; } = string.Empty;

    public DateTime ScheduledStartTime { get; set; }
    public int DurationMinutes { get; set; } = 60;
    public int BufferMinutes { get; set; } = 15;
    public DateTime ScheduledEndTime { get; set; }

    public decimal Price { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public string Status { get; set; } = "Requested";
    // Requested, Confirmed, CheckedIn, InService, Completed, Cancelled, NoShow

    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string HandledBy { get; set; } = "SpaReception";
}

public class SalonServiceItem
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    [Required] public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Haircare"; // Haircare, Styling, ManicurePedicure, Grooming
    public int DurationMinutes { get; set; } = 45;
    public int BufferMinutes { get; set; } = 10;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SalonBooking
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required] public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;

    public int ServiceItemId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string StylistName { get; set; } = string.Empty;

    public DateTime ScheduledStartTime { get; set; }
    public int DurationMinutes { get; set; } = 45;
    public int BufferMinutes { get; set; } = 10;
    public DateTime ScheduledEndTime { get; set; }

    public decimal Price { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public string Status { get; set; } = "Requested";
    // Requested, Confirmed, InService, Completed, Cancelled, NoShow

    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string HandledBy { get; set; } = "SalonStaff";
}
