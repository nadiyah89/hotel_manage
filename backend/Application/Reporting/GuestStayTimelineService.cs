using Dotnetdashboard.Data;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting;

public class StayTimelineEvent
{
    public DateTime Timestamp { get; set; }
    public string Category { get; set; } = string.Empty; // FrontDesk, Dining, Housekeeping, Concierge, Billing, etc.
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Actor { get; set; } = "Staff";
    public string Status { get; set; } = "Completed";
    public decimal? FinancialAmount { get; set; }
}

public class StayTimelineReport
{
    public int StayId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public bool IsDeparted { get; set; }
    public List<StayTimelineEvent> Events { get; set; } = new();
}

/// <summary>
/// Authoritative service that aggregates and chronologically reconstructs the full narrative of a guest stay.
/// </summary>
public class GuestStayTimelineService(ApplicationDbContext db)
{
    public async Task<StayTimelineReport?> BuildTimelineAsync(int stayId)
    {
        var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stayId);
        if (stay == null) return null;

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == stay.RoomId);
        var departure = await db.StayDepartures.AsNoTracking().FirstOrDefaultAsync(d => d.CheckInId == stayId);

        var report = new StayTimelineReport
        {
            StayId = stay.Id,
            GuestName = stay.GuestName,
            RoomName = room?.Name ?? $"Room #{stay.RoomId}",
            CheckInDate = stay.CheckInDate,
            CheckOutDate = stay.CheckOutDate,
            IsDeparted = departure != null
        };

        var events = new List<StayTimelineEvent>();

        // 1. Check-In Event
        events.Add(new StayTimelineEvent
        {
            Timestamp = stay.CreatedAt,
            Category = "FrontDesk",
            Title = "Guest Checked In",
            Description = $"Guest arrived and occupied {report.RoomName}. Advance paid: {stay.AdvancePaid:C}.",
            Actor = "FrontDesk",
            Status = "Completed",
            FinancialAmount = stay.TotalAmount
        });

        // 2. Linked Booking / Reservation Event
        var booking = await db.GuestBookings.AsNoTracking()
            .FirstOrDefaultAsync(b => b.RoomId == stay.RoomId && b.CheckInDate.Date == stay.CheckInDate.Date);
        if (booking != null)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = booking.CreatedAt,
                Category = "Reservation",
                Title = "Reservation Created",
                Description = $"Booking #{booking.Id} confirmed for {booking.Adults} adults, {booking.Children} children.",
                Actor = "Guest/Agent",
                Status = booking.Status
            });
        }

        // 3. Luggage operations
        var luggageRecords = await db.LuggageRecords.AsNoTracking()
            .Where(l => l.CheckInId == stayId || (l.RoomId == stay.RoomId && l.CreatedAt >= stay.CreatedAt))
            .ToListAsync();
        foreach (var lug in luggageRecords)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = lug.CreatedAt,
                Category = "BellDesk",
                Title = $"Luggage: {lug.OperationType}",
                Description = $"Tag {lug.TagReference} ({lug.BagCount} bags) - Status: {lug.Status}.",
                Actor = lug.AssignedStaff,
                Status = lug.Status
            });
        }

        // 4. Guest Service Requests
        var requests = await db.GuestServiceRequests.AsNoTracking()
            .Where(r => r.CheckInId == stayId || (r.RoomId == stay.RoomId && r.CreatedAt >= stay.CreatedAt))
            .ToListAsync();
        foreach (var req in requests)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = req.CreatedAt,
                Category = "GuestRequest",
                Title = $"Request: {req.Category}",
                Description = $"{req.Description} (Priority: {req.Priority}) - Status: {req.Status}.",
                Actor = req.AssignedTo,
                Status = req.Status
            });
        }

        // 5. Room Service / Dining Orders
        var foodOrders = await db.FoodOrders.Include(o => o.Items).AsNoTracking()
            .Where(o => o.RoomId == stay.RoomId && o.CreatedAt >= stay.CheckInDate.Date)
            .ToListAsync();
        foreach (var order in foodOrders)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = order.CreatedAt,
                Category = "Dining",
                Title = $"Room Service #{order.Id}",
                Description = $"Dining order for {order.TotalAmount:C} ({order.Status}, {order.PaymentStatus}).",
                Actor = "Kitchen",
                Status = order.Status,
                FinancialAmount = order.TotalAmount
            });
        }

        // 6. Laundry Orders
        var laundryOrders = await db.LaundryOrders.AsNoTracking()
            .Where(l => l.CheckInId == stayId)
            .ToListAsync();
        foreach (var lnd in laundryOrders)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = lnd.CreatedAt,
                Category = "Laundry",
                Title = $"Laundry Order #{lnd.Id}",
                Description = $"{lnd.ItemCount} items ({lnd.ServiceType}) - Total: {lnd.TotalAmount:C}.",
                Actor = lnd.ProcessedBy,
                Status = lnd.Status,
                FinancialAmount = lnd.TotalAmount
            });
        }

        // 7. Minibar Consumptions
        var minibarItems = await db.MinibarConsumptions.AsNoTracking()
            .Where(m => m.CheckInId == stayId)
            .ToListAsync();
        foreach (var mb in minibarItems)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = mb.PostedAt,
                Category = "Minibar",
                Title = $"Minibar: {mb.Quantity}x {mb.ItemName}",
                Description = $"Consumed from room minibar. Total: {mb.TotalAmount:C}.",
                Actor = mb.RecordedBy,
                Status = "Posted",
                FinancialAmount = mb.TotalAmount
            });
        }

        // 8. Concierge Requests
        var conciergeItems = await db.ConciergeRequests.AsNoTracking()
            .Where(c => c.StayId == stayId || (c.RoomId == stay.RoomId && c.CreatedAt >= stay.CreatedAt))
            .ToListAsync();
        foreach (var c in conciergeItems)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = c.CreatedAt,
                Category = "Concierge",
                Title = $"Concierge: {c.Category}",
                Description = $"{c.Description} - Owner: {c.ConciergeOwner} ({c.Status}).",
                Actor = c.ConciergeOwner,
                Status = c.Status
            });
        }

        // 9. Complaints & Service Recovery
        var complaints = await db.GuestComplaints.AsNoTracking()
            .Where(c => c.CheckInId == stayId || (c.RoomId == stay.RoomId && c.CreatedAt >= stay.CreatedAt))
            .ToListAsync();
        foreach (var cmp in complaints)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = cmp.CreatedAt,
                Category = "ServiceRecovery",
                Title = $"Complaint: {cmp.Severity} ({cmp.Department})",
                Description = $"{cmp.IssueDescription}. Resolution: {cmp.ResolutionNotes} (Comp: {cmp.CompensationAmount:C}).",
                Actor = cmp.Owner,
                Status = cmp.Status,
                FinancialAmount = cmp.CompensationAmount > 0 ? -cmp.CompensationAmount : null
            });
        }

        // 10. Folio Payments & Settlements
        var payments = await db.StayPayments.AsNoTracking()
            .Where(p => p.CheckInId == stayId)
            .ToListAsync();
        foreach (var pay in payments)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = pay.CreatedAt,
                Category = "Billing",
                Title = $"Payment: {pay.Method}",
                Description = $"Payment of {pay.Amount:C} received ({pay.Status}, Ref: {pay.Reference}).",
                Actor = pay.RecordedBy,
                Status = pay.Status,
                FinancialAmount = pay.Amount
            });
        }

        // 11. Invoice Generation
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.CheckInId == stayId);
        if (invoice != null)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = invoice.IssuedAt,
                Category = "Billing",
                Title = $"Invoice Issued: {invoice.InvoiceNumber}",
                Description = $"Final tax invoice generated. Total: {invoice.GrandTotal:C}, Balance Due: {invoice.BalanceDue:C}.",
                Actor = invoice.IssuedBy,
                Status = invoice.Status,
                FinancialAmount = invoice.GrandTotal
            });
        }

        // 12. Departure / Checkout Event
        if (departure != null)
        {
            events.Add(new StayTimelineEvent
            {
                Timestamp = departure.DepartedAt,
                Category = "FrontDesk",
                Title = "Guest Checked Out",
                Description = $"Checkout completed by {departure.RecordedBy}. Room transitioned to Dirty.",
                Actor = departure.RecordedBy,
                Status = "Departed"
            });
        }

        report.Events = events.OrderBy(e => e.Timestamp).ToList();
        return report;
    }
}
