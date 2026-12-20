using RabbitMQ.Client;

namespace VyshMarket.Messaging;

public interface IRabbitBus
{
    Task<IChannel> OpenAsync(bool publishing, CancellationToken ct);
}
