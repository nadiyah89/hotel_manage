using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dotnetdashboard.Domain.Realtime;

public class StaffNotification
{
    [Key]
    public int Id { get; set; }

    public int TenantId { get; set; }

    public int PropertyId { get; set; }

    [Required]
    [MaxLength(100)]
    public string EventId { get; set; } = string.Empty;

    [MaxLength(50)]
    public string Category { get; set; } = string.Empty;

    [MaxLength(50)]
    public string Department { get; set; } = RealtimeDepartments.All;

    [MaxLength(30)]
    public string Severity { get; set; } = RealtimeSeverities.Info;

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(500)]
    public string Message { get; set; } = string.Empty;

    [MaxLength(100)]
    public string EntityType { get; set; } = string.Empty;

    [MaxLength(100)]
    public string EntityId { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? ActionUrl { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ExpiresAtUtc { get; set; }

    public bool IsResolved { get; set; }

    public ICollection<StaffNotificationReceipt> Receipts { get; set; } = new List<StaffNotificationReceipt>();
}

public class StaffNotificationReceipt
{
    [Key]
    public int Id { get; set; }

    public int NotificationId { get; set; }

    [ForeignKey(nameof(NotificationId))]
    public StaffNotification? Notification { get; set; }

    [Required]
    [MaxLength(100)]
    public string UserId { get; set; } = string.Empty;

    public DateTime ReadAtUtc { get; set; } = DateTime.UtcNow;
}
