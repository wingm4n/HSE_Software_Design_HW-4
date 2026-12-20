using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using RabbitMQ.Client;

namespace VyshMarket.Messaging;

public sealed class MessageConsumer<T>(string route, IRabbitBus bus, IServiceScopeFactory scopes,
    IOptions<RabbitOptions> options, ILogger<MessageConsumer<T>> log)
    : PollingWorker(options, log) where T : class
{
    private IChannel? _channel;

    protected override async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        if (_channel is not { IsOpen: true })
        {
            if (_channel != null)
                await _channel.DisposeAsync();
            _channel = await bus.OpenAsync(false, ct);
        }

        try
        {
            var delivery = await _channel.BasicGetAsync(route, false, ct);
            if (delivery == null)
                return false;

            T? message = Deserialize(delivery.Body);
            if (message != null && await HandleAsync(message, ct))
            {
                await _channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
            }
            else
            {
                log.LogWarning("Rejected {MessageId} on {Route}", delivery.BasicProperties.MessageId, route);
                await _channel.BasicRejectAsync(delivery.DeliveryTag, false, ct);
            }
            return true;
        }
        catch
        {
            // A failed ACK can also leave a delivery in flight.
            var broken = _channel;
            _channel = null;
            await broken.DisposeAsync();
            throw;
        }
    }

    private static T? Deserialize(ReadOnlyMemory<byte> body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body.Span, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<bool> HandleAsync(T message, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<IMessageHandler<T>>();
                return await handler.HandleAsync(message, ct);
            }
            catch (NpgsqlException error) when (error.IsTransient && !ct.IsCancellationRequested)
            {
                log.LogWarning(error, "Database unavailable for {Route}", route);
                await Task.Delay(TimeSpan.FromSeconds(RetryPolicy.Seconds(attempt)), ct);
            }
        }
    }
}
