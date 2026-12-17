using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal sealed record ServerInstallRequest(int? HttpPort, string? Account, string? Password, bool KeepAccount, bool PublicNetworks, bool Start, string? OwnDatabase = null);

[SupportedOSPlatform("windows")]
internal sealed class ServerInstaller(ServerLayout layout, TextWriter output)
{
    public const string PasswordVariable = "VORA_SETUP_SERVICE_PASSWORD";

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(90);

    private readonly ToolRunner tools = new(output);

    public static int? ConfiguredHttpPort()
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{ServerPlan.ServerService}");
        if (key?.GetValue("Environment") is not string[] lines) return null;
        var prefix = ServerPlan.HttpPortVariable + "=";
        var line = lines.FirstOrDefault(entry => entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return line is not null && int.TryParse(line[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : null;
    }

    public int Install(ServerInstallRequest request)
    {
        try
        {
            var saved = File.Exists(layout.ConfigFile) ? File.ReadAllText(layout.ConfigFile) : null;
            var config = ServerConfig.Prepare(saved, layout, request.OwnDatabase, Ports.FreeDatabasePort, RandomNumberGenerator.GetBytes);
            var bundled = config.BundledDatabase is not null;

            foreach (var folder in layout.FoldersToCreate) Directory.CreateDirectory(folder);
            if (bundled) Directory.CreateDirectory(layout.PostgresData);

            var httpPort = request.HttpPort ?? ConfiguredHttpPort() ?? ServerPlan.DefaultHttpPort;
            if (bundled) RunAll(ServerPlan.Database(layout, ServiceAccounts.Exists(ServerPlan.DatabaseService)));
            var serverExists = ServiceAccounts.Exists(ServerPlan.ServerService);
            RunAll(ServerPlan.Server(layout, serverExists, bundled));
            RunAll(ServerPlan.Updater(layout, ServiceAccounts.Exists(ServerPlan.UpdateService)));
            tools.Run(ServerPlan.SetEnvironment(layout, httpPort));

            var userSid = request.Account is { Length: > 0 } account ? ServiceAccounts.SidOf(account) : null;
            if (!request.KeepAccount || !serverExists) SetAccount(request, userSid);

            RunAll(ServerPlan.Folders(layout, userSid?.Value, bundled));
            ServerConfig.Write(layout.ConfigFile, config.Json);
            output.WriteLine($"Saved the server's settings in {layout.ConfigFile}.");

            if (config.BundledDatabase is { } login) new BundledDatabase(layout, tools, output).Create(login);
            RunAll(ServerPlan.Firewall(layout, httpPort, request.PublicNetworks));

            if (request.Start) tools.Run(ServerPlan.Start(ServerPlan.ServerService));
            output.WriteLine($"Vora is set up on port {httpPort.ToString(CultureInfo.InvariantCulture)}.");
            return ServerSetupProgram.Succeeded;
        }
        catch (Exception ex) when (ex is ServiceSetupException or Win32Exception or IdentityNotMappedException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"Setting up Vora failed: {ex.Message}");
            return ServerSetupProgram.Failed;
        }
    }

    public int RestoreSnapshot(string? chosen, bool start)
    {
        try
        {
            var login = ServerConfig.BundledLoginIn(File.Exists(layout.ConfigFile) ? File.ReadAllText(layout.ConfigFile) : null);
            if (login is null)
            {
                output.WriteLine("Vora's own database is not installed on this PC, so there is no copy of it to restore. Restore your PostgreSQL server from its own backups.");
                return ServerSetupProgram.Failed;
            }
            var snapshot = chosen is null ? DatabaseSnapshots.Newest(layout.Updates) : Path.GetFullPath(chosen);
            if (snapshot is null || !File.Exists(snapshot))
            {
                output.WriteLine(chosen is null ? $"There is no copy of the database in {layout.Updates}." : $"{chosen} was not found.");
                return ServerSetupProgram.Failed;
            }

            output.WriteLine($"Restoring the database from {snapshot}.");
            if (!Stop(ServerPlan.ServerService)) return ServerSetupProgram.Failed;
            if (!Running(ServerPlan.DatabaseService)) return ServerSetupProgram.Failed;
            var problem = DatabaseSnapshots.Restore(layout, login, snapshot);
            if (problem is not null)
            {
                output.WriteLine($"Restoring the database failed: {problem} Vora is left stopped; run this again, or restore another copy with --file.");
                return ServerSetupProgram.Failed;
            }
            if (!start)
            {
                output.WriteLine("The database is restored. Vora is left stopped: install the release you want to run, and it starts Vora.");
                return ServerSetupProgram.Succeeded;
            }
            tools.Run(ServerPlan.Start(ServerPlan.ServerService));
            output.WriteLine("The database is restored, and Vora is starting.");
            return ServerSetupProgram.Succeeded;
        }
        catch (Exception ex) when (ex is ServiceSetupException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"Restoring the database failed: {ex.Message}");
            return ServerSetupProgram.Failed;
        }
    }

    public int Uninstall()
    {
        var failed = false;
        foreach (var name in ServerPlan.StopOrder)
        {
            if (!Stop(name)) failed = true;
        }
        foreach (var command in ServerPlan.Remove())
        {
            try
            {
                tools.Run(command);
            }
            catch (ServiceSetupException ex)
            {
                output.WriteLine(ex.Message);
                failed = true;
            }
        }
        return failed ? ServerSetupProgram.Failed : ServerSetupProgram.Succeeded;
    }

    private bool Stop(string name)
    {
        if (!ServiceAccounts.Exists(name)) return true;
        using var service = new ServiceController(name);
        try
        {
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                if (service.Status != ServiceControllerStatus.StopPending) service.Stop(stopDependentServices: true);
                service.WaitForStatus(ServiceControllerStatus.Stopped, StopTimeout);
            }
            output.WriteLine($"{name} is stopped.");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            output.WriteLine($"{name} did not stop: {ex.Message}");
            return false;
        }
    }

    private bool Running(string name)
    {
        using var service = new ServiceController(name);
        try
        {
            if (service.Status != ServiceControllerStatus.Running)
            {
                if (service.Status == ServiceControllerStatus.Stopped) service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, StopTimeout);
            }
            output.WriteLine($"{name} is running.");
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            output.WriteLine($"{name} did not start: {ex.Message}");
            return false;
        }
    }

    private void SetAccount(ServerInstallRequest request, SecurityIdentifier? userSid)
    {
        if (userSid is null || request.Account is null)
        {
            tools.Run(ServerPlan.VirtualAccountLogon());
            return;
        }
        ServiceAccounts.GrantServiceLogon(userSid);
        ServiceAccounts.SetLogon(ServerPlan.ServerService, request.Account, request.Password ?? string.Empty);
        output.WriteLine($"Vora runs as {ServiceAccounts.Qualified(request.Account)}, which may now log on as a service.");
    }

    private void RunAll(IEnumerable<ToolCommand> commands)
    {
        foreach (var command in commands) tools.Run(command);
    }
}
