using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Workers;

namespace Vora.Infrastructure.Workers;

public sealed class TranscodeWorkerWatchdog(IWorkerRegistry registry, IWorkerJobs jobs, IWorkerListening listening, TimeProvider clock, ILogger<TranscodeWorkerWatchdog> logger) : BackgroundService
{
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    foreach (var gone in registry.RemoveSilentWorkers())
                    {
                        var reason = $"transcode worker {gone.Name} stopped sending heartbeats";
                        jobs.WorkerLeft(gone.ConnectionId, reason);
                        listening.WorkerLeft(gone.ConnectionId, reason);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Checking the transcode workers' heartbeats failed.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
