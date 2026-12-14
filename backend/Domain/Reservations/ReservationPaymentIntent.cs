namespace Dotnetdashboard.Domain.Reservations;

public sealed class ReservationPaymentIntent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string InventoryHoldId { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string ProviderOrderId { get; set; } = string.Empty;
    public string ProviderAccountId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public string SubmissionJson { get; set; } = string.Empty;
    public string PaymentSessionId { get; set; } = string.Empty;
    public string Status { get; set; } = Created;
    public int? GuestBookingId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public const string Created = "Created";
    public const string Ready = "Ready";
    public const string Paid = "Paid";
    public const string ReviewRequired = "ReviewRequired";
}

public sealed class ReservationPaymentCapture
{
    public int Id { get; set; }
    public string PaymentIntentId { get; set; } = string.Empty;
    public string ProviderPaymentId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
    public string Status { get; set; } = NeedsReview;
    public int? GuestBookingId { get; set; }
    public string ReviewReason { get; set; } = string.Empty;
    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;

    public const string Applied = "Applied";
    public const string NeedsReview = "NeedsReview";
    public const string Refunded = "Refunded";
}
