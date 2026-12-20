using Microsoft.Extensions.Options;
using VyshMarket.Messaging;

namespace VyshMarket.PaymentsService;

internal sealed class InboxProcessor(IServiceScopeFactory scopes, IOptions<RabbitOptions> options,
    ILogger<InboxProcessor> log) : PollingWorker(options, log)
{
    protected override async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPaymentService>().ProcessNextAsync(ct);
    }
}
