using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RabbitMQ.Client;
using VyshMarket.Contracts;
using VyshMarket.Messaging;

namespace VyshMarket.IntegrationTests;

public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MARKET_INTEGRATION") != "1")
            Skip = "Start Compose and set MARKET_INTEGRATION=1.";
    }
}

public sealed class MarketTests : IDisposable
{
    private readonly HttpClient _client = new()
    {
        BaseAddress = new Uri("http://localhost:8080/api/v1/"),
        Timeout = TimeSpan.FromSeconds(10)
    };
    private readonly Guid _user = Guid.NewGuid();

    public MarketTests() => _client.DefaultRequestHeaders.Add("X-User-Id", _user.ToString());
    public void Dispose() => _client.Dispose();

    [LiveFact]
    public async Task InvalidHeadersAndOversizedOrdersNeverReachStorage()
    {
        using var tooLarge = await PostAsync("orders", new CreateOrderRequest(1, new string('a', 50000)), null);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        using var longKey = await PostAsync("orders", new CreateOrderRequest(1, "Item"), new string('k', 101));
        Assert.Equal(HttpStatusCode.BadRequest, longKey.StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<OrderDto[]>("orders"))!);

        _client.DefaultRequestHeaders.Clear();
        using var missing = await _client.GetAsync("orders");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        _client.DefaultRequestHeaders.Add("X-User-Id", Guid.Empty.ToString());
        using var empty = await _client.GetAsync("orders");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [LiveFact]
    public async Task BalanceLimitDoesNotConsumeTheIdempotencyKey()
    {
        await CreateAccountAsync();
        await DepositAsync(Money.Maximum);
        using var overflow = await PostAsync("accounts/deposits", new DepositRequest(0.01m), "cent");
        Assert.Equal(HttpStatusCode.BadRequest, overflow.StatusCode);
        Assert.Equal(Money.Maximum, await BalanceAsync());

        var order = await OrderAsync(0.01m);
        Assert.Equal("FINISHED", await FinalStatusAsync(order.Id));
        await DepositAsync(0.01m, "cent");
        Assert.Equal(Money.Maximum, await BalanceAsync());
    }

    [LiveFact]
    public async Task OrderKeyCannotBeReusedWithDifferentParameters()
    {
        await CreateAccountAsync();
        await DepositAsync(100);
        var created = await OrderAsync(10, "key");
        using var changed = await PostAsync("orders", new CreateOrderRequest(10, "Худи"), "key");
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("FINISHED", await FinalStatusAsync(created.Id));
        Assert.Single((await _client.GetFromJsonAsync<OrderDto[]>("orders"))!);
        Assert.Equal(90m, await BalanceAsync());
    }

    [LiveFact]
    public async Task ValidationAndReceiptReplayPreserveTheBalance()
    {
        using var missing = await PostAsync("accounts/deposits", new DepositRequest(10), "missing");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        await CreateAccountAsync();
        using var invalid = await PostAsync("orders", new CreateOrderRequest(0.001m, "Item"), null);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await DepositAsync(12.34m, "original");
        await DepositAsync(5);
        using var replay = await PostAsync("accounts/deposits", new DepositRequest(12.34m), "original");
        Assert.Equal(12.34m, (await replay.Content.ReadFromJsonAsync<AccountDto>())!.Balance);
        Assert.Equal(17.34m, await BalanceAsync());
        Assert.Empty((await _client.GetFromJsonAsync<OrderDto[]>("orders"))!);
    }

    [LiveFact]
    public async Task DepositsDuringPaymentsPreserveBothSidesOfTheBalance()
    {
        await CreateAccountAsync();
        await DepositAsync(100);
        var orders = Task.WhenAll(Enumerable.Range(0, 6).Select(_ => OrderAsync(10)));
        var deposits = Task.WhenAll(Enumerable.Range(0, 10).Select(_ => DepositAsync(2.50m)));
        await Task.WhenAll(orders, deposits);
        foreach (var order in await orders)
            Assert.Equal("FINISHED", await FinalStatusAsync(order.Id));
        Assert.Equal(65m, await BalanceAsync());
    }

    [LiveFact]
    public async Task ConcurrentDepositsAndOrderRetriesApplyOncePerKey()
    {
        await CreateAccountAsync();
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => DepositAsync(10, "same")));
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => DepositAsync(1)));
        Assert.Equal(20m, await BalanceAsync());

        var orders = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => OrderAsync(15, "same")));
        Assert.Single(orders.Select(x => x.Id).Distinct());
        Assert.Equal("FINISHED", await FinalStatusAsync(orders[0].Id));
        Assert.Equal(5m, await BalanceAsync());
        Assert.Single((await _client.GetFromJsonAsync<OrderDto[]>("orders"))!);
        using var conflict = await PostAsync("accounts/deposits", new DepositRequest(12), "same");
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [LiveFact]
    public async Task CompetingOrdersDoNotOverdrawBalance()
    {
        await CreateAccountAsync();
        await DepositAsync(100);
        var orders = await Task.WhenAll(OrderAsync(80), OrderAsync(80));
        var statuses = await Task.WhenAll(orders.Select(o => FinalStatusAsync(o.Id)));
        Assert.Contains("FINISHED", statuses);
        Assert.Contains("CANCELLED", statuses);
        Assert.Equal(20m, await BalanceAsync());
    }

    [LiveFact]
    public async Task MissingAccountCancelsOrderAndAnotherUserCannotReadIt()
    {
        var order = await OrderAsync(10);
        Assert.Equal("CANCELLED", await FinalStatusAsync(order.Id));
        using var other = new MarketTests();
        using var response = await other._client.GetAsync($"orders/{order.Id}/status");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [LiveFact]
    public async Task RepeatedMessagesCannotChargeAnOrderTwiceOrReopenAFailure()
    {
        await CreateAccountAsync();
        await DepositAsync(50);
        var paid = await OrderAsync(30);
        Assert.Equal("FINISHED", await FinalStatusAsync(paid.Id));
        var failed = await OrderAsync(60);
        Assert.Equal("CANCELLED", await FinalStatusAsync(failed.Id));
        await DepositAsync(100);

        var factory = new ConnectionFactory
        {
            UserName = Environment.GetEnvironmentVariable("MARKET_USER") ?? "market",
            Password = Environment.GetEnvironmentVariable("MARKET_PASSWORD") ?? "market-demo"
        };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        foreach (var order in new[] { paid, failed })
        {
            var request = new PaymentRequested(Guid.NewGuid(), order.Id, _user, order.Amount, DateTimeOffset.UtcNow);
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(request, JsonSerializerOptions.Web);
            for (int i = 0; i < 2; i++)
                await channel.BasicPublishAsync(RabbitBus.Exchange, Routes.Requested, true,
                    new BasicProperties { Persistent = true, MessageId = request.MessageId.ToString() }, body);
        }

        // Let another payment travel through the same queue before checking the balance.
        Assert.Equal("FINISHED", await FinalStatusAsync((await OrderAsync(1)).Id));
        Assert.Equal(119m, await BalanceAsync());
        Assert.Equal("CANCELLED", await FinalStatusAsync(failed.Id));
    }

    private async Task CreateAccountAsync()
    {
        using var response = await _client.PostAsync("accounts", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<decimal> BalanceAsync() =>
        (await _client.GetFromJsonAsync<AccountDto>("accounts/balance"))!.Balance;

    private async Task DepositAsync(decimal amount, string? key = null)
    {
        using var response = await PostAsync("accounts/deposits", new DepositRequest(amount), key);
        response.EnsureSuccessStatusCode();
    }

    private async Task<OrderDto> OrderAsync(decimal amount, string? key = null)
    {
        using var response = await PostAsync("orders", new CreateOrderRequest(amount, "Кружка"), key);
        response.EnsureSuccessStatusCode();
        var order = (await response.Content.ReadFromJsonAsync<OrderDto>())!;
        if (response.StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal("NEW", order.Status);
            Assert.Equal($"/api/v1/orders/{order.Id}/status", response.Headers.Location?.ToString());
        }
        return order;
    }

    private async Task<HttpResponseMessage> PostAsync<T>(string path, T body, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (key != null)
            request.Headers.Add("Idempotency-Key", key);
        return await _client.SendAsync(request);
    }

    private async Task<string> FinalStatusAsync(Guid id)
    {
        for (int i = 0; i < 150; i++)
        {
            var result = await _client.GetFromJsonAsync<OrderStatusDto>($"orders/{id}/status");
            if (result!.Status != "NEW")
                return result.Status;
            await Task.Delay(200);
        }
        throw new TimeoutException($"Order {id} is still NEW.");
    }
}
