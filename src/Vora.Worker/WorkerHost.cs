using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Logging.EventLog;
using Vora.Transcoding.Hosting;
using Vora.Worker.Connection;
using Vora.Worker.Hosting;
using Vora.Worker.Jobs;
using Vora.Worker.SelfTest;

namespace Vora.Worker;

internal static class WorkerHost
{
    public const string HttpClientLogCategory = "System.Net.Http.HttpClient";

    private static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(5);

    public static IHost Build(IReadOnlyList<string> configurationArgs, LogLevel minimumLevel = LogLevel.Warning)
    {
        var service = WorkerService.IsRunningAsService;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = [.. configurationArgs],
            ContentRootPath = service ? AppContext.BaseDirectory : null
        });
        if (service)
        {
            ConfigFiles.AddBeforeEnvironment(builder.Configuration, WorkerService.SettingsFile, optional: true);
        }

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(minimumLevel);
        builder.Logging.AddFilter(HttpClientLogCategory, LogLevel.Warning);
        builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
        builder.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        if (service && OperatingSystem.IsWindows())
        {
            AddServiceHosting(builder);
        }

        builder.Services.AddSingleton(WorkerSettings.From(builder.Configuration));
        builder.Services.AddSingleton(SelfTestTimings.Default);
        builder.Services.AddSingleton<IMachine, ThisMachine>();
        builder.Services.AddSingleton<SelfTestRunner>();
        builder.Services.AddSingleton<RegistrationBuilder>();
        builder.Services.AddSingleton<IJobProcesses, FfmpegJobProcesses>();
        builder.Services.AddSingleton<ISpeechProcess, WhisperProcess>();
        builder.Services.AddHttpClient(JobRunner.HttpClientName, client => client.Timeout = UploadTimeout);

        return builder.Build();
    }

    [SupportedOSPlatform("windows")]
    private static void AddServiceHosting(HostApplicationBuilder builder)
    {
        builder.Services.AddWindowsService(options => options.ServiceName = WorkerService.Name);
        builder.Logging.AddProvider(new DailyFileLoggerProvider(WorkerService.LogFolder, WorkerService.KeepLogDays, TimeProvider.System));
        builder.Logging.AddEventLog(settings =>
        {
            settings.SourceName = WorkerService.Name;
            settings.Filter = (_, level) => level >= LogLevel.Warning;
        });
    }
}
