using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

public enum DepositOutcome { Applied, Replayed, NotFound, Conflict, Invalid, Overflow }
public sealed record DepositResult(DepositOutcome Outcome, decimal Balance = 0);

public sealed class AccountService(IAccountRepository accounts) : IAccountService
{
    public Task<bool> CreateAsync(Guid userId, CancellationToken ct) => accounts.CreateAsync(userId, ct);

    public async Task<AccountDto?> FindAsync(Guid userId, CancellationToken ct) =>
        await accounts.GetBalanceAsync(userId, ct) is decimal balance ? new(userId, balance) : null;

    public Task<DepositResult> DepositAsync(Guid userId, decimal amount, string? key, CancellationToken ct) =>
        Money.IsValid(amount) ? accounts.DepositAsync(userId, amount, key, ct)
            : Task.FromResult(new DepositResult(DepositOutcome.Invalid));
}
