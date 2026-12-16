using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming;
using Vora.Transcoding.Hosting;

namespace Vora.Infrastructure.Workers;

public sealed class WindowsKeepAwakeWorker(IServiceScopeFactory scopeFactory, ILogger<WindowsKeepAwakeWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PlayingWithin = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var blocker = new SleepBlocker(KeepAwake.Reason);
        await KeepAwake.RunAsync(blocker, IsBusyAsync, KeepAwake.Interval, logger, stoppingToken);
    }

    private async Task<bool> IsBusyAsync(CancellationToken cancellationToken)
    {
        if (ChildProcessJob.ActiveChildren() > 0)
        {
            return true;
        }

        using var scope = scopeFactory.CreateScope();
        var streams = scope.ServiceProvider.GetRequiredService<IStreamRepository>();
        return (await streams.GetProjectedActiveStreamsAsync(PlayingWithin, s => s.Id)).Any();
    }
}
