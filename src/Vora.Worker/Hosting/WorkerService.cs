using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace Vora.Worker.Hosting;

internal static class WorkerService
{
    public const string Name = "VoraWorker";
    public const string SettingsFileName = "worker.json";
    public const int KeepLogDays = 14;

    public static bool IsRunningAsService => WindowsServiceHelpers.IsWindowsService();

    public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Vora Worker");

    public static string SettingsFile => Path.Combine(DataFolder, SettingsFileName);

    public static string LogFolder => Path.Combine(DataFolder, "logs");

    [SupportedOSPlatform("windows")]
    public static void ReportExitCode(IHost host, int exitCode)
    {
        if (host.Services.GetService(typeof(IHostLifetime)) is ServiceBase service)
        {
            service.ExitCode = exitCode;
        }
    }
}
