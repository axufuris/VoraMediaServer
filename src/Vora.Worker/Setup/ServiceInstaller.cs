using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Principal;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.Worker.Setup;

internal sealed record ServiceInstallRequest(string? Account, string? Password, bool KeepAccount, bool Start);

[SupportedOSPlatform("windows")]
internal sealed class ServiceInstaller(ServicePaths paths, TextWriter output)
{
    public const string PasswordVariable = "VORA_SETUP_SERVICE_PASSWORD";

    private readonly ToolRunner tools = new(output);

    public int Install(ServiceInstallRequest request)
    {
        try
        {
            foreach (var folder in (string[])[paths.DataFolder, paths.Logs, paths.Temp, paths.Updates]) Directory.CreateDirectory(folder);

            var workerExists = ServiceAccounts.Exists(ServicePlan.WorkerService);
            foreach (var command in ServicePlan.Services(paths, workerExists, ServiceAccounts.Exists(ServicePlan.UpdateService))) tools.Run(command);

            var userSid = request.Account is { Length: > 0 } account ? ServiceAccounts.SidOf(account) : null;
            if (!request.KeepAccount || !workerExists) SetAccount(request, userSid);

            foreach (var command in ServicePlan.Folders(paths, userSid?.Value)) tools.Run(command);
            if (request.Start) tools.Run(ServicePlan.StartWorker());
            output.WriteLine("The VoraWorker and VoraWorkerUpdate services are set up.");
            return WorkerProgram.Succeeded;
        }
        catch (Exception ex) when (ex is ServiceSetupException or Win32Exception or IdentityNotMappedException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"Setting up the services failed: {ex.Message}");
            return WorkerProgram.Failed;
        }
    }

    private void SetAccount(ServiceInstallRequest request, SecurityIdentifier? userSid)
    {
        if (userSid is null || request.Account is null)
        {
            tools.Run(ServicePlan.VirtualAccountLogon());
            return;
        }
        ServiceAccounts.GrantServiceLogon(userSid);
        ServiceAccounts.SetLogon(ServicePlan.WorkerService, request.Account, request.Password ?? string.Empty);
        output.WriteLine($"VoraWorker runs as {ServiceAccounts.Qualified(request.Account)}, which may now log on as a service.");
    }
}
