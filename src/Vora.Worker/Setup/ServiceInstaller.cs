using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.ServiceProcess;

namespace Vora.Worker.Setup;

internal sealed record ServiceInstallRequest(string? Account, string? Password, bool KeepAccount, bool Start);

[SupportedOSPlatform("windows")]
internal sealed class ServiceInstaller(ServicePaths paths, TextWriter output)
{
    public const string PasswordVariable = "VORA_SETUP_SERVICE_PASSWORD";

    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(60);

    public int Install(ServiceInstallRequest request)
    {
        try
        {
            foreach (var folder in (string[])[paths.DataFolder, paths.Logs, paths.Temp, paths.Updates]) Directory.CreateDirectory(folder);

            var workerExists = Exists(ServicePlan.WorkerService);
            foreach (var command in ServicePlan.Services(paths, workerExists, Exists(ServicePlan.UpdateService))) Run(command);

            var userSid = request.Account is { Length: > 0 } account ? ServiceAccounts.SidOf(account) : null;
            if (!request.KeepAccount || !workerExists) SetAccount(request, userSid);

            foreach (var command in ServicePlan.Folders(paths, userSid?.Value)) Run(command);
            if (request.Start) Run(ServicePlan.StartWorker());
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
            Run(ServicePlan.VirtualAccountLogon());
            return;
        }
        ServiceAccounts.GrantServiceLogon(userSid);
        ServiceAccounts.SetLogon(ServicePlan.WorkerService, request.Account, request.Password ?? string.Empty);
        output.WriteLine($"VoraWorker runs as {ServiceAccounts.Qualified(request.Account)}, which may now log on as a service.");
    }

    private static bool Exists(string serviceName) =>
        ServiceController.GetServices().Any(service => string.Equals(service.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));

    private void Run(ToolCommand command)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, command.Tool))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new ServiceSetupException($"{command.Tool} did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ToolTimeout))
        {
            process.Kill();
            throw new ServiceSetupException($"{command.Describe()} did not finish within {ToolTimeout.TotalSeconds:0} s.");
        }
        if (!command.AcceptedExitCodes.Contains(process.ExitCode))
        {
            var said = string.Join(' ', $"{stdout.Result} {stderr.Result}".Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            throw new ServiceSetupException($"{command.Describe()} exited with {process.ExitCode}: {said}");
        }
        output.WriteLine($"{command.Describe()}: done.");
    }
}

internal sealed class ServiceSetupException(string message) : Exception(message);
