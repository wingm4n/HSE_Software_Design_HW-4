using VyshMarket.Contracts;

namespace VyshMarket.OrdersService;

public interface IOrderService
{
    Task<OrderCreation> CreateAsync(Guid userId, CreateOrderRequest request, string? key, CancellationToken ct);
    Task<IReadOnlyList<OrderDto>> ListAsync(Guid userId, CancellationToken ct);
    Task<OrderStatusDto?> FindAsync(Guid userId, Guid orderId, CancellationToken ct);
}
