using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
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
                await errors.WriteLineAsync(WorkerCommandLine.RunNotAvailable);
                return Misused;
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
        using var stopping = new CancellationTokenSource();
        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = true;
            stopping.Cancel();
        }
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);

        using var host = WorkerHost.Build(command.Configuration);
        try
        {
            var report = await host.Services.GetRequiredService<SelfTestRunner>().RunAsync(stopping.Token);
            await output.WriteAsync(command.Json ? SelfTestJson.Write(report) : SelfTestText.Write(report));
            return report.Passed ? Succeeded : Failed;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await errors.WriteLineAsync("The self-test was stopped before it finished.");
            return Failed;
        }
    }
}
