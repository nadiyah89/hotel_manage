using Dotnetdashboard.Domain.Reservations;

namespace Dotnetdashboard.ViewModels.Finance;

public sealed record ReservationAmendmentReviewRow(
    ReservationAmendmentRequest Request,
    string GuestName,
    string CategoryName,
    DateTime CheckInDate,
    DateTime CheckOutDate,
    bool QuoteReadable,
    string? ReviewWarning,
    bool HasAddOns,
    ReservationRefund? Refund);
