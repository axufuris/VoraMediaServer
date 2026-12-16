using Microsoft.Extensions.Hosting.WindowsServices;

namespace Vora.Api.Extensions;

public static class VoraHostOptions
{
    public const string WindowsServiceName = "Vora";

    public static bool StartupTasksRunAtHostStart => WindowsServiceHelpers.IsWindowsService();

    public static WebApplicationOptions For(string[] args) => new()
    {
        Args = args,
        ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
    };
}

public sealed class StartupTasksAtHostStart(IServiceProvider services, IHostEnvironment environment) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => StartupTaskExtensions.RunAsync(services, environment);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
