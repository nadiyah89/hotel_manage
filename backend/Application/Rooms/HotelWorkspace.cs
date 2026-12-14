using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.Application.Rooms;

public class HotelWorkspace
{
    public string PropertyName { get; set; } = "SharannOS";
    public List<Room> Rooms { get; set; } = new();
    public List<CheckIn> Stays { get; set; } = new();
    public List<GuestBooking> Reservations { get; set; } = new();
    public List<FoodOrder> Orders { get; set; } = new();
    public List<FoodItem> Menu { get; set; } = new();
    public List<RoomOperation> Operations { get; set; } = new();
    public List<StayPayment> Payments { get; set; } = new();
    public List<StayDeparture> Departures { get; set; } = new();
    public List<ApplicationUsers> Staff { get; set; } = new();
    public DateTime Today => DateTime.Today;
    public bool IsDeparted(int id) => Departures.Any(d => d.CheckInId == id);
    public CheckIn? CurrentStay(int roomId) => Stays.FirstOrDefault(s => s.RoomId == roomId && s.CheckInDate.Date <= Today && !IsDeparted(s.Id));
    public decimal Balance(CheckIn s) => Math.Max(0, s.TotalAmount - s.AdvancePaid - Payments.Where(p => p.CheckInId == s.Id).Sum(p => p.Amount));
    public string State(int roomId) => CurrentStay(roomId) != null ? "Occupied" : Operations.FirstOrDefault(o => o.RoomId == roomId)?.CleaningStatus ?? "Uninspected";
    public int Occupied => Rooms.Count(r => CurrentStay(r.ID) != null);
    public int Occupancy => Rooms.Count == 0 ? 0 : (int)Math.Round(100m * Occupied / Rooms.Count);
    public int Available => Rooms.Count(r => State(r.ID) is "Clean" or "Inspected");
    public IEnumerable<GuestBooking> Arrivals => Reservations.Where(r => r.CheckInDate.Date == Today && r.Status is "Pending" or "Confirmed");
    public IEnumerable<CheckIn> DueOut => Stays.Where(s => s.CheckOutDate.Date <= Today && !IsDeparted(s.Id));
}
