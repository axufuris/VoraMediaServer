using Microsoft.Extensions.Hosting;
using Vora.Application.Updates;

namespace Vora.Infrastructure.Workers;

public sealed class ServerUpdateCheckWorker(ServerInstall install, ServerUpdateChecker checker, TimeProvider clock) : BackgroundService
{
    public static readonly TimeSpan FirstCheckAfter = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(8);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!install.CanUpdate) return;
        try
        {
            await Task.Delay(FirstCheckAfter, clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await checker.CheckAsync(stoppingToken);
                await Task.Delay(CheckEvery, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
