using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Vora.Worker.Connection;
using Vora.Worker.SelfTest;

namespace Vora.Worker;

internal static class WorkerHost
{
    public static IHost Build(IReadOnlyList<string> configurationArgs, LogLevel minimumLevel = LogLevel.Warning)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [.. configurationArgs] });

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(minimumLevel);
        builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
        builder.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

        builder.Services.AddSingleton(WorkerSettings.From(builder.Configuration));
        builder.Services.AddSingleton(SelfTestTimings.Default);
        builder.Services.AddSingleton<IMachine, ThisMachine>();
        builder.Services.AddSingleton<SelfTestRunner>();
        builder.Services.AddSingleton<RegistrationBuilder>();

        return builder.Build();
    }
}
