using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Templates;

namespace Vora.Infrastructure.Workers;

public class ClientTemplateScheduleWorker(IServiceScopeFactory scopeFactory, ILogger<ClientTemplateScheduleWorker> logger) : BackgroundService
{
    private readonly ClientTemplateScheduleWatch _watch = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));

        try
        {
            do
            {
                try
                {
                    await CheckAsync(DateTime.UtcNow);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The active template schedule could not be checked.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal async Task CheckAsync(DateTime nowUtc)
    {
        using var scope = scopeFactory.CreateScope();
        var active = await scope.ServiceProvider.GetRequiredService<IClientTemplateScheduleManager>().GetActiveSchedulesAsync(nowUtc);
        if (!_watch.Changed(active.Select(schedule => schedule.Id).ToList())) return;

        logger.LogInformation("The active template schedule is now {Schedule}; telling the clients.", active.Count > 0 ? active[0].Name : "none");
        await scope.ServiceProvider.GetRequiredService<IClientNotifier>().NotifyClientTemplateConfigurationChangedAsync();
    }
}
