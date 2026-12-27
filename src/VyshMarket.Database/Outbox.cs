using System.Text.Json;
using Dapper;
using Npgsql;

namespace VyshMarket.Database;

public static class Outbox
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS outbox_messages (
            message_id UUID PRIMARY KEY,
            message_type TEXT NOT NULL,
            payload JSONB NOT NULL,
            created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
            published_at TIMESTAMPTZ,
            attempts INT NOT NULL DEFAULT 0,
            next_attempt_at TIMESTAMPTZ NOT NULL DEFAULT now(),
            last_error TEXT
        );
        CREATE INDEX IF NOT EXISTS pending_outbox ON outbox_messages(next_attempt_at)
            WHERE published_at IS NULL;
        """;

    public static Task AddAsync<T>(NpgsqlTransaction tx, Guid id, string type, T message, CancellationToken ct) =>
        tx.Connection!.ExecuteAsync(new CommandDefinition("""
            INSERT INTO outbox_messages(message_id, message_type, payload)
            VALUES (@id, @type, CAST(@json AS jsonb))
            """, new { id, type, json = JsonSerializer.Serialize(message, JsonSerializerOptions.Web) }, tx,
            cancellationToken: ct));
}
