using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Updates;

namespace Vora.Infrastructure.Workers;

public sealed class AutomaticServerUpdateWorker(
    ServerInstall install,
    AutomaticServerUpdater updater,
    TimeProvider clock,
    ILogger<AutomaticServerUpdateWorker> logger) : BackgroundService
{
    public static readonly TimeSpan FirstTickAfter = ServerUpdateCheckWorker.FirstCheckAfter + TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!install.CanUpdate) return;
        try
        {
            await Task.Delay(FirstTickAfter, clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await updater.TickAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Checking whether to update Vora automatically failed");
                }
                await Task.Delay(AutomaticServerUpdater.CheckEvery, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
