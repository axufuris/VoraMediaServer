using System.Globalization;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal static class ServerPlan
{
    public const string ServerService = "Vora";
    public const string DatabaseService = "VoraPostgres";
    public const string UpdateService = "VoraUpdate";
    public const string HttpRule = "Vora (HTTP)";
    public const string DiscoveryRule = "Vora (LAN discovery)";
    public const int DiscoveryPort = 7360;
    public const int DefaultHttpPort = 8080;
    public const string EnvironmentKey = $@"HKLM\SYSTEM\CurrentControlSet\Services\{ServerService}";
    public const string HttpPortVariable = "ASPNETCORE_HTTP_PORTS";

    private const string Recovery = "restart/5000/restart/30000/restart/60000";
    private const int NoFirewallRuleMatched = 1;

    public static IReadOnlyList<ToolCommand> Database(ServerLayout layout, bool exists)
    {
        var binary = $"\"{layout.PgCtl}\" runservice -N {DatabaseService} -D \"{layout.PostgresData}\" -w";
        const string name = "Vora Database";
        return
        [
            exists
                ? ToolCommand.Sc("config", DatabaseService, "binPath=", binary, "start=", "auto", "obj=", ServiceSecurity.VirtualAccount(DatabaseService), "DisplayName=", name)
                : ToolCommand.Sc("create", DatabaseService, "binPath=", binary, "start=", "auto", "obj=", ServiceSecurity.VirtualAccount(DatabaseService), "DisplayName=", name),
            ToolCommand.Sc("description", DatabaseService, "The PostgreSQL database of the Vora media server, on this PC only."),
            ToolCommand.Sc("failure", DatabaseService, "reset=", "86400", "actions=", Recovery),
            ToolCommand.Sc("failureflag", DatabaseService, "1"),
            ToolCommand.Sc("sidtype", DatabaseService, "unrestricted")
        ];
    }

    public static IReadOnlyList<ToolCommand> Server(ServerLayout layout, bool exists, bool bundledDatabase)
    {
        var binary = $"\"{layout.ServerExe}\"";
        var depends = bundledDatabase ? DatabaseService : "/";
        const string name = "Vora Media Server";
        return
        [
            exists
                ? ToolCommand.Sc("config", ServerService, "binPath=", binary, "start=", "delayed-auto", "depend=", depends, "DisplayName=", name)
                : ToolCommand.Sc("create", ServerService, "binPath=", binary, "start=", "delayed-auto", "depend=", depends, "obj=", ServiceSecurity.VirtualAccount(ServerService), "DisplayName=", name),
            ToolCommand.Sc("description", ServerService, "Serves your media library to the Vora apps and web browsers."),
            ToolCommand.Sc("failure", ServerService, "reset=", "86400", "actions=", Recovery),
            ToolCommand.Sc("failureflag", ServerService, "1"),
            ToolCommand.Sc("sidtype", ServerService, "unrestricted")
        ];
    }

    public static IReadOnlyList<ToolCommand> Updater(ServerLayout layout, bool exists)
    {
        var binary = $"\"{layout.UpdaterExe}\" --product server --updates \"{layout.Updates}\" --service";
        const string name = "Vora Update";
        return
        [
            exists
                ? ToolCommand.Sc("config", UpdateService, "binPath=", binary, "start=", "demand", "obj=", "LocalSystem", "DisplayName=", name)
                : ToolCommand.Sc("create", UpdateService, "binPath=", binary, "start=", "demand", "obj=", "LocalSystem", "DisplayName=", name),
            ToolCommand.Sc("description", UpdateService, "Installs a signed Vora update when an administrator applies one in Vora."),
            ToolCommand.Sc("sdset", UpdateService, ServiceSecurity.StartableBy(ServiceSecurity.ServiceSid(ServerService)))
        ];
    }

    public static IReadOnlyList<string> Environment(ServerLayout layout, int httpPort) =>
    [
        $"{HttpPortVariable}={httpPort.ToString(CultureInfo.InvariantCulture)}",
        $"TEMP={layout.Temp}",
        $"TMP={layout.Temp}",
        $"Vora__ConfigFile={layout.ConfigFile}"
    ];

    public static ToolCommand SetEnvironment(ServerLayout layout, int httpPort) =>
        new("reg.exe", ["add", EnvironmentKey, "/v", "Environment", "/t", "REG_MULTI_SZ", "/d", string.Join(@"\0", Environment(layout, httpPort)), "/f"], [0]);

    public static ToolCommand VirtualAccountLogon() => ToolCommand.Sc("config", ServerService, "obj=", ServiceSecurity.VirtualAccount(ServerService));

    public static IReadOnlyList<ToolCommand> Folders(ServerLayout layout, string? userSid, bool bundledDatabase)
    {
        var server = ServiceSecurity.ServiceSid(ServerService);
        var database = ServiceSecurity.ServiceSid(DatabaseService);
        List<string> Grant(string rights)
        {
            var grants = new List<string> { $"*{server}:(OI)(CI){rights}" };
            if (userSid is not null) grants.Add($"*{userSid}:(OI)(CI){rights}");
            return grants;
        }

        var commands = new List<ToolCommand>
        {
            ToolCommand.Icacls(layout.DataRoot, "/inheritance:r", "/grant:r",
                $"*{ServiceSecurity.LocalSystemSid}:(OI)(CI)F", $"*{ServiceSecurity.AdministratorsSid}:(OI)(CI)F", "/Q"),
            ToolCommand.Icacls([layout.ConfigFolder, "/grant", .. Grant("RX"), "/Q"])
        };
        foreach (var folder in (string[])[layout.Data, layout.Transcode, layout.Temp, layout.Updates])
        {
            commands.Add(ToolCommand.Icacls([folder, "/grant", .. Grant("M"), "/Q"]));
        }
        commands.Add(ToolCommand.Icacls(layout.Logs, "/grant", $"*{ServiceSecurity.UsersSid}:(OI)(CI)RX", "/Q"));
        if (bundledDatabase)
        {
            commands.Add(ToolCommand.Icacls(layout.PostgresData, "/grant", $"*{database}:(OI)(CI)F", "/Q"));
        }
        return commands;
    }

    public static IReadOnlyList<ToolCommand> Firewall(ServerLayout layout, int httpPort, bool publicNetworks)
    {
        var profiles = publicNetworks ? "private,domain,public" : "private,domain";
        return
        [
            .. RemoveFirewall(),
            ToolCommand.Netsh("advfirewall", "firewall", "add", "rule", $"name={HttpRule}", "dir=in", "action=allow", "protocol=TCP",
                $"localport={httpPort.ToString(CultureInfo.InvariantCulture)}", $"program={layout.ServerExe}", $"profile={profiles}",
                "description=Lets the Vora apps and web browsers on your network reach this server."),
            ToolCommand.Netsh("advfirewall", "firewall", "add", "rule", $"name={DiscoveryRule}", "dir=in", "action=allow", "protocol=UDP",
                $"localport={DiscoveryPort.ToString(CultureInfo.InvariantCulture)}", $"program={layout.ServerExe}", $"profile={profiles}",
                "description=Lets the Vora TV apps find this server on your network.")
        ];
    }

    public static IReadOnlyList<ToolCommand> RemoveFirewall() =>
    [
        ToolCommand.Netsh("advfirewall", "firewall", "delete", "rule", $"name={HttpRule}").Accepting(NoFirewallRuleMatched),
        ToolCommand.Netsh("advfirewall", "firewall", "delete", "rule", $"name={DiscoveryRule}").Accepting(NoFirewallRuleMatched)
    ];

    public static IReadOnlyList<string> StopOrder => [ServerService, DatabaseService];

    public static ToolCommand Start(string service) => ToolCommand.Sc("start", service).Accepting(ServiceSecurity.AlreadyRunning);

    public static IReadOnlyList<ToolCommand> Remove() =>
    [
        ToolCommand.Sc("delete", ServerService).Accepting(ServiceSecurity.DoesNotExist),
        ToolCommand.Sc("delete", DatabaseService).Accepting(ServiceSecurity.DoesNotExist),
        ToolCommand.Sc("delete", UpdateService).Accepting(ServiceSecurity.DoesNotExist),
        .. RemoveFirewall()
    ];
}
