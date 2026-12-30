using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Templates;
using Vora.Domain.Entities.Templates;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public class ClientTemplateScheduleWorkerTests
{
    [Fact]
    public async Task Clients_are_told_once_when_a_schedule_starts_and_once_when_it_ends()
    {
        var schedules = Substitute.For<IClientTemplateScheduleManager>();
        var notifier = Substitute.For<IClientNotifier>();
        var services = new ServiceCollection().AddSingleton(schedules).AddSingleton(notifier).BuildServiceProvider();
        using var worker = new ClientTemplateScheduleWorker(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ClientTemplateScheduleWorker>.Instance);

        var starts = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var ends = starts.AddDays(2);
        var schedule = new ClientTemplateSchedule { Id = Guid.NewGuid(), TemplateId = "vora-velvet", Name = "Christmas", StartsAtUtc = starts, EndsAtUtc = ends };
        schedules.GetActiveSchedulesAsync(Arg.Any<DateTime>())
            .Returns(call => call.Arg<DateTime>() >= starts && call.Arg<DateTime>() < ends ? [schedule] : []);

        await worker.CheckAsync(starts.AddMinutes(-1));
        await notifier.DidNotReceive().NotifyClientTemplateConfigurationChangedAsync();

        await worker.CheckAsync(starts);
        await worker.CheckAsync(starts.AddMinutes(1));
        await notifier.Received(1).NotifyClientTemplateConfigurationChangedAsync();

        await worker.CheckAsync(ends);
        await worker.CheckAsync(ends.AddMinutes(1));
        await notifier.Received(2).NotifyClientTemplateConfigurationChangedAsync();
    }
}
