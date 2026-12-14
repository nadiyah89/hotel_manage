namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoQrContext(string Code, string Context, DemoProperty Property,
    string? BookingId, bool InStayServicesAvailable,
    string Label = "SIMULATED QR CONTEXT — DEMO ONLY; CODE IS NOT PROOF OF STAY OWNERSHIP");

public sealed partial class DemoWorkspace
{
    public DemoQrContext QrContext(string customer, string code, string? bookingId)
    {
        lock (gate)
        {
            var normalized = code.Trim().ToUpperInvariant();
            var context = normalized switch
            {
                "DEMO-HOTEL" => "Hotel information and booking",
                "DEMO-VENUE" => "Dining venue",
                "DEMO-TABLE-4" => "Dining table",
                "DEMO-ROOM-101" => "Room services",
                _ => throw new DemoFault(404, "qr", "This Demo QR context is unavailable.")
            };
            var property = Properties().Single(p => p.Id == DemoSessions.StaffProperty);
            DemoBookingRecord? booking = null;
            if (!string.IsNullOrWhiteSpace(bookingId))
            {
                booking = Owned(customer, bookingId);
                if (booking.Stay.PropertyId != property.Id)
                    throw new DemoFault(404, "booking", "This Demo booking is not at the selected property.");
            }
            if (normalized == "DEMO-ROOM-101" &&
                (booking?.Status != "Checked in" || !booking.AssignedRooms.Contains("DEMO-ROOM-101")))
                throw new DemoFault(403, "qr", "Room services require an owned, checked-in booking assigned to this Demo room.");
            return new DemoQrContext(normalized, context, property, booking?.Id,
                booking?.Status == "Checked in");
        }
    }
}
