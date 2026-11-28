using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Iptv;

namespace Vora.Infrastructure.Workers;

public class LiveSessionWatchdogWorker : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);

    private readonly ITimeshiftCoordinator _coordinator;
    private readonly ILogger<LiveSessionWatchdogWorker> _logger;

    public LiveSessionWatchdogWorker(ITimeshiftCoordinator coordinator, ILogger<LiveSessionWatchdogWorker> logger)
    {
        _coordinator = coordinator;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await _coordinator.RelaunchStalledAsync(TimeshiftCoordinator.StallLimit, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Checking live sessions for stalls failed.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
