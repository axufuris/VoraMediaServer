using System.Globalization;

namespace Vora.ServerSetup;

internal static class ServerSetupProgram
{
    public const int Succeeded = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int PortTaken = 3;
    public const int DatabaseUnusable = 4;

    public const string UsageText = """
        Usage:
          Vora.ServerSetup check-port --port <n>
          Vora.ServerSetup check-database
          Vora.ServerSetup install [--app <folder>] [--http-port <n>] [--account <user>] [--keep-account] [--public] [--no-start]
          Vora.ServerSetup uninstall
          Vora.ServerSetup restore-snapshot [--file <copy.dump>] [--no-start]
        A --account password is read from VORA_SETUP_SERVICE_PASSWORD, and a PostgreSQL server of
        your own from VORA_SETUP_CONNECTION_STRING (without it, install sets up Vora's own database).
        restore-snapshot puts back the copy of Vora's own database an update saved in updates\
        (the newest unless --file names one), with Vora stopped while it runs.
        """;

    public static async Task<int> Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Vora.ServerSetup runs on Windows only.");
            return Failed;
        }
        var options = SetupOptions.Parse(args);
        if (options is null)
        {
            Console.Error.WriteLine(UsageText);
            return Usage;
        }

        var layout = new ServerLayout(options.AppFolder ?? DefaultAppFolder(), ServerLayout.DefaultDataRoot);
        var installer = new ServerInstaller(layout, Console.Out);
        switch (options.Command)
        {
            case "check-port":
                return CheckPort(options.Port);
            case "check-database":
                return await CheckDatabaseAsync(OwnDatabase() ?? string.Empty);
            case "install":
                var ownDatabase = OwnDatabase();
                if (ownDatabase is not null && await CheckDatabaseAsync(ownDatabase) != Succeeded) return DatabaseUnusable;
                var password = Environment.GetEnvironmentVariable(ServerInstaller.PasswordVariable);
                return installer.Install(new ServerInstallRequest(options.Port, options.Account, password, options.KeepAccount, options.PublicNetworks, options.Start, ownDatabase));
            case "uninstall":
                return installer.Uninstall();
            case "restore-snapshot":
                return installer.RestoreSnapshot(options.File, options.Start);
            default:
                Console.Error.WriteLine(UsageText);
                return Usage;
        }
    }

    private static string? OwnDatabase() =>
        Environment.GetEnvironmentVariable(DatabaseCheck.ConnectionVariable)?.Trim() is { Length: > 0 } connection ? connection : null;

    private static async Task<int> CheckDatabaseAsync(string connection)
    {
        var problem = await DatabaseCheck.ProblemWithAsync(connection);
        Console.WriteLine(problem ?? "Vora can use that database.");
        return problem is null ? Succeeded : DatabaseUnusable;
    }

    private static int CheckPort(int? port)
    {
        if (port is not { } chosen || !Ports.IsValid(chosen))
        {
            Console.WriteLine("Enter a port number from 1 to 65535.");
            return Usage;
        }
        var text = chosen.ToString(CultureInfo.InvariantCulture);
        if (Ports.IsFree(chosen) || (OperatingSystem.IsWindows() && ServerInstaller.ConfiguredHttpPort() == chosen))
        {
            Console.WriteLine($"Port {text} is free.");
            return Succeeded;
        }
        Console.WriteLine($"Another program is using port {text}. Choose another, for example 8096 or 8920.");
        return PortTaken;
    }

    private static string DefaultAppFolder() =>
        Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\', '/')) ?? AppContext.BaseDirectory;
}

internal sealed record SetupOptions(string Command, string? AppFolder, int? Port, string? Account, bool KeepAccount, bool PublicNetworks, bool Start, string? File = null)
{
    public static SetupOptions? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return null;
        var options = new SetupOptions(args[0], null, null, null, false, false, true);
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--app" when i + 1 < args.Count:
                    options = options with { AppFolder = args[++i] };
                    break;
                case "--port" or "--http-port" when i + 1 < args.Count:
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || !Ports.IsValid(port)) return null;
                    options = options with { Port = port };
                    break;
                case "--account" when i + 1 < args.Count:
                    options = options with { Account = args[++i].Trim() is { Length: > 0 } account ? account : null };
                    break;
                case "--keep-account":
                    options = options with { KeepAccount = true };
                    break;
                case "--public":
                    options = options with { PublicNetworks = true };
                    break;
                case "--no-start":
                    options = options with { Start = false };
                    break;
                case "--file" when i + 1 < args.Count:
                    options = options with { File = args[++i].Trim() is { Length: > 0 } file ? file : null };
                    break;
                default:
                    return null;
            }
        }
        return options;
    }
}
