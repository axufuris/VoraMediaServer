using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Jobs;
using Vora.Worker.SelfTest;

namespace Vora.Worker;

internal static class WorkerProgram
{
    public const int Succeeded = 0;
    public const int Failed = 1;
    public const int Misused = 2;

    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        var command = WorkerCommandLine.Parse(args);
        switch (command.Kind)
        {
            case WorkerCommandKind.Help:
                await output.WriteLineAsync(WorkerCommandLine.Usage);
                return Succeeded;
            case WorkerCommandKind.Version:
                await output.WriteLineAsync(WorkerVersion.Current.Describe());
                return Succeeded;
            case WorkerCommandKind.Run:
                return await ServeAsync(command, errors);
            case WorkerCommandKind.SelfTest:
                return await SelfTestAsync(command, output, errors);
            default:
                await errors.WriteLineAsync(command.Problem);
                await errors.WriteLineAsync();
                await errors.WriteLineAsync(WorkerCommandLine.Usage);
                return Misused;
        }
    }

    private static async Task<int> SelfTestAsync(WorkerCommand command, TextWriter output, TextWriter errors)
    {
        using var signals = new StopSignals();
        using var host = WorkerHost.Build(command.Configuration);
        try
        {
            var report = await host.Services.GetRequiredService<SelfTestRunner>().RunAsync(signals.Token);
            await output.WriteAsync(command.Json ? SelfTestJson.Write(report) : SelfTestText.Write(report));
            return report.Passed ? Succeeded : Failed;
        }
        catch (OperationCanceledException) when (signals.Stopped)
        {
            await errors.WriteLineAsync("The self-test was stopped before it finished.");
            return Failed;
        }
    }

    private static async Task<int> ServeAsync(WorkerCommand command, TextWriter errors)
    {
        using var host = WorkerHost.Build(command.Configuration, LogLevel.Information);
        var reading = RunSettings.Read(host.Services.GetRequiredService<IConfiguration>(), Environment.MachineName);
        if (reading.Settings is not { } settings)
        {
            await errors.WriteLineAsync(RunSettings.Guidance(reading.Problems));
            return Misused;
        }

        using var signals = new StopSignals();
        var logger = host.Services.GetRequiredService<ILogger<ServerConnection>>();
        logger.LogInformation("{Worker} starting as {Name}.", WorkerVersion.Current.Describe(), settings.WorkerName);

        WorkerRegistration registration;
        try
        {
            registration = await host.Services.GetRequiredService<RegistrationBuilder>().DetectAsync(settings, signals.Token);
        }
        catch (OperationCanceledException) when (signals.Stopped)
        {
            logger.LogInformation("Stopped before connecting.");
            return Succeeded;
        }

        var http = host.Services.GetRequiredService<IHttpClientFactory>();
        var jobs = new JobRunner(
            JobRunnerSettingsFor(settings, host.Services.GetRequiredService<WorkerSettings>(), registration),
            host.Services.GetRequiredService<IJobProcesses>(),
            () => http.CreateClient(JobRunner.HttpClientName),
            JobTimings.Default,
            host.Services.GetRequiredService<ILogger<JobRunner>>());
        var connection = new ServerConnection(
            settings.ServerUrl,
            () => new SignalRServerLink(settings.HubUrl, settings.JoinToken),
            RunTimings.Default,
            logger,
            jobs);
        return await connection.RunAsync(registration, signals.Token);
    }

    public static JobRunnerSettings JobRunnerSettingsFor(RunSettings settings, WorkerSettings worker, WorkerRegistration registration) => new(
        settings.ServerUrl,
        settings.PathMappings,
        registration.MaxGpuTranscodes,
        registration.MaxCpuTranscodes,
        worker.TempDirectory,
        registration.Accelerators.Select(accelerator => accelerator.ToHardware()).ToList());
}
