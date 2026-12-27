using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using RabbitMQ.Client;

namespace VyshMarket.Messaging;

public sealed class OutboxPublisher(NpgsqlDataSource source, IRabbitBus bus, IOptions<RabbitOptions> options,
    ILogger<OutboxPublisher> log) : PollingWorker(options, log)
{
    private IChannel? _channel;
    private sealed record Entry(Guid Id, string Route, string Payload, int Attempts);

    protected override async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var item = await connection.QuerySingleOrDefaultAsync<Entry>(new CommandDefinition("""
            SELECT message_id AS id, message_type AS route, payload::text, attempts
            FROM outbox_messages WHERE published_at IS NULL AND next_attempt_at <= now()
            ORDER BY next_attempt_at, created_at LIMIT 1 FOR UPDATE SKIP LOCKED
            """, transaction: tx, cancellationToken: ct));
        if (item == null)
            return false;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await PublishAsync(item, timeout.Token);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            int delay = RetryPolicy.Seconds(item.Attempts + 1);
            log.LogWarning(error, "Publication {MessageId} deferred by {Delay}s", item.Id, delay);
            await connection.ExecuteAsync(new CommandDefinition("""
                UPDATE outbox_messages SET attempts = attempts + 1, last_error = @error,
                    next_attempt_at = clock_timestamp() + @delay * interval '1 second'
                WHERE message_id = @id
                """, new { item.Id, error = error.Message, delay }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return true;
        }

        await connection.ExecuteAsync(new CommandDefinition("""
            UPDATE outbox_messages SET published_at = clock_timestamp(), last_error = NULL
            WHERE message_id = @id
            """, new { item.Id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task PublishAsync(Entry item, CancellationToken ct)
    {
        if (_channel is not { IsOpen: true })
        {
            if (_channel != null)
                await _channel.DisposeAsync();
            _channel = await bus.OpenAsync(true, ct);
        }
        using var json = JsonDocument.Parse(item.Payload);
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = item.Id.ToString(),
            CorrelationId = json.RootElement.GetProperty("orderId").GetString(),
            Type = item.Route
        };
        await _channel.BasicPublishAsync(RabbitBus.Exchange, item.Route, true, properties,
            Encoding.UTF8.GetBytes(item.Payload), ct);
    }
}
