using Dapper;
using Npgsql;
using VyshMarket.Contracts;
using VyshMarket.Database;

namespace VyshMarket.OrdersService;

internal sealed class OrderRepository(NpgsqlDataSource source) : IOrderRepository
{
    public async Task<(OrderDto Order, bool Created)> CreateAsync(
        OrderDto order, PaymentRequested message, string? key, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        int inserted = await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO orders(id, user_id, amount, description, status, idempotency_key)
            VALUES (@Id, @UserId, @Amount, @Description, @Status, @key)
            ON CONFLICT (user_id, idempotency_key) DO NOTHING
            """, new { order.Id, order.UserId, order.Amount, order.Description, order.Status, key },
            tx, cancellationToken: ct));

        if (inserted == 0)
        {
            var existing = await db.QuerySingleAsync<OrderDto>(new CommandDefinition("""
                SELECT id, user_id, amount, description, status FROM orders
                WHERE user_id = @UserId AND idempotency_key = @key
                """, new { order.UserId, key }, tx, cancellationToken: ct));
            return (existing, false);
        }

        await Outbox.AddAsync(tx, message.MessageId, Routes.Requested, message, ct);
        await tx.CommitAsync(ct);
        return (order, true);
    }

    public async Task<IReadOnlyList<OrderDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        return (await db.QueryAsync<OrderDto>(new CommandDefinition("""
            SELECT id, user_id, amount, description, status FROM orders
            WHERE user_id = @userId ORDER BY created_at DESC, id
            """, new { userId }, cancellationToken: ct))).AsList();
    }

    public async Task<OrderStatusDto?> FindAsync(Guid userId, Guid orderId, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        return await db.QuerySingleOrDefaultAsync<OrderStatusDto>(new CommandDefinition("""
            SELECT id AS order_id, status FROM orders WHERE user_id = @userId AND id = @orderId
            """, new { userId, orderId }, cancellationToken: ct));
    }

    public async Task<bool> CompleteAsync(Guid id, string status, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        int changed = await db.ExecuteAsync(new CommandDefinition("""
            UPDATE orders SET status = @status WHERE id = @id AND status = 'NEW'
            """, new { id, status }, cancellationToken: ct));
        return changed == 1 || await db.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT EXISTS(SELECT FROM orders WHERE id = @id AND status = @status)
            """, new { id, status }, cancellationToken: ct));
    }
}
