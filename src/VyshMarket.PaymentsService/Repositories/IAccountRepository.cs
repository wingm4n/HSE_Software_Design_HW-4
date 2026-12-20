namespace VyshMarket.PaymentsService;

public interface IAccountRepository
{
    Task<bool> CreateAsync(Guid userId, CancellationToken ct);
    Task<decimal?> GetBalanceAsync(Guid userId, CancellationToken ct);
    Task<DepositResult> DepositAsync(Guid userId, decimal amount, string? key, CancellationToken ct);
}
