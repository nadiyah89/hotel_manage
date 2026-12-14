using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

public class OperationalAttentionItem
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(80)]
    public string IdempotencyKey { get; set; } = string.Empty;

    [Required]
    [MaxLength(60)]
    public string Kind { get; set; } = OperationalAttentionKind.ServiceSla;

    [Required]
    [MaxLength(60)]
    public string Department { get; set; } = "FrontDesk";

    [Required]
    [MaxLength(30)]
    public string Severity { get; set; } = OperationalAttentionSeverity.Normal;

    [Required]
    [MaxLength(40)]
    public string Status { get; set; } = OperationalAttentionStatus.Open;

    [Required]
    [MaxLength(80)]
    public string EntityName { get; set; } = string.Empty;

    [Required]
    [MaxLength(80)]
    public string EntityId { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;

    [MaxLength(500)]
    public string RecommendedAction { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DueAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

public static class OperationalAttentionKind
{
    public const string ArrivalReadiness = "ArrivalReadiness";
    public const string ServiceSla = "ServiceSla";
    public const string TransportAssignment = "TransportAssignment";
    public const string HousekeepingTurnover = "HousekeepingTurnover";
    public const string LaundryCollection = "LaundryCollection";
    public const string LaundryDelivery = "LaundryDelivery";
    public const string SupplierDue = "SupplierDue";
    public const string NightAuditReadiness = "NightAuditReadiness";
    public const string WakeUpUnresolved = "WakeUpUnresolved";
    public const string DiningKitchenSla = "DiningKitchenSla";
    public const string DiningReadyAtPass = "DiningReadyAtPass";
    public const string DiningRunnerDelivery = "DiningRunnerDelivery";
    public const string DiningTrayClearance = "DiningTrayClearance";
    public const string DepartureReadiness = "DepartureReadiness";
    public const string MaintenanceBlocker = "MaintenanceBlocker";
}

public static class OperationalAttentionSeverity
{
    public const string Normal = "Normal";
    public const string High = "High";
    public const string Critical = "Critical";
}

public static class OperationalAttentionStatus
{
    public const string Open = "Open";
    public const string Resolved = "Resolved";
}
