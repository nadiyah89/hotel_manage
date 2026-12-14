namespace Dotnetdashboard.Application.Events;

public record HotelEventPayload(
    string EventName,
    int? PropertyId,
    int? RoomId,
    string? RoomName,
    int? StayId,
    string? EntityId,
    string? Category,
    string? Summary,
    DateTime Timestamp);

public interface IHotelEventBus
{
    void Publish(HotelEventPayload payload);
    void Subscribe(Action<HotelEventPayload> handler);
}

/// <summary>
/// Lightweight in-memory event bus broadcasting operational signals to subscribed listeners
/// (and future SignalR hub clients).
/// </summary>
public class HotelEventBus : IHotelEventBus
{
    private readonly List<Action<HotelEventPayload>> _handlers = new();
    private readonly object _lock = new();

    public void Publish(HotelEventPayload payload)
    {
        List<Action<HotelEventPayload>> handlersCopy;
        lock (_lock)
        {
            handlersCopy = [.. _handlers];
        }

        foreach (var handler in handlersCopy)
        {
            try
            {
                handler(payload);
            }
            catch
            {
                // Isolate handler failures from publishing thread
            }
        }
    }

    public void Subscribe(Action<HotelEventPayload> handler)
    {
        lock (_lock)
        {
            _handlers.Add(handler);
        }
    }
}
