using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Vora.Api.Extensions;

namespace Vora.Api.Tests;

public class StartupTasksAtHostStartTests
{
    private sealed class EarlierWorker : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task As_a_windows_service_the_startup_tasks_run_before_every_other_hosted_service_and_the_web_server()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Services.AddHostedService<EarlierWorker>();
        builder.Services.AddStartupTasksAtHostStart();
        await using var app = builder.Build();

        var hosted = app.Services.GetServices<IHostedService>().Select(service => service.GetType().Name).ToList();

        hosted[0].Should().Be(nameof(StartupTasksAtHostStart));
        hosted.Should().Contain([nameof(EarlierWorker), "GenericWebHostService"]);
    }

    [Fact]
    public void Outside_a_windows_service_the_startup_tasks_run_before_the_host_starts_as_in_docker()
    {
        VoraHostOptions.StartupTasksRunAtHostStart.Should().BeFalse();
    }
}
