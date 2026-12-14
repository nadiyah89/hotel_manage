using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

public class RoomOperation
{
    [Key] public int RoomId { get; set; }
    [MaxLength(30)] public string CleaningStatus { get; set; } = "Uninspected";
    [MaxLength(120)] public string AssignedTo { get; set; } = "";
    [MaxLength(500)] public string Notes { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = "";
}

public class StayPayment
{
    public int Id { get; set; }
    public int CheckInId { get; set; }
    public int? FolioId { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(40)] public string Method { get; set; } = "Cash";
    [MaxLength(150)] public string Reference { get; set; } = "";
    [MaxLength(30)] public string Status { get; set; } = "Settled";
    [MaxLength(100)] public string? IdempotencyKey { get; set; }
    [MaxLength(300)] public string? Notes { get; set; }
    public string RecordedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SettledAt { get; set; } = DateTime.UtcNow;
}

public class StayDeparture
{
    [Key] public int CheckInId { get; set; }
    public DateTime DepartedAt { get; set; } = DateTime.UtcNow;
    public string RecordedBy { get; set; } = "";
}
