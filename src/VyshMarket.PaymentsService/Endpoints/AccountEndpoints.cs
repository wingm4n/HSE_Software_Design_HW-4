using Microsoft.AspNetCore.Mvc;
using VyshMarket.Api;
using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService;

internal static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        var group = app.UserGroup("/api/v1/accounts").WithTags("Accounts");
        group.MapPost("/", CreateAsync).Produces<AccountDto>(201).ProducesProblem(409);
        group.MapGet("/balance", GetBalanceAsync).Produces<AccountDto>().Produces(404);
        group.MapPost("/deposits", DepositAsync)
            .Produces<AccountDto>()
            .Produces(404)
            .ProducesProblem(400)
            .ProducesProblem(409)
            .Produces(413);
    }

    private static async Task<IResult> CreateAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        IAccountService accounts, CancellationToken ct)
    {
        bool created = await accounts.CreateAsync(userId, ct);
        return created
            ? Results.Created("/api/v1/accounts/balance", new AccountDto(userId, 0))
            : Results.Problem("Account already exists.", statusCode: 409);
    }

    private static async Task<IResult> GetBalanceAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        IAccountService accounts, CancellationToken ct)
    {
        var account = await accounts.FindAsync(userId, ct);
        return account == null ? Results.NotFound() : Results.Ok(account);
    }

    private static async Task<IResult> DepositAsync([FromHeader(Name = "X-User-Id")] Guid userId,
        DepositRequest request, IAccountService accounts, CancellationToken ct,
        [FromHeader(Name = "Idempotency-Key")] string? key = null)
    {
        var result = await accounts.DepositAsync(userId, request.Amount, key, ct);
        return result.Outcome switch
        {
            DepositOutcome.Applied or DepositOutcome.Replayed => Results.Ok(new AccountDto(userId, result.Balance)),
            DepositOutcome.NotFound => Results.NotFound(),
            DepositOutcome.Conflict => Results.Problem("Key already used for another deposit.", statusCode: 409),
            DepositOutcome.Invalid => Results.Problem("Invalid deposit amount.", statusCode: 400),
            DepositOutcome.Overflow => Results.Problem("Balance limit exceeded.", statusCode: 400),
            _ => throw new InvalidOperationException("Unknown deposit result.")
        };
    }
}
