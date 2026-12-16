using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Vora.Worker.Setup;

internal sealed record ServicePaths(string AppFolder, string DataFolder)
{
    public string WorkerExe => Join(AppFolder, "Vora.Worker.exe");

    public string UpdaterExe => Join(Join(AppFolder, "updater"), "Vora.Updater.exe");

    public string Updates => Join(DataFolder, "updates");

    public string Logs => Join(DataFolder, "logs");

    public string Temp => Join(DataFolder, "temp");

    private static string Join(string folder, string name) => folder.TrimEnd('\\', '/') + @"\" + name;
}

internal sealed record ToolCommand(string Tool, IReadOnlyList<string> Arguments, IReadOnlyList<int> AcceptedExitCodes)
{
    public static ToolCommand Sc(params string[] arguments) => new("sc.exe", arguments, [0]);

    public static ToolCommand Icacls(params string[] arguments) => new("icacls.exe", arguments, [0]);

    public string Describe() => $"{Tool} {string.Join(' ', Arguments.Take(2))}";
}

internal static class ServicePlan
{
    public const string WorkerService = "VoraWorker";
    public const string UpdateService = "VoraWorkerUpdate";
    public const string VirtualAccount = $@"NT SERVICE\{WorkerService}";
    public const string LocalSystemSid = "S-1-5-18";
    public const string AdministratorsSid = "S-1-5-32-544";
    public const string UsersSid = "S-1-5-32-545";

    private const int AlreadyRunning = 1056;
    private const string ServiceDefaults = "(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private const string ServiceAudit = "S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)";

    public static string ServiceSid(string serviceName)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(serviceName.ToUpperInvariant()));
        var parts = Enumerable.Range(0, 5).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(hash.AsSpan(i * 4)).ToString(CultureInfo.InvariantCulture));
        return "S-1-5-80-" + string.Join('-', parts);
    }

    public static string UpdateServiceSecurity(string workerSid) => $"D:{ServiceDefaults}(A;;CCLCRPLORC;;;{workerSid}){ServiceAudit}";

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
            ToolCommand.Sc("sdset", UpdateService, UpdateServiceSecurity(ServiceSid(WorkerService)))
        ];
    }

    public static IReadOnlyList<ToolCommand> Folders(ServicePaths paths, string? userSid)
    {
        var grants = new List<string>
        {
            $"*{LocalSystemSid}:(OI)(CI)F",
            $"*{AdministratorsSid}:(OI)(CI)F",
            $"*{ServiceSid(WorkerService)}:(OI)(CI)M"
        };
        if (userSid is not null) grants.Add($"*{userSid}:(OI)(CI)M");
        return
        [
            ToolCommand.Icacls([paths.DataFolder, "/inheritance:r", "/grant:r", .. grants, "/Q"]),
            ToolCommand.Icacls(paths.Logs, "/grant", $"*{UsersSid}:(OI)(CI)RX", "/Q")
        ];
    }

    public static ToolCommand VirtualAccountLogon() => ToolCommand.Sc("config", WorkerService, "obj=", VirtualAccount);

    public static ToolCommand StartWorker() => new("sc.exe", ["start", WorkerService], [0, AlreadyRunning]);
}
