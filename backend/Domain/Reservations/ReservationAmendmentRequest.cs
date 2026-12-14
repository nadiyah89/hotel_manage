namespace Dotnetdashboard.Domain.Reservations;

public sealed class ReservationAmendmentRequest
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int PropertyId { get; set; }
    public int BookingId { get; set; }
    public int CaptureId { get; set; }
    public string OriginalQuoteJson { get; set; } = string.Empty;
    public string ProposedQuoteJson { get; set; } = string.Empty;
    public decimal OriginalTotal { get; set; }
    public decimal ProposedTotal { get; set; }
    public string Status { get; set; } = PendingFinance;
    public string RequestedBy { get; set; } = string.Empty;
    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public string ReviewNote { get; set; } = string.Empty;
    public string ReviewedBy { get; set; } = string.Empty;
    public DateTime? ReviewedAtUtc { get; set; }

    public const string PendingFinance = "PendingFinance";
    public const string RefundPending = "RefundPending";
    public const string RefundReviewRequired = "RefundReviewRequired";
    public const string TopUpPending = "TopUpPending";
    public const string TopUpReviewRequired = "TopUpReviewRequired";
    public const string Applied = "Applied";
    public const string Declined = "Declined";
    public const string Superseded = "Superseded";
}
