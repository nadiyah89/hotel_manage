using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.ViewModels.Booking;

public sealed class ReservationAmendmentQuotePage
{
    public int BookingId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public int RoomCategoryId { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }
    public List<RoomCategory> Categories { get; set; } = [];
    public ReservationAmendmentQuote? Quote { get; set; }
    public ReservationAmendmentRequest? PendingRequest { get; set; }
    public string? Error { get; set; }
}
