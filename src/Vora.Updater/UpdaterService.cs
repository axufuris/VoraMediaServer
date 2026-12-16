using System.Runtime.Versioning;
using System.ServiceProcess;

namespace Vora.Updater;

[SupportedOSPlatform("windows")]
internal sealed class UpdaterService : ServiceBase
{
    private readonly Func<CancellationToken, Task<int>> _run;
    private readonly CancellationTokenSource _stopping = new();

    public UpdaterService(string serviceName, Func<CancellationToken, Task<int>> run)
    {
        ServiceName = serviceName;
        CanStop = true;
        _run = run;
    }

    protected override void OnStart(string[] args) => _ = RunThenStopAsync();

    protected override void OnStop() => _stopping.Cancel();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _stopping.Dispose();
        base.Dispose(disposing);
    }

    private async Task RunThenStopAsync()
    {
        ExitCode = await _run(_stopping.Token);
        Stop();
    }
}
