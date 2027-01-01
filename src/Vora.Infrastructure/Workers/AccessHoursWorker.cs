using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Users.AccessHours;

namespace Vora.Infrastructure.Workers;

public class AccessHoursWorker(IProfileHours hours, IServiceScopeFactory scopeFactory, ILogger<AccessHoursWorker> logger) : BackgroundService
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckEvery);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await hours.RefreshAsync();
                    if (hours.Closed().Count == 0) continue;

                    using var scope = scopeFactory.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IClosedProfileStreams>().StopAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Streams outside a profile's allowed hours could not be stopped.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
