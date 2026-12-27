using VyshMarket.Contracts;

namespace VyshMarket.OrdersService;

public interface IOrderRepository
{
    Task<(OrderDto Order, bool Created)> CreateAsync(
        OrderDto order, PaymentRequested message, string? key, CancellationToken ct);
    Task<IReadOnlyList<OrderDto>> ListAsync(Guid userId, CancellationToken ct);
    Task<OrderStatusDto?> FindAsync(Guid userId, Guid orderId, CancellationToken ct);
    Task<bool> CompleteAsync(Guid id, string status, CancellationToken ct);
}
