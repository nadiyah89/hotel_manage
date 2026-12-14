using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dotnetdashboard.Domain.Automation;

/// <summary>
/// Authoritative event types emitted by SharannOS domain operations.
/// </summary>
public static class AutomationEventTypes
{
    public const string ReservationCreated = "ReservationCreated";
    public const string ReservationConfirmed = "ReservationConfirmed";
    public const string ReservationModified = "ReservationModified";
    public const string ReservationCancelled = "ReservationCancelled";

    public const string PreArrivalDue = "PreArrivalDue";
    public const string GuestCheckedIn = "GuestCheckedIn";
    public const string RoomAssigned = "RoomAssigned";
    public const string RoomChanged = "RoomChanged";

    public const string ServiceRequestCreated = "ServiceRequestCreated";
    public const string ServiceRequestCompleted = "ServiceRequestCompleted";

    public const string FoodOrderPlaced = "FoodOrderPlaced";
    public const string FoodOrderReady = "FoodOrderReady";
    public const string FoodOrderDelivered = "FoodOrderDelivered";

    public const string LaundryRequestCreated = "LaundryRequestCreated";
    public const string LaundryCompleted = "LaundryCompleted";

    public const string SpaBookingScheduled = "SpaBookingScheduled";
    public const string SpaCompleted = "SpaCompleted";

    public const string HousekeepingRequested = "HousekeepingRequested";
    public const string RoomReady = "RoomReady";

    public const string TransportScheduled = "TransportScheduled";
    public const string DriverAssigned = "DriverAssigned";
    public const string VehicleDispatched = "VehicleDispatched";

    public const string PaymentReceived = "PaymentReceived";
    public const string PaymentFailed = "PaymentFailed";

    public const string InvoiceIssued = "InvoiceIssued";
    public const string ReceiptIssued = "ReceiptIssued";

    public const string CheckOutCompleted = "CheckOutCompleted";

    public const string SupplierInvoiceRecorded = "SupplierInvoiceRecorded";
    public const string SupplierPaymentDue = "SupplierPaymentDue";

    public const string NightAuditCompleted = "NightAuditCompleted";
}

public static class AutomationChannels
{
    public const string Email = "Email";
    public const string WhatsApp = "WhatsApp";
    public const string InApp = "InApp";
}

public static class DeliveryStatus
{
    public const string Queued = "Queued";
    public const string Processing = "Processing";
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Retrying = "Retrying";
    public const string Cancelled = "Cancelled";
    public const string Skipped = "Skipped";
}

public static class DocumentTypes
{
    public const string BookingConfirmation = "BookingConfirmation";
    public const string RegistrationSummary = "RegistrationSummary";
    public const string TaxInvoice = "TaxInvoice";
    public const string PaymentReceipt = "PaymentReceipt";
    public const string FolioStatement = "FolioStatement";
    public const string SupplierProcurementRecord = "SupplierProcurementRecord";
    public const string FoodOrderReceipt = "FoodOrderReceipt";
    public const string LaundryBill = "LaundryBill";
    public const string TransportBill = "TransportBill";
    public const string NightAuditSummary = "NightAuditSummary";
}

/// <summary>
/// A business event published by an operational or financial component.
/// </summary>
public class AutomationEvent
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(100)]
    public string EventType { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string EntityName { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string EntityId { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string CorrelationId { get; set; } = Guid.NewGuid().ToString("N");

    [MaxLength(100)]
    public string EmittedBy { get; set; } = "System";

    public bool IsProcessed { get; set; } = false;
    public DateTime? ProcessedAt { get; set; }
}

/// <summary>
/// Rule mapping a business event type to communication channels and templates.
/// </summary>
public class AutomationRule
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string EventType { get; set; } = string.Empty;

    public bool EmailEnabled { get; set; } = true;
    public bool WhatsAppEnabled { get; set; } = false;
    public bool InAppEnabled { get; set; } = true;

    [MaxLength(100)]
    public string TemplateKey { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? DocumentTypeToAttach { get; set; }

    public bool IsActive { get; set; } = true;

    public int SendDelayMinutes { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Tracks execution of an automation rule for a specific event.
/// </summary>
public class AutomationExecution
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;
    public int EventId { get; set; }
    public int RuleId { get; set; }

    [Required]
    [MaxLength(200)]
    public string IdempotencyKey { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string Status { get; set; } = DeliveryStatus.Queued;

    public DateTime TriggeredAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    public string? ErrorMessage { get; set; }

    public AutomationEvent? Event { get; set; }
    public AutomationRule? Rule { get; set; }
    public ICollection<CommunicationMessage> Messages { get; set; } = new List<CommunicationMessage>();
}

/// <summary>
/// Prepared outbound communication message for an authorized channel.
/// </summary>
public class CommunicationMessage
{
    public int Id { get; set; }
    public int? ExecutionId { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(50)]
    public string Channel { get; set; } = AutomationChannels.Email;

    [Required]
    [MaxLength(200)]
    public string Recipient { get; set; } = string.Empty;

    [MaxLength(150)]
    public string RecipientName { get; set; } = string.Empty;

    [MaxLength(250)]
    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string? PayloadJson { get; set; }

    [Required]
    [MaxLength(50)]
    public string Status { get; set; } = DeliveryStatus.Queued;

    [MaxLength(150)]
    public string? ProviderMessageId { get; set; }

    public string? ProviderResponse { get; set; }

    public int RetryCount { get; set; } = 0;
    public int MaxRetries { get; set; } = 3;

    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int? DocumentArtifactId { get; set; }
    public DocumentArtifact? DocumentArtifact { get; set; }

    public AutomationExecution? Execution { get; set; }
    public ICollection<DeliveryAttempt> Attempts { get; set; } = new List<DeliveryAttempt>();
}

/// <summary>
/// Authoritative generated immutable document record.
/// </summary>
public class DocumentArtifact
{
    public int Id { get; set; }
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(100)]
    public string DocumentType { get; set; } = DocumentTypes.TaxInvoice;

    [Required]
    [MaxLength(100)]
    public string DocumentNumber { get; set; } = string.Empty;

    [MaxLength(100)]
    public string EntityName { get; set; } = string.Empty;

    [MaxLength(100)]
    public string EntityId { get; set; } = string.Empty;

    public int? CheckInId { get; set; }

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string FileName { get; set; } = string.Empty;

    [MaxLength(100)]
    public string ContentType { get; set; } = "text/html";

    public string HtmlContent { get; set; } = string.Empty;

    public byte[]? BinaryData { get; set; }

    [Required]
    [MaxLength(100)]
    public string SecureToken { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string GeneratedBy { get; set; } = "AutomationEngine";

    public bool IsVoided { get; set; } = false;
    public DateTime? VoidedAt { get; set; }
}

/// <summary>
/// Individual attempt log for delivering a communication message.
/// </summary>
public class DeliveryAttempt
{
    public int Id { get; set; }
    public int CommunicationMessageId { get; set; }

    [Required]
    [MaxLength(50)]
    public string Channel { get; set; } = AutomationChannels.Email;

    public int AttemptNumber { get; set; } = 1;
    public DateTime AttemptedAt { get; set; } = DateTime.UtcNow;

    [Required]
    [MaxLength(50)]
    public string Status { get; set; } = DeliveryStatus.Sent;

    public string? ProviderResponse { get; set; }
    public string? ErrorMessage { get; set; }
    public int DurationMs { get; set; } = 0;

    public CommunicationMessage? CommunicationMessage { get; set; }
}
