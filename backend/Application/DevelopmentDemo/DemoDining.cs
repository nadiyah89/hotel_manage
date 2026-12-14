namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoMenuItem(string Code, string Name, long PriceMinor, string Currency = "INR");
public sealed record DemoDiningOrder(string Id, string BookingId, string Customer, string PropertyId,
    string ItemCode, string ItemName, int Quantity, long TotalMinor, string Status, string[] History,
    DateTimeOffset? CreatedAtUtc = null)
{
    public string Label => "DEMO DINING — NO REAL ORDER OR PAYMENT";
}

public sealed partial class DemoWorkspace
{
    private static readonly DemoMenuItem[] diningMenu = [
        new("room-service-meal", "DEMO room service meal", 10000),
        new("restaurant-meal", "DEMO restaurant meal", 12000),
        new("breakfast", "DEMO breakfast", 8000)
    ];
    private readonly Dictionary<string, DemoDiningOrder> diningOrders = new(StringComparer.Ordinal);

    public DemoMenuItem[] DiningMenu() => diningMenu.ToArray();

    public DemoDiningOrder PlaceCustomerRoomServiceOrder(string customer, string bookingId, string itemCode, int quantity)
    {
        lock (gate)
        {
            var booking = Owned(customer, bookingId);
            if (booking.Status != "Checked in") throw new DemoFault(409, "stay", "Room service requires an in-house Demo stay.");
            if (itemCode != "room-service-meal") throw new DemoFault(400, "item", "Choose the supported Demo room service item.");
            return CreateDiningOrder(booking, itemCode, quantity);
        }
    }

    public DemoDiningOrder PlaceStaffDiningOrder(string property, string bookingId, string itemCode, int quantity)
    {
        lock (gate)
        {
            var booking = Find(bookingId);
            if (booking.Stay.PropertyId != property) throw new DemoFault(404, "booking", "Demo booking not found in this property.");
            if (booking.Status != "Checked in") throw new DemoFault(409, "stay", "Dining order requires an in-house Demo stay.");
            return CreateDiningOrder(booking, itemCode, quantity);
        }
    }

    private DemoDiningOrder CreateDiningOrder(DemoBookingRecord booking, string itemCode, int quantity)
    {
        var item = diningMenu.SingleOrDefault(x => x.Code == itemCode) ??
            throw new DemoFault(400, "item", "Unsupported Demo dining item.");
        if (quantity is < 1 or > 10) throw new DemoFault(400, "quantity", "Choose 1–10 Demo items.");
        ConsumeStock(booking.Stay.PropertyId, itemCode, quantity);
        var order = new DemoDiningOrder(Id(), booking.Id, booking.Customer, booking.Stay.PropertyId,
            item.Code, item.Name, quantity, checked(item.PriceMinor * quantity), "New", ["DEMO order placed"], Now);
        diningOrders.Add(order.Id, order);
        return order;
    }

    public DemoDiningOrder[] CustomerDiningOrders(string customer)
    {
        lock (gate) return diningOrders.Values.Where(x => x.Customer == customer).Select(CopyOrder).ToArray();
    }

    public DemoDiningOrder[] StaffDiningOrders(string property)
    {
        lock (gate) return diningOrders.Values.Where(x => x.PropertyId == property).Select(CopyOrder).ToArray();
    }

    public DemoDiningOrder AdvanceDiningOrder(string property, string id, string status)
    {
        lock (gate)
        {
            if (!diningOrders.TryGetValue(id, out var order) || order.PropertyId != property)
                throw new DemoFault(404, "order", "Demo dining order not found in this property.");
            var allowed = order.Status switch
            {
                "New" => status is "Accepted" or "Preparing",
                "Accepted" => status is "Preparing" or "Ready",
                "Preparing" => status == "Ready",
                "Ready" => status is "OutForDelivery" or "Delivered",
                "OutForDelivery" => status == "Delivered",
                _ => false
            };
            if (status == order.Status) return CopyOrder(order);
            if (!allowed) throw new DemoFault(409, "order", "Use the next Demo kitchen or delivery status.");
            if (status == "Delivered")
            {
                // The delivery and folio mutation use the same workspace lock. A failed post
                // leaves the ticket Ready and cannot create an unbilled delivery.
                StaffOperation(property, order.BookingId, "charge", [], order.Id,
                    order.TotalMinor, order.ItemName + " × " + order.Quantity + " (0% illustrative tax)");
            }
            order = order with { Status = status, History = [.. order.History, "DEMO kitchen: " + status] };
            diningOrders[id] = order;
            return CopyOrder(order);
        }
    }

    public DemoDiningOrder BillDiningOrderToFolio(string property, string id)
    {
        lock (gate)
        {
            if (!diningOrders.TryGetValue(id, out var order) || order.PropertyId != property)
                throw new DemoFault(404, "order", "Demo dining order not found in this property.");
            if (order.Status == "BilledToRoom") return CopyOrder(order);
            if (order.Status is not ("Ready" or "OutForDelivery" or "Delivered"))
                throw new DemoFault(409, "order", "Demo order must be Ready or delivered before folio billing.");
            var booking = Find(order.BookingId);
            if (!booking.Charges.Any(x => x.Key == order.Id))
                StaffOperation(property, order.BookingId, "charge", [], order.Id,
                    order.TotalMinor, order.ItemName + " × " + order.Quantity + " (0% illustrative tax)");
            order = order with { Status = "BilledToRoom", History = [.. order.History, "DEMO charge posted to folio"] };
            diningOrders[id] = order;
            return CopyOrder(order);
        }
    }

    private static DemoDiningOrder CopyOrder(DemoDiningOrder order) => order with { History = order.History.ToArray() };

    public string? ResolveDiningOrderId(int key)
    {
        lock (gate) return diningOrders.Keys.FirstOrDefault(id => NumericKey(id) == key);
    }
}
