namespace VyshMarket.Messaging;

public interface IMessageHandler<in T>
{
    Task<bool> HandleAsync(T message, CancellationToken ct);
}
