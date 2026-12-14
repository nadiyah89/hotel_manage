using Dotnetdashboard.Domain.Realtime;

namespace Dotnetdashboard.Application.Realtime;

public interface IHotelRealtimePublisher
{
    Task PublishAsync(HotelRealtimeEvent evt, bool persist = true, CancellationToken cancellationToken = default);
}
