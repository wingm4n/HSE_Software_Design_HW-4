using Microsoft.AspNetCore.Mvc;
using VyshMarket.Api;
using VyshMarket.Contracts;

namespace VyshMarket.OrdersService;

internal static class OrderEndpoints
{
    public static void MapOrderEndpoints(this WebApplication app)
    {
        var group = app.UserGroup("/api/v1/orders").WithTags("Orders");
        group.MapPost("/", CreateAsync)
            .Produces<OrderDto>(201)
            .Produces<OrderDto>()
            .ProducesProblem(400)
            .ProducesProblem(409)
            .Produces(413);
        group.MapGet("/", ListAsync);
        group.MapGet("/{id:guid}/status", GetStatusAsync).Produces<OrderStatusDto>().Produces(404);
    }

    private static Task<IReadOnlyList<OrderDto>> ListAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        IOrderService orders, CancellationToken ct) => orders.ListAsync(userId, ct);

    private static async Task<IResult> GetStatusAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        Guid id, IOrderService orders, CancellationToken ct)
    {
        var order = await orders.FindAsync(userId, id, ct);
        return order == null ? Results.NotFound() : Results.Ok(order);
    }

    private static async Task<IResult> CreateAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        CreateOrderRequest request, IOrderService orders, CancellationToken ct,
        [FromHeader(Name = "Idempotency-Key")] string? key = null)
    {
        var result = await orders.CreateAsync(userId, request, key, ct);
        return result.Result switch
        {
            Creation.Created => Results.Created($"/api/v1/orders/{result.Order!.Id}/status", result.Order),
            Creation.Replayed => Results.Ok(result.Order),
            Creation.Conflict => Results.Problem("Key already used for another order.", statusCode: 409),
            Creation.InvalidAmount => Results.Problem("Invalid order amount.", statusCode: 400),
            Creation.InvalidDescription => Results.Problem(
                $"Enter a description of 1–{CreateOrderRequest.MaxDescriptionLength} characters.", statusCode: 400),
            _ => throw new InvalidOperationException("Unknown order creation result.")
        };
    }
}
