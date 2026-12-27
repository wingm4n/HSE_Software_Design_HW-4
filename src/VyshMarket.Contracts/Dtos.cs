namespace VyshMarket.Contracts;

public sealed record CreateOrderRequest(decimal Amount, string Description)
{
    public const int MaxDescriptionLength = 500;
}

public sealed record DepositRequest(decimal Amount);
public sealed record AccountDto(Guid UserId, decimal Balance);
public sealed record OrderDto(Guid Id, Guid UserId, decimal Amount, string Description, string Status);
public sealed record OrderStatusDto(Guid OrderId, string Status);
