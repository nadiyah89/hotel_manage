namespace Dotnetdashboard.Domain.Reservations;

public sealed class ReservationRefund
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int CaptureId { get; set; }
    public int PropertyId { get; set; }
    public string ProviderOrderId { get; set; } = string.Empty;
    public string ProviderRefundId { get; set; } = string.Empty;
    public string ProviderRefundReference { get; set; } = string.Empty;
    public string RefundArn { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = Requested;
    public string ReviewReason { get; set; } = string.Empty;
    public string RequestedBy { get; set; } = string.Empty;
    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastCheckedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }

    public const string Requested = "Requested";
    public const string Pending = "Pending";
    public const string Success = "Success";
    public const string ReviewRequired = "ReviewRequired";
}
