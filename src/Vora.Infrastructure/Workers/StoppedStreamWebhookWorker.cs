using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Streaming;

namespace Vora.Infrastructure.Workers;

public class StoppedStreamWebhookWorker(
    IServiceScopeFactory scopes,
    IOutgoingWebhookPublisher webhooks,
    IServerPlaybackTracker musicPlayback,
    ILogger<StoppedStreamWebhookWorker> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    if (!await webhooks.WantsAsync(OutgoingWebhookEvents.PlaybackStopped, stoppingToken)) continue;

                    musicPlayback.Sweep();
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IStreamManager>().EndDeadSessionsAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Couldn't look for streams that stopped without saying so.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
