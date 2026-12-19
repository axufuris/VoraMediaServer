using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Iptv;
using Vora.Application.Settings;

namespace Vora.Infrastructure.Workers;

public class ProgramReminderWorker(IServiceScopeFactory scopeFactory, ILogger<ProgramReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await SendDueAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Program reminders could not be sent.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SendDueAsync()
    {
        using var scope = scopeFactory.CreateScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        if (!settings.EnableLiveTv) return;

        var sent = await scope.ServiceProvider.GetRequiredService<IProgramReminderManager>().SendDueAsync();
        if (sent > 0) logger.LogInformation("Sent {Count} program reminder(s).", sent);
    }
}
