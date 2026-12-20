using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

public interface IPaymentRepository
{
    Task<bool> ReceiveAsync(PaymentRequested request, CancellationToken ct);
    Task<bool> ProcessNextAsync(Func<DebitAttempt, PaymentCompleted> createResult, CancellationToken ct);
}
