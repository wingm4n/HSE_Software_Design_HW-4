using VyshMarket.Contracts;

namespace VyshMarket.OrdersService;

public enum Creation { Created, Replayed, Conflict, InvalidAmount, InvalidDescription }
public sealed record OrderCreation(Creation Result, OrderDto? Order = null);

public sealed class OrderService(IOrderRepository orders, TimeProvider clock) : IOrderService
{
    public async Task<OrderCreation> CreateAsync(Guid userId, CreateOrderRequest request, string? key, CancellationToken ct)
    {
        if (!Money.IsValid(request.Amount))
            return new OrderCreation(Creation.InvalidAmount);

        if (string.IsNullOrWhiteSpace(request.Description) ||
            request.Description.Length > CreateOrderRequest.MaxDescriptionLength || request.Description.Contains('\0'))
            return new OrderCreation(Creation.InvalidDescription);

        var order = new OrderDto(Guid.NewGuid(), userId, request.Amount, request.Description, "NEW");
        var message = new PaymentRequested(Guid.NewGuid(), order.Id, userId, order.Amount, clock.GetUtcNow());

        var (saved, created) = await orders.CreateAsync(order, message, key, ct);
        if (created)
            return new OrderCreation(Creation.Created, saved);

        return saved.Amount == request.Amount && saved.Description == request.Description
            ? new OrderCreation(Creation.Replayed, saved)
            : new OrderCreation(Creation.Conflict);
    }

    public Task<IReadOnlyList<OrderDto>> ListAsync(Guid userId, CancellationToken ct) =>
        orders.ListAsync(userId, ct);

    public Task<OrderStatusDto?> FindAsync(Guid userId, Guid orderId, CancellationToken ct) =>
        orders.FindAsync(userId, orderId, ct);
}
