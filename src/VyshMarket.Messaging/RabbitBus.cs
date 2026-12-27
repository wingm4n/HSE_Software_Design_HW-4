using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using VyshMarket.Contracts;

namespace VyshMarket.Messaging;

public sealed class RabbitBus(IOptions<RabbitOptions> options) : IRabbitBus, IAsyncDisposable
{
    public const string Exchange = "vyshmarket.direct";
    private readonly SemaphoreSlim _gate = new(1);
    private IConnection? _connection;

    public async Task<IChannel> OpenAsync(bool publishing, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_connection is not { IsOpen: true })
            {
                if (_connection != null)
                    await _connection.DisposeAsync();

                var factory = new ConnectionFactory
                {
                    HostName = options.Value.HostName,
                    UserName = options.Value.UserName,
                    Password = options.Value.Password,
                    AutomaticRecoveryEnabled = false
                };
                _connection = await factory.CreateConnectionAsync(ct);
            }

            var channel = await _connection.CreateChannelAsync(new CreateChannelOptions(publishing, publishing), ct);
            try
            {
                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
                // Both routes must exist even when the other service has not started yet.
                foreach (string route in new[] { Routes.Requested, Routes.Completed })
                {
                    await channel.QueueDeclareAsync(route + ".dead", true, false, false,
                        new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
                    await channel.QueueDeclareAsync(route, true, false, false, new Dictionary<string, object?>
                    {
                        ["x-queue-type"] = "quorum",
                        ["x-delivery-limit"] = 20,
                        ["x-dead-letter-exchange"] = "",
                        ["x-dead-letter-routing-key"] = route + ".dead",
                        ["x-overflow"] = "reject-publish",
                        ["x-dead-letter-strategy"] = "at-least-once"
                    }, cancellationToken: ct);
                    await channel.QueueBindAsync(route, Exchange, route, cancellationToken: ct);
                }
                return channel;
            }
            catch
            {
                await channel.DisposeAsync();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection != null)
            await _connection.DisposeAsync();
        _gate.Dispose();
    }
}
