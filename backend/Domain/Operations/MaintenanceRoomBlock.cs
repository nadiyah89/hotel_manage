using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

public sealed class MaintenanceRoomBlock
{
    public int Id { get; set; }
    public int HousekeepingTaskId { get; set; }
    public int PropertyId { get; set; }
    public int RoomId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    [MaxLength(100)] public string? ApprovedBy { get; set; }
    [MaxLength(100)] public string? ReleasedBy { get; set; }
}
