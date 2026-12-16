using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Principal;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal static class BundledDatabaseSettings
{
    public const int MaxConnections = 200;
    public const string Locale = "en-US";

    public static IReadOnlyList<string> InitDbArguments(ServerLayout layout, string user, string passwordFile) =>
    [
        $"--pgdata={layout.PostgresData}",
        $"--username={user}",
        $"--pwfile={passwordFile}",
        "--auth=scram-sha-256",
        "--encoding=UTF8",
        $"--locale={Locale}",
        "--no-instructions"
    ];

    public static string Settings(int port) =>
        string.Create(CultureInfo.InvariantCulture, $"""

            # Vora
            listen_addresses = '127.0.0.1,::1'
            port = {port}
            max_connections = {MaxConnections}
            logging_collector = on

            """);
}

[SupportedOSPlatform("windows")]
internal sealed class BundledDatabase(ServerLayout layout, ToolRunner tools, TextWriter output)
{
    public bool Exists => File.Exists(Path.Combine(layout.PostgresData, "PG_VERSION"));

    public void Create(DatabaseLogin login)
    {
        if (Exists) return;
        Directory.CreateDirectory(layout.PostgresData);
        if (Directory.EnumerateFileSystemEntries(layout.PostgresData).Any())
        {
            throw new ServiceSetupException($"{layout.PostgresData} holds files but no database. Move them somewhere else and run setup again.");
        }

        var me = WindowsIdentity.GetCurrent().User?.Value ?? throw new ServiceSetupException("Setup could not tell which account it runs as.");
        var lent = me is not ServiceSecurity.LocalSystemSid;
        if (lent) tools.Run(ToolCommand.Icacls(layout.PostgresData, "/grant", $"*{me}:(OI)(CI)F", "/Q"));

        var secrets = Path.Combine(Path.GetTempPath(), $"vora-setup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(secrets);
        try
        {
            var passwordFile = Path.Combine(secrets, "password.txt");
            File.WriteAllText(passwordFile, login.Password);
            tools.Run(new ToolCommand(layout.InitDb, BundledDatabaseSettings.InitDbArguments(layout, login.User, passwordFile), [0]));
        }
        finally
        {
            Directory.Delete(secrets, recursive: true);
        }

        File.AppendAllText(Path.Combine(layout.PostgresData, "postgresql.conf"), BundledDatabaseSettings.Settings(login.Port));
        if (lent) tools.Run(ToolCommand.Icacls(layout.PostgresData, "/remove:g", $"*{me}", "/T", "/Q"));
        output.WriteLine($"Created the database in {layout.PostgresData}, listening on 127.0.0.1:{login.Port.ToString(CultureInfo.InvariantCulture)}.");
    }
}
