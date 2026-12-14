namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoWorkOrder(string Id, string PropertyId, string RoomId, string Description,
    string Status, string[] History)
{
    public string Label => "DEMO MAINTENANCE — PROCESS MEMORY ONLY";
}

public sealed partial class DemoWorkspace
{
    private readonly Dictionary<string, DemoWorkOrder> workOrders = new(StringComparer.Ordinal);

    public DemoWorkOrder[] WorkOrders(string property)
    {
        lock (gate) return workOrders.Values.Where(x => x.PropertyId == property)
            .Select(x => x with { History = x.History.ToArray() }).ToArray();
    }

    public DemoWorkOrder OpenWorkOrder(string property, string roomId, string description)
    {
        lock (gate)
        {
            if (!RoomStates(property).Any(x => x.RoomId == roomId)) throw new DemoFault(404, "room", "Demo room not found in this property.");
            if (string.IsNullOrWhiteSpace(description) || description.Length > 200)
                throw new DemoFault(400, "description", "Describe the fictional maintenance issue in 1–200 characters.");
            if (workOrders.Values.Any(x => x.RoomId == roomId && x.Status is not "Released"))
                throw new DemoFault(409, "workorder", "An active Demo work order already exists for this room.");
            var order = new DemoWorkOrder(Id(), property, roomId, description.Trim(), "Open", ["Demo issue reported"]);
            workOrders.Add(order.Id, order);
            return order;
        }
    }

    public DemoWorkOrder TransitionWorkOrder(string property, string id, string next)
    {
        lock (gate)
        {
            if (!workOrders.TryGetValue(id, out var order) || order.PropertyId != property)
                throw new DemoFault(404, "workorder", "Demo work order not found in this property.");
            if (next == order.Status) return order with { History = order.History.ToArray() };
            var expected = order.Status switch { "Open" => "Approved", "Approved" => "Resolved", "Resolved" => "Released", _ => "" };
            if (next != expected) throw new DemoFault(409, "workorder", "Use the next Demo work-order step.");
            if (next == "Approved")
            {
                if (reservations.Values.Any(b => b.Status is "Pending" or "Confirmed" or "Checked in" && b.AssignedRooms.Contains(order.RoomId)))
                    throw new DemoFault(409, "room", "Reassign active reservations before blocking this Demo room.");
                roomStates[order.RoomId] = RoomState(order.RoomId) with { Status = "Blocked", Note = order.Description };
            }
            if (next == "Released")
                roomStates[order.RoomId] = RoomState(order.RoomId) with { Status = "Dirty", Note = "Maintenance released; cleaning required" };
            order = order with { Status = next, History = [.. order.History, "Demo maintenance: " + next] };
            workOrders[id] = order;
            return order with { History = order.History.ToArray() };
        }
    }
}
