using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Integrations;
using Vora.Application.Updates;

namespace Vora.Infrastructure.Workers;

public sealed class ServerUpdateCheckWorker(
    ServerInstall install,
    ServerUpdateChecker checker,
    ServerUpdateState state,
    RunningServerVersion running,
    IOutgoingWebhookPublisher webhooks,
    TimeProvider clock,
    ILogger<ServerUpdateCheckWorker> logger) : BackgroundService
{
    public static readonly TimeSpan FirstCheckAfter = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(8);

    private string? _announced;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstCheckAfter, clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await CheckOnceAsync(stoppingToken);
                await Task.Delay(CheckEvery, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public async Task CheckOnceAsync(CancellationToken stoppingToken)
    {
        if (install.CanUpdate)
        {
            var check = await checker.CheckAsync(stoppingToken);
            await AnnounceAsync(check.Found?.Version, check.Found?.ReleasePage, stoppingToken);
            return;
        }

        if (!await WantedAsync(stoppingToken)) return;
        try
        {
            var release = await checker.NewerReleaseAsync(stoppingToken);
            state.RecordRelease(release?.Version);
            await AnnounceAsync(release?.Version, release?.ReleasePage, stoppingToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                       || ex is TaskCanceledException && !stoppingToken.IsCancellationRequested)
        {
            logger.LogDebug("Checking GitHub for a newer Vora release failed: {Reason}", ex.Message);
        }
    }

    private async Task<bool> WantedAsync(CancellationToken stoppingToken)
    {
        try
        {
            return await webhooks.WantsAsync(OutgoingWebhookEvents.UpdateAvailable, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug("The outgoing webhooks couldn't be read, so GitHub wasn't asked about a new release: {Reason}", ex.Message);
            return false;
        }
    }

    private async Task AnnounceAsync(string? version, string? releasePage, CancellationToken stoppingToken)
    {
        if (version == null || string.Equals(version, _announced, StringComparison.Ordinal)) return;
        if (!await WantedAsync(stoppingToken)) return;
        _announced = version;
        webhooks.Publish(OutgoingWebhookEvents.UpdateAvailable, new UpdateEventData(version, running.Version, releasePage));
    }
}
