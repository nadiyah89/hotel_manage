using Dotnetdashboard.Application.Tax;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoCategory(string Id, string PropertyId, string Name, int Adults, int Children,
    long NightlyPaise, string[] RoomIds);
public sealed record DemoProperty(string Id, string OrganizationId, string Name, string City, string Address,
    string Description, string[] Facilities, string[] Images, DemoCategory[] Rooms);
public sealed record DemoStayInput(string PropertyId, string CategoryId, DateOnly CheckIn, DateOnly CheckOut,
    int Rooms = 1, int Adults = 1, int Children = 0, string GuestName = "", string Phone = "",
    string Email = "", string Requests = "");
public sealed record DemoPrice(long Subtotal, long Tax, long Total, string Label = "Explicit DEMO tariff; tax 0% for simulation only; no production tax determination");
public sealed record DemoScenarioOptions(bool AllowCancellation = true)
{
    public string CancellationTerms => AllowCancellation ? "DEMO rule: pending or confirmed bookings may be cancelled with a reason. No automatic refund. Not production policy." : "Demo customer cancellation disabled by the scenario configuration. No automatic refund.";
}
public sealed record DemoQuoteRecord(string Id, string Customer, DemoStayInput Stay, DemoPrice Price, DateTimeOffset Expires, string CancellationTerms = "");
public sealed record DemoHoldRecord(string Id, string QuoteId, string Customer, DateTimeOffset Expires);
public sealed record DemoFolioLine(string Key, string Description, long Amount, DateTimeOffset? CreatedAtUtc = null);
public sealed record DemoNoticeRecord(string Id, string BookingId, string Title, string Body, bool IsRead);
public sealed record DemoCheckInEligibility(bool IsRoomReady, bool CanCheckIn, string RoomCleanliness);
public sealed record DemoBookingRecord(string Id, string Customer, DemoStayInput Stay, DemoPrice Price,
    string PaymentMethod, string Status, string Payment, DateTimeOffset Expires, string[] AssignedRooms,
    DemoFolioLine[] Charges, DemoFolioLine[] Payments, string[] History, string CancellationTerms = "",
    string BoardPlan = "EP", string Source = "DirectWeb")
{
    public long Balance => Price.Total + Charges.Sum(x => x.Amount) - Payments.Sum(x => x.Amount);
    public string Label => "DEMO — NO REAL RESERVATION, MONEY OR TAX INVOICE";
}
public sealed class DemoFault(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

// Read/write contracts stay outside EF and are shared by the customer and dashboard adapters.
public interface IDemoBookingLifecycle
{
    DemoProperty[] Properties();
    int Availability(DemoStayInput stay);
    DemoQuoteRecord Quote(string customer, DemoStayInput stay);
    DemoHoldRecord Hold(string customer, string quoteId, string key);
    void ReleaseHold(string customer, string holdId);
    DemoBookingRecord Submit(string customer, string holdId, string paymentMethod);
    DemoBookingRecord StaffCreate(string property, DemoStayInput stay, string? roomId, bool confirmed);
    DemoBookingRecord StaffEdit(string property, string id, DemoStayInput stay, string? roomId, string boardPlan);
    DemoCheckInEligibility CheckInEligibility(string property, string id);
    string[] CandidateRooms(DemoStayInput stay);
    DemoBookingRecord StaffCheckIn(string property, string id, string roomId);
    DemoBookingRecord[] MyBookings(string customer);
    DemoBookingRecord Owned(string customer, string id);
    DemoBookingRecord Cancel(string customer, string id, string reason);
    DemoBookingRecord Simulate(string customer, string id, string outcome);
    DemoBookingRecord[] Reservations(string property);
    DemoBookingRecord StaffOperation(string property, string id, string operation, string[] rooms, string key, long amount, string description);
    DemoBookingRecord PostServiceCharge(string property, string id, string service, int quantity, string key);
    DemoNoticeRecord[] Notifications(string customer);
    void MarkNotificationRead(string customer, string id);
    DemoRoomState[] RoomStates(string property);
    DemoRoomState TransitionRoomState(string property, string roomId, string next, string? note);
    int NumericKey(string demoId);
    string? ResolveBookingId(int numericKey);
    string? ResolveRoomId(int numericKey);
    DateOnly Today();
}

public sealed partial class DemoWorkspace : IDemoBookingLifecycle
{
    // Explicit illustrative scenario, not production policy. No external providers or EF services.
    public const int MaximumDemoNights = 31;
    public static readonly TimeSpan HoldLifetime = TimeSpan.FromMinutes(10); // existing hold duration
    private readonly TimeProvider clock;
    private readonly DemoScenarioOptions scenario;
    public DemoWorkspace(TimeProvider? clock = null, DemoScenarioOptions? scenario = null)
    { this.clock = clock ?? TimeProvider.System; this.scenario = scenario ?? new(); }
    private readonly Dictionary<string, DemoQuoteRecord> quotes = new();
    private readonly Dictionary<string, DemoHoldRecord> holds = new();
    private readonly Dictionary<string, string> holdKeys = new();
    private readonly Dictionary<string, DemoBookingRecord> reservations = new();
    private readonly Dictionary<string, string> submissions = new();
    private readonly HashSet<string> readNotices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> numericKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> bookingKeys = new();
    private readonly Dictionary<int, string> roomKeys = new();
    private int nextNumericKey = 100;
    private readonly DemoProperty[] catalogue = [Property("1", "DEMO Jaipur", "Jaipur"), Property("2", "DEMO Udaipur", "Udaipur")];
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly TimeSpan DemoTimeZoneOffset = TimeSpan.FromMinutes(330); // Explicit IST (UTC+05:30) policy for demo dates
    public DateOnly Today() => DateOnly.FromDateTime(Now.ToOffset(DemoTimeZoneOffset).DateTime);
    public int NumericKey(string demoId)
    {
        lock (gate)
        {
            if (numericKeys.TryGetValue(demoId, out var existing)) return existing;
            foreach (var p in catalogue)
                foreach (var c in p.Rooms)
                    foreach (var r in c.RoomIds)
                        if (!numericKeys.ContainsKey(r))
                        {
                            var rk = ++nextNumericKey;
                            numericKeys[r] = rk;
                            roomKeys[rk] = r;
                        }
            if (numericKeys.TryGetValue(demoId, out existing)) return existing;
            var key = ++nextNumericKey;
            numericKeys[demoId] = key;
            if (reservations.ContainsKey(demoId)) bookingKeys[key] = demoId;
            return key;
        }
    }
    public string? ResolveBookingId(int numericKey) { lock (gate) return bookingKeys.GetValueOrDefault(numericKey); }
    public string? ResolveRoomId(int numericKey)
    {
        lock (gate)
        {
            if (roomKeys.Count == 0) NumericKey(catalogue[0].Rooms[0].RoomIds[0]);
            return roomKeys.GetValueOrDefault(numericKey);
        }
    }
    private static string Id() => "DEMO-" + Guid.NewGuid().ToString("N");
    private static DemoProperty Property(string n, string name, string city)
    {
        var id = "DEMO-PROPERTY-" + n;
        return new(id, "DEMO-ORG-" + n, name, city, "Illustrative property — not a real hotel",
            "Backend-owned development scenario. Photos are illustrative; no actual hotel is represented.",
            ["Demo Wi-Fi", "Demo parking"], ["assets/hotels/" + (n == "1" ? "jaipur" : "udaipur") + ".jpg"],
            [new("DEMO-CATEGORY-" + n, id, "Demo room category", 2, 2, 500000,
                ["DEMO-ROOM-" + n + "01", "DEMO-ROOM-" + n + "02"])]);
    }
    public DemoProperty[] Properties() { lock (gate) return catalogue.Select(p => p with {
        Facilities = p.Facilities.ToArray(), Images = p.Images.ToArray(),
        Rooms = p.Rooms.Select(c => c with { RoomIds = c.RoomIds.ToArray() }).ToArray() }).ToArray(); }
    private DemoCategory Validate(DemoStayInput s, bool guest = false)
    {
        var p = catalogue.SingleOrDefault(x => x.Id == s.PropertyId) ?? throw new DemoFault(404, "property", "Demo property not found.");
        var c = p.Rooms.SingleOrDefault(x => x.Id == s.CategoryId) ?? throw new DemoFault(404, "category", "Category does not belong to this property.");
        var nights = s.CheckOut.DayNumber - s.CheckIn.DayNumber;
        if (s.CheckIn < Today() || nights < 1 || nights > MaximumDemoNights)
            throw new DemoFault(400, "dates", "Demo stays must be future dates spanning 1–31 nights.");
        if (s.Rooms < 1 || s.Rooms > c.RoomIds.Length || s.Adults < 1 || s.Children < 0 ||
            s.Adults > c.Adults * s.Rooms || s.Children > c.Children * s.Rooms)
            throw new DemoFault(400, "occupancy", "Guest counts exceed category capacity.");
        if (guest && (string.IsNullOrWhiteSpace(s.GuestName) || s.GuestName.Length > 100 ||
            !System.Text.RegularExpressions.Regex.IsMatch(s.Phone ?? "", @"^\+?[0-9]{10,15}$") ||
            (!string.IsNullOrEmpty(s.Email) && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(s.Email)) ||
            s.Requests == null || s.Requests.Length > 500)) throw new DemoFault(400, "guest", "Check guest name, phone, email and request length.");
        return c;
    }
    private static bool Overlaps(DemoStayInput a, DemoStayInput b) => a.CheckIn < b.CheckOut && a.CheckOut > b.CheckIn;
    private void Expire()
    {
        foreach (var b in reservations.Values.Where(b => b.Status == "Pending" && b.PaymentMethod == "Simulated online" && b.Expires <= Now).ToArray())
            reservations[b.Id] = b with { Status = "Expired", Payment = "Expired", History = [.. b.History, "Demo payment window expired; capacity released"] };
    }
    private int Available(DemoStayInput s, string? excludeHold = null, string? excludeBooking = null)
    {
        var c = Validate(s);
        var physical = c.RoomIds.Count(roomId => RoomState(roomId).Status != "Blocked");
        var minimum = physical;
        for (var d = s.CheckIn; d < s.CheckOut; d = d.AddDays(1))
        {
            var used = reservations.Values.Where(b => b.Id != excludeBooking && b.Stay.PropertyId == s.PropertyId && b.Stay.CategoryId == s.CategoryId &&
                b.Status is "Pending" or "Confirmed" or "Checked in" && b.Stay.CheckIn <= d && b.Stay.CheckOut > d).Sum(b => b.Stay.Rooms);
            used += holds.Values.Where(h => h.Id != excludeHold && h.Expires > Now && !submissions.ContainsKey(h.Id))
                .Select(h => quotes[h.QuoteId].Stay).Where(x => x.PropertyId == s.PropertyId && x.CategoryId == s.CategoryId && x.CheckIn <= d && x.CheckOut > d).Sum(x => x.Rooms);
            minimum = Math.Min(minimum, physical - used);
        }
        return Math.Max(0, minimum);
    }
    public int Availability(DemoStayInput s) { lock (gate) { Validate(s); Expire(); return Available(s); } }
    public DemoQuoteRecord Quote(string customer, DemoStayInput s)
    {
        lock (gate)
        {
            var c = Validate(s, true); Expire();
            if (Available(s) < s.Rooms) throw new DemoFault(409, "sold_out", "No demo capacity for all selected nights.");
            var q = new DemoQuoteRecord(Id(), customer, s, CalculatePrice(c, s), Now.Add(HoldLifetime), scenario.CancellationTerms);
            quotes.Add(q.Id, q); return q;
        }
    }
    private static DemoPrice CalculatePrice(DemoCategory c, DemoStayInput s)
    {
        var subtotal = checked(c.NightlyPaise * (s.CheckOut.DayNumber - s.CheckIn.DayNumber) * s.Rooms);
        var tax = new TaxService(new TaxOptions()).ComputeBreakdown(subtotal / 100m, 0m).TotalTax;
        return new(subtotal, (long)(tax * 100), subtotal + (long)(tax * 100));
    }
    public DemoHoldRecord Hold(string customer, string quoteId, string key)
    {
        lock (gate)
        {
            if (!quotes.TryGetValue(quoteId, out var q) || q.Customer != customer) throw new DemoFault(404, "quote", "Demo quote not found.");
            Validate(q.Stay, true);
            if (!Guid.TryParse(key, out _)) throw new DemoFault(400, "key", "A UUID request key is required.");
            var k = customer + ":" + key;
            if (holdKeys.TryGetValue(k, out var existing))
            {
                var old = holds[existing];
                if (old.QuoteId != quoteId) throw new DemoFault(409, "key", "Request key already used for another quote.");
                if (old.Expires <= Now) throw new DemoFault(409, "expired", "Demo hold expired; request a new quote.");
                return old;
            }
            Expire();
            if (q.Expires <= Now) throw new DemoFault(409, "expired", "Demo quote expired.");
            if (Available(q.Stay) < q.Stay.Rooms) throw new DemoFault(409, "sold_out", "Last demo room is no longer available.");
            var h = new DemoHoldRecord(Id(), quoteId, customer, q.Expires);
            holds.Add(h.Id, h); holdKeys.Add(k, h.Id); return h;
        }
    }
    public DemoBookingRecord Submit(string customer, string holdId, string paymentMethod)
    {
        lock (gate)
        {
            if (!holds.TryGetValue(holdId, out var h) || h.Customer != customer) throw new DemoFault(404, "hold", "Demo hold not found.");
            var q = quotes[h.QuoteId];
            if (paymentMethod is not ("Pay at Hotel" or "Simulated online")) throw new DemoFault(400, "payment", "Choose a demo payment method.");
            Expire();
            if (submissions.TryGetValue(holdId, out var old))
            {
                if (reservations[old].PaymentMethod != paymentMethod) throw new DemoFault(409, "duplicate", "Hold already submitted with a different payment method.");
                return Copy(reservations[old]);
            }
            var category = Validate(q.Stay, true);
            if (q.Price != CalculatePrice(category, q.Stay)) throw new DemoFault(409, "price", "Demo tariff changed; review a fresh quote.");
            Expire();
            if (h.Expires <= Now || Available(q.Stay, h.Id) < q.Stay.Rooms) throw new DemoFault(409, "expired", "Hold expired or capacity unavailable. Review again.");
            var online = paymentMethod == "Simulated online";
            var b = new DemoBookingRecord(Id(), customer, q.Stay, q.Price, paymentMethod,
                online ? "Pending" : "Confirmed", online ? "Ready" : "Outstanding", h.Expires, [], [], [], ["Demo submission — no real reservation or settlement"], q.CancellationTerms);
            reservations.Add(b.Id, b); submissions.Add(h.Id, b.Id);
            NumericKey(b.Id);
            return Copy(b);
        }
    }
    public DemoBookingRecord StaffCreate(string property, DemoStayInput stay, string? roomId, bool confirmed)
    {
        lock (gate)
        {
            if (stay.PropertyId != property) throw new DemoFault(404, "property", "Reservation is outside the staff property.");
            var category = Validate(stay, true);
            if (stay.Rooms != 1) throw new DemoFault(400, "rooms", "The existing reservation form creates one room reservation.");
            Expire();
            if (Available(stay) < 1) throw new DemoFault(409, "sold_out", "No demo capacity for the selected stay.");
            var assigned = roomId == null ? Array.Empty<string>() : new[] { roomId };
            if (assigned.Length > 0) ValidateAssignment(null, stay, category, assigned);
            // Publish only after every validation succeeds: no orphan reservation/hold on failure.
            var b = new DemoBookingRecord(Id(), "DEMO-STAFF-CREATED", stay, CalculatePrice(category, stay),
                "Pay at Hotel", confirmed ? "Confirmed" : "Pending", "Outstanding", DateTimeOffset.MaxValue,
                assigned, [], [], ["Demo staff reservation — no real booking or settlement"], scenario.CancellationTerms, Source: "FrontDesk");
            reservations.Add(b.Id, b);
            NumericKey(b.Id);
            return Copy(b);
        }
    }
    public DemoBookingRecord StaffEdit(string property, string id, DemoStayInput stay, string? roomId, string boardPlan)
    {
        lock (gate)
        {
            var b = Find(id);
            if (b.Stay.PropertyId != property || stay.PropertyId != property) throw new DemoFault(404, "property", "Demo reservation not found in this property.");
            Expire(); b = reservations[id];
            if (b.Status is not ("Pending" or "Confirmed")) throw new DemoFault(409, "state", "Only pending or confirmed reservations can be edited.");
            if (stay.CategoryId != b.Stay.CategoryId || stay.Rooms != b.Stay.Rooms) throw new DemoFault(409, "category", "Category or room-count amendments are unsupported in this demo drawer.");
            var category = Validate(stay, true);
            if (boardPlan != b.BoardPlan) throw new DemoFault(409, "board", "Board-plan amendments require pricing configuration and are unsupported in demo mode.");
            if (CalculatePrice(category, stay) != b.Price) throw new DemoFault(409, "price", "Price-changing amendments require review and are unsupported in demo mode.");
            if (b.PaymentMethod == "Simulated online" &&
                (stay.CheckIn != b.Stay.CheckIn || stay.CheckOut != b.Stay.CheckOut || stay.Adults != b.Stay.Adults || stay.Children != b.Stay.Children))
                throw new DemoFault(409, "payment", "Online checkout stay amendments are unsupported; use a new demo booking.");
            if (Available(stay, excludeBooking: id) < stay.Rooms) throw new DemoFault(409, "sold_out", "No capacity for every amended night.");
            var rooms = roomId == null ? Array.Empty<string>() : new[] { roomId };
            if (rooms.Length > 0) ValidateAssignment(id, stay, category, rooms);
            b = b with { Stay = stay, AssignedRooms = rooms, History = [.. b.History, "Demo staff reservation edited; price snapshot preserved"] };
            reservations[id] = b; return Copy(b);
        }
    }
    public DemoCheckInEligibility CheckInEligibility(string property, string id)
    {
        lock (gate)
        {
            var b = Find(id);
            if (b.Stay.PropertyId != property) throw new DemoFault(404, "property", "Demo reservation not found in this property.");
            Expire(); return Eligibility(reservations[id]);
        }
    }
    private DemoCheckInEligibility Eligibility(DemoBookingRecord b)
    {
        var category = catalogue.Single(p => p.Id == b.Stay.PropertyId).Rooms.Single(c => c.Id == b.Stay.CategoryId);
        var assigned = b.AssignedRooms.Length == b.Stay.Rooms && b.AssignedRooms.Distinct().Count() == b.AssignedRooms.Length && b.AssignedRooms.All(category.RoomIds.Contains);
        var ready = assigned && b.AssignedRooms.All(RoomReady) &&
            !reservations.Values.Any(x => x.Id != b.Id && x.Status == "Checked in" && x.AssignedRooms.Intersect(b.AssignedRooms).Any());
        var eligible = ready && b.Status == "Confirmed" && b.Stay.CheckIn <= Today() && b.Stay.CheckOut > Today() &&
            (b.PaymentMethod != "Simulated online" || b.Payment == "Simulated paid");
        return new(ready, eligible, !assigned ? "Unassigned" : ready ? "Demo ready" :
            b.AssignedRooms.FirstOrDefault(r => !RoomReady(r)) is string dirty ? RoomState(dirty).Status : "Occupied");
    }
    public string[] CandidateRooms(DemoStayInput stay)
    {
        lock (gate)
        {
            var category = Validate(stay); Expire();
            if (Available(stay) < stay.Rooms) return [];
            return category.RoomIds.Where(room => RoomState(room).Status != "Blocked" && !reservations.Values.Any(b =>
                b.Status is "Pending" or "Confirmed" or "Checked in" &&
                (Overlaps(b.Stay, stay) || b.Status == "Checked in") && b.AssignedRooms.Contains(room))).ToArray();
        }
    }
    public DemoBookingRecord StaffCheckIn(string property, string id, string roomId)
    {
        lock (gate)
        {
            var original = Find(id);
            if (original.Stay.PropertyId != property) throw new DemoFault(404, "property", "Demo stay not found in this property.");
            if (original.Stay.Rooms != 1) throw new DemoFault(409, "rooms", "The existing check-in form supports one room only. Multi-room check-in is unavailable here.");
            if (original.AssignedRooms.Length > 0 && !original.AssignedRooms.Contains(roomId)) throw new DemoFault(409, "room", "Submitted room differs from the reservation assignment.");
            try
            {
                if (original.AssignedRooms.Length == 0) StaffOperation(property, id, "assign", [roomId], "", 0, "");
                return StaffOperation(property, id, "checkin", [], "", 0, "");
            }
            catch
            {
                // Do not leave a new assignment behind after check-in rejection.
                var current = reservations[id];
                reservations[id] = current with { AssignedRooms = original.AssignedRooms, History = original.History };
                throw;
            }
        }
    }
    private void ValidateAssignment(string? bookingId, DemoStayInput stay, DemoCategory category, string[] rooms)
    {
        if (rooms.Length != stay.Rooms || rooms.Distinct().Count() != rooms.Length ||
            rooms.Any(r => !category.RoomIds.Contains(r) || RoomState(r).Status == "Blocked"))
            throw new DemoFault(409, "assignment", "Select distinct physical rooms in the booked category.");
        if (reservations.Values.Any(x => x.Id != bookingId && x.Status is "Pending" or "Confirmed" or "Checked in" &&
            (Overlaps(x.Stay, stay) || x.Status == "Checked in") && x.AssignedRooms.Intersect(rooms).Any()))
            throw new DemoFault(409, "overlap", "Room already assigned or occupied.");
    }
    public void ReleaseHold(string customer, string holdId)
    {
        lock (gate)
        {
            if (!holds.TryGetValue(holdId, out var h) || h.Customer != customer) throw new DemoFault(404, "hold", "Demo hold not found.");
            if (!submissions.ContainsKey(holdId)) holds[holdId] = h with { Expires = Now };
        }
    }
    private static DemoBookingRecord Copy(DemoBookingRecord b) => b with { AssignedRooms = b.AssignedRooms.ToArray(), Charges = b.Charges.ToArray(), Payments = b.Payments.ToArray(), History = b.History.ToArray() };
    public DemoBookingRecord Owned(string customer, string id)
    { lock (gate) { var b = Find(id); if (b.Customer != customer) throw new DemoFault(404, "booking", "Demo booking not found."); Expire(); return Copy(reservations[id]); } }
    private DemoBookingRecord Find(string id) => reservations.TryGetValue(id, out var b) ? b : throw new DemoFault(404, "booking", "Demo booking not found.");
    public DemoBookingRecord[] MyBookings(string customer) { lock (gate) { Expire(); return reservations.Values.Where(b => b.Customer == customer).Select(Copy).ToArray(); } }
    public DemoNoticeRecord[] Notifications(string customer)
    {
        lock (gate)
        {
            Expire();
            return reservations.Values.Where(b => b.Customer == customer)
                .SelectMany(b => b.History.Select((entry, index) => new DemoNoticeRecord(
                    b.Id + "-" + index, b.Id, "Demo booking update", entry, readNotices.Contains(b.Id + "-" + index))))
                .Concat(diningOrders.Values.Where(o => o.Customer == customer)
                    .SelectMany(o => o.History.Select((entry, index) => new DemoNoticeRecord(
                        o.Id + "-" + index, o.BookingId, "Demo dining update", entry, readNotices.Contains(o.Id + "-" + index)))))
                .ToArray();
        }
    }
    public void MarkNotificationRead(string customer, string id)
    {
        lock (gate)
        {
            if (!Notifications(customer).Any(n => n.Id == id)) throw new DemoFault(404, "notification", "Demo notification not found.");
            readNotices.Add(id);
        }
    }
    public DemoBookingRecord[] Reservations(string property) { lock (gate) { Expire(); return reservations.Values.Where(b => b.Stay.PropertyId == property).Select(Copy).ToArray(); } }
    public DemoBookingRecord Cancel(string customer, string id, string reason)
    {
        lock (gate)
        {
            var b = Owned(customer, id);
            if (b.Status == "Cancelled") return b;
            if (!scenario.AllowCancellation || b.Status is not ("Pending" or "Confirmed") || string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
                throw new DemoFault(409, "cancel", "Demo cancellation permits pending/confirmed bookings with a reason only. No automatic refund.");
            b = b with { Status = "Cancelled", History = [.. b.History, "Demo cancellation: " + reason + "; no real refund"] };
            reservations[id] = b; return Copy(b);
        }
    }
    public DemoBookingRecord Simulate(string customer, string id, string outcome)
    {
        lock (gate)
        {
            var b = Owned(customer, id);
            if (b.PaymentMethod != "Simulated online" || outcome is not ("success" or "failure" or "retry")) throw new DemoFault(400, "simulation", "Invalid demo simulation.");
            if (b.Payment == "Simulated paid" && outcome == "success") return b;
            if (b.Payment == "Failed" && outcome == "failure") return b;
            if (b.Status != "Pending" || b.Expires <= Now || (outcome == "retry" && b.Payment != "Failed")) throw new DemoFault(409, "state", "Demo checkout is no longer retryable.");
            b = b with { Status = outcome == "success" ? "Confirmed" : "Pending",
                Payment = outcome == "success" ? "Simulated paid" : outcome == "failure" ? "Failed" : "Ready",
                Payments = outcome == "success" ? [new("online", "SIMULATED online — no money received", b.Price.Total, Now)] : b.Payments,
                History = [.. b.History, "SIMULATED online " + outcome + "; no provider contacted"] };
            reservations[id] = b; return Copy(b);
        }
    }
    public DemoBookingRecord StaffOperation(string property, string id, string operation, string[] rooms, string key, long amount, string description)
    {
        lock (gate)
        {
            var b = Find(id);
            if (b.Stay.PropertyId != property) throw new DemoFault(404, "booking", "Demo booking not found in staff property.");
            Expire(); b = reservations[id];
            var c = catalogue.Single(p => p.Id == property).Rooms.Single(c => c.Id == b.Stay.CategoryId);
            if (operation == "assign")
            {
                if (b.Status is not ("Pending" or "Confirmed")) throw new DemoFault(409, "assignment", "Only pending or confirmed reservations can be assigned.");
                ValidateAssignment(id, b.Stay, c, rooms);
                b = b with { AssignedRooms = rooms.ToArray() };
            }
            else if (operation == "checkin")
            {
                if (b.Status == "Checked in") return Copy(b);
                if (!Eligibility(b).CanCheckIn) throw new DemoFault(409, "checkin", "Check-in requires arrival date, valid ready rooms, confirmation and a successful demo online outcome where applicable.");
                b = b with { Status = "Checked in" };
            }
            else if (operation is "payment" or "charge")
            {
                if (amount <= 0 || amount > 100000000 || string.IsNullOrWhiteSpace(description) || description.Length > 150 || !DemoPaymentRequestKey.IsValid(key)) throw new DemoFault(400, "folio", "Use a positive bounded demo amount, description and UUID key for an in-house stay.");
                var old = b.Charges.Concat(b.Payments).SingleOrDefault(x => x.Key == key);
                if (old != null)
                {
                    if (old.Amount != amount || old.Description != description || (operation == "charge") != b.Charges.Any(x => x.Key == key)) throw new DemoFault(409, "key", "Folio request key reused with different data.");
                    return Copy(b);
                }
                if (b.Status != "Checked in") throw new DemoFault(409, "folio", "Demo payments require an in-house stay; completed-stay retries must use the original request key.");
                if (operation == "payment" && amount > b.Balance) throw new DemoFault(400, "balance", "Demo payment cannot exceed outstanding balance.");
                var line = new DemoFolioLine(key, description, amount, Now);
                b = operation == "charge" ? b with { Charges = [.. b.Charges, line] } : b with { Payments = [.. b.Payments, line] };
                b = b with { Payment = b.Balance == 0 ? "Simulated paid" : "Outstanding" };
            }
            else if (operation == "checkout")
            {
                if (b.Status == "Checked out") return Copy(b);
                if (b.Status != "Checked in" || b.Balance != 0) throw new DemoFault(409, "checkout", "Demo checkout requires an in-house stay and settled demo folio. Departmental activity is not supported in this host.");
                b = b with { Status = "Checked out" };
                MarkDepartedRoomsDirty(b);
            }
            else if (operation == "confirm")
            {
                if (b.Status == "Confirmed") return Copy(b);
                if (b.Status != "Pending" || b.PaymentMethod != "Pay at Hotel") throw new DemoFault(409, "confirm", "Only pending Pay at Hotel reservations can be confirmed by staff; online bookings require the simulator.");
                Validate(b.Stay, true);
                if (Available(b.Stay, excludeBooking: id) < b.Stay.Rooms) throw new DemoFault(409, "sold_out", "Demo capacity is unavailable.");
                if (b.AssignedRooms.Length > 0) ValidateAssignment(id, b.Stay, c, b.AssignedRooms);
                b = b with { Status = "Confirmed" };
            }
            else if (operation == "noshow")
            {
                if (b.Status is not ("Pending" or "Confirmed") || b.Stay.CheckIn > Today()) throw new DemoFault(409, "noshow", "No-show requires a pending/confirmed reservation whose arrival date has been reached.");
                b = b with { Status = "No-show" };
            }
            else if (operation == "cancel")
            {
                if (b.Status == "Cancelled") return Copy(b);
                if (b.Status is not ("Pending" or "Confirmed") || string.IsNullOrWhiteSpace(description) || description.Length > 500) throw new DemoFault(409, "cancel", "Demo cancellation requires a pending/confirmed booking and a reason (maximum 500 characters).");
                b = b with { Status = "Cancelled" };
            }
            else throw new DemoFault(400, "operation", "Unsupported demo operation.");
            b = b with { History = [.. b.History, "Demo Front Desk: " + operation] };
            reservations[id] = b; return Copy(b);
        }
    }

    public DemoBookingRecord PostServiceCharge(string property, string id, string service, int quantity, string key)
    {
        var item = service switch
        {
            "breakfast" => (Description: "DEMO breakfast", Price: 8000L),
            "restaurant" => (Description: "DEMO restaurant meal", Price: 12000L),
            "room-service" => (Description: "DEMO room service meal", Price: 10000L),
            _ => throw new DemoFault(400, "service", "Unsupported demo service item.")
        };
        if (quantity is < 1 or > 10) throw new DemoFault(400, "quantity", "Choose 1–10 demo items.");
        return StaffOperation(property, id, "charge", [], key, checked(item.Price * quantity),
            item.Description + " × " + quantity + " (0% illustrative tax)");
    }
}
