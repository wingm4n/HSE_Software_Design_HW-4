using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

public interface IAccountService
{
    Task<bool> CreateAsync(Guid userId, CancellationToken ct);
    Task<AccountDto?> FindAsync(Guid userId, CancellationToken ct);
    Task<DepositResult> DepositAsync(Guid userId, decimal amount, string? key, CancellationToken ct);
}
