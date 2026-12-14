namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoRoomState(string RoomId, string PropertyId, string Status, string? Note);

public sealed partial class DemoWorkspace
{
    private readonly Dictionary<string, DemoRoomState> roomStates = new(StringComparer.Ordinal);

    public DemoRoomState[] RoomStates(string property)
    {
        lock (gate)
        {
            var p = catalogue.SingleOrDefault(x => x.Id == property) ?? throw new DemoFault(404, "property", "Demo property not found.");
            return p.Rooms.SelectMany(c => c.RoomIds).Select(RoomState).ToArray();
        }
    }

    public DemoRoomState TransitionRoomState(string property, string roomId, string next, string? note)
    {
        lock (gate)
        {
            var room = RoomStates(property).SingleOrDefault(x => x.RoomId == roomId) ??
                throw new DemoFault(404, "room", "Demo room not found in this property.");
            if (next == room.Status) return room;
            if (!((room.Status == "Dirty" && next == "Cleaning") ||
                  (room.Status == "Cleaning" && next == "Inspected") ||
                  (room.Status == "Inspected" && next is "Ready" or "Dirty")))
                throw new DemoFault(409, "room", "Demo room must move Dirty → Cleaning → Inspected → Ready, or fail inspection back to Dirty.");
            if (note?.Length > 200) throw new DemoFault(400, "note", "Demo room note is too long.");
            var updated = room with { Status = next, Note = note?.Trim() };
            roomStates[roomId] = updated;
            return updated;
        }
    }

    private DemoRoomState RoomState(string roomId)
    {
        if (roomStates.TryGetValue(roomId, out var state)) return state;
        var property = catalogue.Single(p => p.Rooms.Any(c => c.RoomIds.Contains(roomId))).Id;
        return new DemoRoomState(roomId, property, "Ready", null);
    }

    private bool RoomReady(string roomId) => RoomState(roomId).Status == "Ready";

    private void MarkDepartedRoomsDirty(DemoBookingRecord booking)
    {
        foreach (var roomId in booking.AssignedRooms)
            roomStates[roomId] = RoomState(roomId) with { Status = "Dirty", Note = "Demo departure turnover" };
    }
}
