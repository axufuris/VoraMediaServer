using System.Runtime.Versioning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Hosting;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Hosting;
using Vora.Worker.Jobs;
using Vora.Worker.SelfTest;
using Vora.Worker.Setup;
using Vora.Worker.Updates;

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
            case WorkerCommandKind.CheckServer:
                return await CheckServerAsync(command, output, errors);
            case WorkerCommandKind.WriteSettings:
                return await WriteSettingsAsync(command, output, errors);
            case WorkerCommandKind.InstallService:
                return await InstallServiceAsync(command, output, errors);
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

    private static IConfiguration SetupConfiguration(WorkerCommand command) =>
        new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine([.. command.Configuration]).Build();

    private static IConfiguration WithSavedJoinToken(IConfiguration given)
    {
        if (!string.IsNullOrWhiteSpace(given[RunSettings.JoinTokenKey]) || !File.Exists(WorkerService.SettingsFile)) return given;
        try
        {
            var saved = new ConfigurationBuilder().AddJsonFile(WorkerService.SettingsFile, optional: true).Build()[RunSettings.JoinTokenKey];
            return string.IsNullOrWhiteSpace(saved)
                ? given
                : new ConfigurationBuilder().AddConfiguration(given).AddInMemoryCollection([new(RunSettings.JoinTokenKey, saved)]).Build();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return given;
        }
    }

    private static async Task<int> CheckServerAsync(WorkerCommand command, TextWriter output, TextWriter errors)
    {
        var reading = RunSettings.Read(WithSavedJoinToken(SetupConfiguration(command)), Environment.MachineName);
        if (reading.Settings is not { } settings)
        {
            await errors.WriteLineAsync(RunSettings.Guidance(reading.Problems));
            return Misused;
        }

        using var signals = new StopSignals();
        var result = await ServerCheck.RunAsync(settings, () => new SignalRServerLink(settings.HubUrl, settings.JoinToken), WorkerVersion.Current.Version, ServerCheck.Timeout, signals.Token);
        await output.WriteLineAsync(result.Message);
        return (int)result.Outcome;
    }

    private static async Task<int> WriteSettingsAsync(WorkerCommand command, TextWriter output, TextWriter errors)
    {
        var configuration = SetupConfiguration(command);
        var values = configuration["Setup:Values"];
        if (string.IsNullOrWhiteSpace(values) || !File.Exists(values))
        {
            await errors.WriteLineAsync("write-settings needs --Setup:Values=<file> naming a file of Key=Value lines.");
            return Misused;
        }

        var file = configuration["Setup:SettingsFile"] is { Length: > 0 } chosen ? chosen : WorkerService.SettingsFile;
        var result = SettingsWriter.Write(file, await File.ReadAllLinesAsync(values), Environment.GetEnvironmentVariable(SettingsWriter.JoinTokenVariable), Environment.MachineName);
        if (!result.Written)
        {
            foreach (var problem in result.Problems) await errors.WriteLineAsync(problem);
            return Misused;
        }
        await output.WriteLineAsync($"Saved {file}.");
        return Succeeded;
    }

    private static async Task<int> InstallServiceAsync(WorkerCommand command, TextWriter output, TextWriter errors)
    {
        if (!OperatingSystem.IsWindows())
        {
            await errors.WriteLineAsync("install-service sets up Windows services; on Linux run the worker image.");
            return Misused;
        }

        var configuration = SetupConfiguration(command);
        var paths = new ServicePaths(
            configuration["Setup:AppFolder"] is { Length: > 0 } app ? app : AppContext.BaseDirectory,
            WorkerService.DataFolder);
        var request = new ServiceInstallRequest(
            configuration["Setup:Account"]?.Trim() is { Length: > 0 } account ? account : null,
            Environment.GetEnvironmentVariable(ServiceInstaller.PasswordVariable),
            string.Equals(configuration["Setup:KeepAccount"], "true", StringComparison.OrdinalIgnoreCase),
            !string.Equals(configuration["Setup:Start"], "false", StringComparison.OrdinalIgnoreCase));
        return new ServiceInstaller(paths, output).Install(request);
    }

    private static async Task<int> ServeAsync(WorkerCommand command, TextWriter errors)
    {
        using var host = WorkerHost.Build(command.Configuration, LogLevel.Information);
        if (WorkerService.IsRunningAsService && OperatingSystem.IsWindows())
        {
            return await ServeAsServiceAsync(host);
        }

        var reading = RunSettings.Read(host.Services.GetRequiredService<IConfiguration>(), Environment.MachineName);
        if (reading.Settings is not { } settings)
        {
            await errors.WriteLineAsync(RunSettings.Guidance(reading.Problems));
            return Misused;
        }

        using var signals = new StopSignals();
        return (await ConnectAndServeAsync(host, settings, signals.Token)).ExitCode;
    }

    [SupportedOSPlatform("windows")]
    private static async Task<int> ServeAsServiceAsync(IHost host)
    {
        await host.StartAsync();
        var logger = host.Services.GetRequiredService<ILogger<ServerConnection>>();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

        int exitCode;
        var reading = RunSettings.Read(host.Services.GetRequiredService<IConfiguration>(), Environment.MachineName);
        if (reading.Settings is not { } settings)
        {
            logger.LogError("{Guidance}Fix {File} (or run the worker's Settings from the Start menu), then start the VoraWorker service.", RunSettings.Guidance(reading.Problems), WorkerService.SettingsFile);
            exitCode = Succeeded;
        }
        else
        {
            var served = await ConnectAndServeAsync(host, settings, stopping);
            exitCode = served.ExitCode;
            if (served.RefusingServerVersion is { } serverVersion) await FollowServerAsync(host, serverVersion, stopping);
        }

        WorkerService.ReportExitCode(host, exitCode);
        await host.StopAsync();
        return exitCode;
    }

    [SupportedOSPlatform("windows")]
    private static async Task FollowServerAsync(IHost host, string serverVersion, CancellationToken stopping)
    {
        using var http = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
        http.Timeout = ServerVersionFollower.DownloadTimeout;
        var settings = FollowSettings.Read(
            host.Services.GetRequiredService<IConfiguration>(),
            new ServicePaths(AppContext.BaseDirectory, WorkerService.DataFolder).Updates,
            ServicePlan.UpdateService);
        var follower = new ServerVersionFollower(
            http,
            settings,
            new WindowsUpdateServiceStarter(),
            WorkerVersion.Current.Version,
            TimeProvider.System,
            host.Services.GetRequiredService<ILogger<ServerVersionFollower>>());
        await follower.FollowAsync(serverVersion, stopping);
    }

    private static async Task<ServeResult> ConnectAndServeAsync(IHost host, RunSettings settings, CancellationToken stopping)
    {
        var logger = host.Services.GetRequiredService<ILogger<ServerConnection>>();
        logger.LogInformation("{Worker} starting as {Name}.", WorkerVersion.Current.Describe(), settings.WorkerName);
        using var keepAwake = StartChildProcessGuards(logger, stopping);

        WorkerRegistration registration;
        try
        {
            registration = await host.Services.GetRequiredService<RegistrationBuilder>().DetectAsync(settings, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            logger.LogInformation("Stopped before connecting.");
            return new ServeResult(Succeeded, null);
        }

        var http = host.Services.GetRequiredService<IHttpClientFactory>();
        var jobs = new JobRunner(
            JobRunnerSettingsFor(settings, host.Services.GetRequiredService<WorkerSettings>(), registration),
            host.Services.GetRequiredService<IJobProcesses>(),
            () => http.CreateClient(JobRunner.HttpClientName),
            JobTimings.Default,
            host.Services.GetRequiredService<ILogger<JobRunner>>(),
            host.Services.GetRequiredService<ISpeechProcess>());
        var connection = new ServerConnection(
            settings.ServerUrl,
            () => new SignalRServerLink(settings.HubUrl, settings.JoinToken),
            RunTimings.Default,
            logger,
            jobs);
        var exitCode = await connection.RunAsync(registration, stopping);
        return new ServeResult(exitCode, connection.RefusingServerVersion);
    }

    private sealed record ServeResult(int ExitCode, string? RefusingServerVersion);

    private static IDisposable? StartChildProcessGuards(ILogger logger, CancellationToken stopping)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        foreach (var leftover in ChildProcessJob.EndLeftoverTools(AppContext.BaseDirectory))
        {
            logger.LogWarning("Ended {Process}, left running by an earlier run of the worker.", leftover);
        }

        if (!ChildProcessJob.Enter())
        {
            logger.LogWarning("Could not put the worker in a Windows job object, so a transcode may keep running if the worker stops unexpectedly.");
        }

        var blocker = new SleepBlocker(KeepAwake.Reason);
        _ = KeepAwake.RunAsync(blocker, _ => Task.FromResult(ChildProcessJob.ActiveChildren() > 0), KeepAwake.Interval, logger, stopping);
        return blocker;
    }

    public static JobRunnerSettings JobRunnerSettingsFor(RunSettings settings, WorkerSettings worker, WorkerRegistration registration) => new(
        settings.ServerUrl,
        settings.PathMappings,
        registration.MaxGpuTranscodes,
        registration.MaxCpuTranscodes,
        worker.TempDirectory,
        registration.Accelerators.Select(accelerator => accelerator.ToHardware()).ToList());
}
