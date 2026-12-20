using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

public sealed record DebitAttempt(Guid OrderId, bool AccountExists, bool Debited);

public sealed class PaymentService(IPaymentRepository payments, TimeProvider clock) : IPaymentService
{
    public Task<bool> ProcessNextAsync(CancellationToken ct) =>
        payments.ProcessNextAsync(CreateResult, ct);

    private PaymentCompleted CreateResult(DebitAttempt attempt)
    {
        var result = attempt switch
        {
            { Debited: true } => PaymentResult.Succeeded,
            { AccountExists: false } => PaymentResult.AccountNotFound,
            _ => PaymentResult.InsufficientFunds
        };

        return new PaymentCompleted(Guid.NewGuid(), attempt.OrderId, result, clock.GetUtcNow());
    }
}
