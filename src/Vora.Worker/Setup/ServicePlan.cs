using Vora.Transcoding.Hosting.Setup;

namespace Vora.Worker.Setup;

internal sealed record ServicePaths(string AppFolder, string DataFolder)
{
    public string WorkerExe => Join(AppFolder, "Vora.Worker.exe");

    public string UpdaterExe => Join(Join(AppFolder, "updater"), "Vora.Updater.exe");

    public string Updates => Join(DataFolder, "updates");

    public string Logs => Join(DataFolder, "logs");

    public string Temp => Join(DataFolder, "temp");

    private static string Join(string folder, string name) => ServiceSecurity.Join(folder, name);
}

internal static class ServicePlan
{
    public const string WorkerService = "VoraWorker";
    public const string UpdateService = "VoraWorkerUpdate";
    public const string VirtualAccount = $@"NT SERVICE\{WorkerService}";

    public static IReadOnlyList<ToolCommand> Services(ServicePaths paths, bool workerExists, bool updateExists)
    {
        var workerBinary = $"\"{paths.WorkerExe}\" run";
        var updateBinary = $"\"{paths.UpdaterExe}\" --product worker --updates \"{paths.Updates}\" --service";
        return
        [
            workerExists
                ? ToolCommand.Sc("config", WorkerService, "binPath=", workerBinary, "start=", "delayed-auto", "DisplayName=", "Vora Transcode Worker")
                : ToolCommand.Sc("create", WorkerService, "binPath=", workerBinary, "start=", "delayed-auto", "obj=", VirtualAccount, "DisplayName=", "Vora Transcode Worker"),
            ToolCommand.Sc("description", WorkerService, "Runs transcodes for a Vora server on this PC's GPU."),
            ToolCommand.Sc("failure", WorkerService, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000"),
            ToolCommand.Sc("failureflag", WorkerService, "1"),
            ToolCommand.Sc("sidtype", WorkerService, "unrestricted"),
            updateExists
                ? ToolCommand.Sc("config", UpdateService, "binPath=", updateBinary, "start=", "demand", "obj=", "LocalSystem", "DisplayName=", "Vora Transcode Worker Update")
                : ToolCommand.Sc("create", UpdateService, "binPath=", updateBinary, "start=", "demand", "obj=", "LocalSystem", "DisplayName=", "Vora Transcode Worker Update"),
            ToolCommand.Sc("description", UpdateService, "Installs a signed Vora Transcode Worker update when the worker asks for one."),
            ToolCommand.Sc("sdset", UpdateService, ServiceSecurity.StartableBy(ServiceSecurity.ServiceSid(WorkerService)))
        ];
    }

    public static IReadOnlyList<ToolCommand> Folders(ServicePaths paths, string? userSid)
    {
        var grants = new List<string>
        {
            $"*{ServiceSecurity.LocalSystemSid}:(OI)(CI)F",
            $"*{ServiceSecurity.AdministratorsSid}:(OI)(CI)F",
            $"*{ServiceSecurity.ServiceSid(WorkerService)}:(OI)(CI)M"
        };
        if (userSid is not null) grants.Add($"*{userSid}:(OI)(CI)M");
        return
        [
            ToolCommand.Icacls([paths.DataFolder, "/inheritance:r", "/grant:r", .. grants, "/Q"]),
            ToolCommand.Icacls(paths.Logs, "/grant", $"*{ServiceSecurity.UsersSid}:(OI)(CI)RX", "/Q")
        ];
    }

    public static ToolCommand VirtualAccountLogon() => ToolCommand.Sc("config", WorkerService, "obj=", VirtualAccount);

    public static ToolCommand StartWorker() => ToolCommand.Sc("start", WorkerService).Accepting(ServiceSecurity.AlreadyRunning);
}
