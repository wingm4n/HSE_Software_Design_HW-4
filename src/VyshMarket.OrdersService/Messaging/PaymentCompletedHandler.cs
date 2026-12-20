using VyshMarket.Contracts;
using VyshMarket.Messaging;

namespace VyshMarket.OrdersService;

public sealed class PaymentCompletedHandler(IOrderRepository orders) : IMessageHandler<PaymentCompleted>
{
    public Task<bool> HandleAsync(PaymentCompleted message, CancellationToken ct)
    {
        if (message.MessageId == Guid.Empty || message.OrderId == Guid.Empty ||
            message.CreatedAt == default || !Enum.IsDefined(message.Result))
            return Task.FromResult(false);

        string status = message.Result == PaymentResult.Succeeded ? "FINISHED" : "CANCELLED";
        return orders.CompleteAsync(message.OrderId, status, ct);
    }
}
