namespace Dotnetdashboard.Domain.Realtime;

public static class RealtimeSeverities
{
    public const string Info = "Info";
    public const string Success = "Success";
    public const string Warning = "Warning";
    public const string Critical = "Critical";
}

public static class RealtimeDepartments
{
    public const string All = "all";
    public const string FrontDesk = "frontdesk";
    public const string Housekeeping = "housekeeping";
    public const string Maintenance = "maintenance";
    public const string Kitchen = "kitchen";
    public const string Fnb = "fnb";
    public const string Concierge = "concierge";
    public const string Transport = "transport";
    public const string Accounts = "accounts";
    public const string Manager = "manager";
}

public static class RealtimeEventTypes
{
    public const string RoomReady = "RoomReady";
    public const string RoomCleaningChanged = "RoomCleaningChanged";
    public const string TurnoverRequired = "TurnoverRequired";
    public const string MaintenanceCreated = "MaintenanceCreated";
    public const string MaintenanceResolved = "MaintenanceResolved";
    public const string FoodOrderPlaced = "FoodOrderPlaced";
    public const string FoodOrderReady = "FoodOrderReady";
    public const string FoodOrderDelivered = "FoodOrderDelivered";
    public const string GuestRequestCreated = "GuestRequestCreated";
    public const string GuestRequestCompleted = "GuestRequestCompleted";
    public const string TransportUpdated = "TransportUpdated";
    public const string ValetUpdated = "ValetUpdated";
    public const string LuggageUpdated = "LuggageUpdated";
    public const string WakeUpRetryRequired = "WakeUpRetryRequired";
    public const string LaundryUpdated = "LaundryUpdated";
    public const string SpaUpdated = "SpaUpdated";
    public const string OperationalAttention = "OperationalAttention";
    public const string NightAuditCompleted = "NightAuditCompleted";
    public const string PaymentReceived = "PaymentReceived";
    public const string InvoiceIssued = "InvoiceIssued";
}

public record HotelRealtimeEvent
{
    public string EventId { get; init; } = Guid.NewGuid().ToString("N");
    public int TenantId { get; init; }
    public int PropertyId { get; init; }
    public string EventType { get; init; } = string.Empty;
    public string Department { get; init; } = RealtimeDepartments.All;
    public string Severity { get; init; } = RealtimeSeverities.Info;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string EntityType { get; init; } = string.Empty;
    public string EntityId { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
    public string? ActionUrl { get; init; }
    public bool RequiresAttention { get; init; }
}
