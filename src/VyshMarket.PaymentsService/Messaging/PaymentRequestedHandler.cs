using VyshMarket.Contracts;
using VyshMarket.Messaging;

namespace VyshMarket.PaymentsService;

public sealed class PaymentRequestedHandler(IPaymentRepository payments) : IMessageHandler<PaymentRequested>
{
    public Task<bool> HandleAsync(PaymentRequested message, CancellationToken ct)
    {
        if (message.MessageId == Guid.Empty || message.OrderId == Guid.Empty || message.UserId == Guid.Empty ||
            message.CreatedAt == default || !Money.IsValid(message.Amount))
            return Task.FromResult(false);

        return payments.ReceiveAsync(message, ct);
    }
}
