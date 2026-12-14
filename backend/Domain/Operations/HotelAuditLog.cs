using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Persistent audit record for all commercial, financial, and operational mutations across SharannOS.
/// </summary>
public class HotelAuditLog
{
    [Key]
    public long Id { get; set; }

    [Required]
    [MaxLength(50)]
    public string EntityName { get; set; } = string.Empty; // e.g. Folio, FolioItem, StayPayment, Invoice, HousekeepingTask

    [Required]
    [MaxLength(100)]
    public string EntityId { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string Action { get; set; } = string.Empty; // e.g. PostCharge, VoidCharge, RecordPayment, CheckOut, GenerateInvoice

    [Required]
    [MaxLength(100)]
    public string Actor { get; set; } = "System";

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    public string DetailsJson { get; set; } = "{}";

    [MaxLength(50)]
    public string? IpAddress { get; set; }

    [MaxLength(50)]
    public string Channel { get; set; } = "WebAdmin";
}

public static class AuditChannel
{
    public const string WebAdmin = "WebAdmin";
    public const string ManagerApp = "ManagerApp";
    public const string OwnerApp = "OwnerApp";
    public const string GuestWeb = "GuestWeb";
    public const string APIIntegration = "APIIntegration";
}

public static class HotelAuditActions
{
    public const string FolioCreated = "FolioCreated";
    public const string FolioClosed = "FolioClosed";
    public const string ChargePosted = "ChargePosted";
    public const string ChargeVoided = "ChargeVoided";
    public const string DiscountApplied = "DiscountApplied";
    public const string AdjustmentPosted = "AdjustmentPosted";
    public const string PaymentRecorded = "PaymentRecorded";
    public const string PaymentRefunded = "PaymentRefunded";
    public const string FoodOrderChargedToRoom = "FoodOrderChargedToRoom";
    public const string InvoiceGenerated = "InvoiceGenerated";
    public const string CheckIn = "CheckIn";
    public const string CheckOut = "CheckOut";
    public const string HousekeepingAssigned = "HousekeepingAssigned";
    public const string HousekeepingCompleted = "HousekeepingCompleted";
    public const string RoomInspected = "RoomInspected";
    public const string MaintenanceTransition = "MaintenanceTransition";
    public const string SupplierInvoiceCreated = "SupplierInvoiceCreated";
    public const string PropertyConfigured = "PropertyConfigured";
    public const string PropertyActivated = "PropertyActivated";
    public const string PropertySuspended = "PropertySuspended";
    public const string PropertyInventoryUpdated = "PropertyInventoryUpdated";
}
