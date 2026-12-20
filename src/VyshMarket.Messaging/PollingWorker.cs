using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VyshMarket.Messaging;

public static class RetryPolicy
{
    public static int Seconds(int failures) => Math.Min(30, 1 << Math.Clamp(failures - 1, 0, 5));
}

public abstract class PollingWorker(IOptions<RabbitOptions> options, ILogger logger) : BackgroundService
{
    protected abstract Task<bool> ProcessNextAsync(CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool worked = await ProcessNextAsync(stoppingToken);
                failures = 0;
                if (!worked)
                    await Task.Delay(options.Value.PollMilliseconds, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                int delay = RetryPolicy.Seconds(++failures);
                logger.LogError(error, "Worker failed. Retrying in {Delay}s", delay);
                await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
            }
        }
    }
}
