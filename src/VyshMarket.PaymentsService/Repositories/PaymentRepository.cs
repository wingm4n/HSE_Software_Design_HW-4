using Dapper;
using Npgsql;
using VyshMarket.Contracts;
using VyshMarket.Database;
using VyshMarket.Messaging;

namespace VyshMarket.PaymentsService;

internal sealed class PaymentRepository(NpgsqlDataSource source,
    ILogger<PaymentRepository> log) : IPaymentRepository
{
    private sealed record Pending(Guid MessageId, Guid OrderId, Guid UserId, decimal Amount, int Attempts);

    public async Task<bool> ReceiveAsync(PaymentRequested request, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        int inserted = await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO inbox_messages(message_id, order_id, user_id, amount)
            VALUES (@MessageId, @OrderId, @UserId, @Amount) ON CONFLICT DO NOTHING
            """, request, cancellationToken: ct));
        return inserted == 1 || await db.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT EXISTS(SELECT FROM inbox_messages WHERE message_id = @MessageId
                AND order_id = @OrderId AND user_id = @UserId AND amount = @Amount)
            """, request, cancellationToken: ct));
    }

    public async Task<bool> ProcessNextAsync(
        Func<DebitAttempt, PaymentCompleted> createResult, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var item = await db.QuerySingleOrDefaultAsync<Pending>(new CommandDefinition("""
            SELECT message_id, order_id, user_id, amount, attempts FROM inbox_messages
            WHERE processed_at IS NULL AND failed_at IS NULL AND next_attempt_at <= now()
            ORDER BY next_attempt_at, received_at LIMIT 1 FOR UPDATE SKIP LOCKED
            """, transaction: tx, cancellationToken: ct));
        if (item == null)
            return false;

        // Keep the Inbox lock while rolling back a failed debit and scheduling a retry.
        await tx.SaveAsync("payment", ct);
        try
        {
            await ProcessAsync(tx, item, createResult, ct);
            await db.ExecuteAsync(new CommandDefinition("""
                UPDATE inbox_messages SET processed_at = now(), last_error = NULL WHERE message_id = @MessageId
                """, item, tx, cancellationToken: ct));
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            await tx.RollbackAsync("payment", ct);
            int delay = RetryPolicy.Seconds(item.Attempts + 1);
            bool quarantine = error is InvalidDataException ||
                (item.Attempts >= 7 && error is not NpgsqlException { IsTransient: true });
            log.LogError(error, "Payment {OrderId} failed. Quarantined: {Quarantine}", item.OrderId, quarantine);
            await db.ExecuteAsync(new CommandDefinition("""
                UPDATE inbox_messages SET attempts = attempts + 1, last_error = @error,
                    next_attempt_at = clock_timestamp() + @delay * interval '1 second',
                    failed_at = CASE WHEN @quarantine THEN now() END
                WHERE message_id = @MessageId
                """, new { item.MessageId, error = error.Message, delay, quarantine }, tx, cancellationToken: ct));
        }
        await tx.CommitAsync(ct);
        return true;
    }

    private static async Task ProcessAsync(NpgsqlTransaction tx, Pending item,
        Func<DebitAttempt, PaymentCompleted> createResult, CancellationToken ct)
    {
        var db = tx.Connection!;
        int claimed = await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO payments(order_id, user_id, amount) VALUES (@OrderId, @UserId, @Amount)
            ON CONFLICT DO NOTHING
            """, item, tx, cancellationToken: ct));
        if (claimed == 0)
        {
            bool same = await db.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT user_id = @UserId AND amount = @Amount FROM payments WHERE order_id = @OrderId
                """, item, tx, cancellationToken: ct));
            if (!same)
                throw new InvalidDataException("Payment data conflicts with the original order.");
            return;
        }

        // Both observations must come from the same statement snapshot.
        var attempt = await db.QuerySingleAsync<DebitAttempt>(new CommandDefinition("""
            WITH debit AS (
                UPDATE accounts SET balance = balance - @Amount
                WHERE user_id = @UserId AND balance >= @Amount
                RETURNING user_id
            )
            SELECT @OrderId AS order_id,
                   EXISTS(SELECT FROM accounts WHERE user_id = @UserId) AS account_exists,
                   EXISTS(SELECT FROM debit) AS debited
            """, item, tx, cancellationToken: ct));

        PaymentCompleted message = createResult(attempt);
        await db.ExecuteAsync(new CommandDefinition("""
            UPDATE payments SET result = @result WHERE order_id = @OrderId
            """, new { item.OrderId, result = message.Result.ToString() }, tx, cancellationToken: ct));
        await Outbox.AddAsync(tx, message.MessageId, Routes.Completed, message, ct);
    }
}
