using Dapper;
using Npgsql;
using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

internal sealed class AccountRepository(NpgsqlDataSource source) : IAccountRepository
{
    private sealed record DepositAttempt(bool AccountExists, decimal? Balance);
    private sealed record Receipt(decimal Amount, decimal BalanceAfter);

    public async Task<bool> CreateAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        return await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO accounts(user_id) VALUES (@userId) ON CONFLICT DO NOTHING
            """, new { userId }, cancellationToken: ct)) == 1;
    }

    public async Task<decimal?> GetBalanceAsync(Guid userId, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        return await db.QuerySingleOrDefaultAsync<decimal?>(new CommandDefinition(
            "SELECT balance FROM accounts WHERE user_id = @userId", new { userId }, cancellationToken: ct));
    }

    public async Task<DepositResult> DepositAsync(Guid userId, decimal amount, string? key, CancellationToken ct)
    {
        await using var db = await source.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var args = new { userId, amount, key, max = Money.Maximum };
        // Serialize the receipt lookup with deposits to this account.
        if (key != null)
        {
            bool existsForKey = await db.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT true FROM accounts WHERE user_id = @userId FOR UPDATE",
                args, tx, cancellationToken: ct));
            if (!existsForKey)
                return new(DepositOutcome.NotFound);
            var receipt = await db.QuerySingleOrDefaultAsync<Receipt>(new CommandDefinition("""
                SELECT amount, balance_after FROM deposits WHERE user_id = @userId AND idempotency_key = @key
                """, args, tx, cancellationToken: ct));
            if (receipt != null)
                return receipt.Amount == amount ? new(DepositOutcome.Replayed, receipt.BalanceAfter)
                    : new(DepositOutcome.Conflict);
        }

        var deposit = await db.QuerySingleAsync<DepositAttempt>(new CommandDefinition("""
            WITH credit AS (
                UPDATE accounts SET balance = balance + @amount
                WHERE user_id = @userId AND balance + @amount <= @max
                RETURNING balance
            )
            SELECT EXISTS(SELECT FROM accounts WHERE user_id = @userId) AS account_exists,
                   (SELECT balance FROM credit) AS balance
            """, args, tx, cancellationToken: ct));

        if (deposit.Balance is not decimal balance)
            return new(deposit.AccountExists ? DepositOutcome.Overflow : DepositOutcome.NotFound);

        await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO deposits(user_id, amount, balance_after, idempotency_key)
            VALUES (@userId, @amount, @balance, @key)
            """, new { userId, amount, balance, key }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return new(DepositOutcome.Applied, balance);
    }
}
