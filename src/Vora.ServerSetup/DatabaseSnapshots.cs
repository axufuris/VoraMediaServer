using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

namespace Vora.ServerSetup;

internal static class DatabaseSnapshots
{
    public const string Pattern = "vora-*.dump";
    public const string MaintenanceDatabase = "postgres";

    public static string? Newest(string updatesFolder) =>
        Directory.Exists(updatesFolder)
            ? new DirectoryInfo(updatesFolder).EnumerateFiles(Pattern)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => file.FullName)
                .FirstOrDefault()
            : null;

    public static IReadOnlyList<string> RestoreArguments(DatabaseLogin login, string snapshot) =>
    [
        "--clean",
        "--create",
        "--if-exists",
        "--exit-on-error",
        "--host=127.0.0.1",
        string.Create(CultureInfo.InvariantCulture, $"--port={login.Port}"),
        $"--username={login.User}",
        $"--dbname={MaintenanceDatabase}",
        "--no-password",
        snapshot
    ];

    [SupportedOSPlatform("windows")]
    public static string? Restore(ServerLayout layout, DatabaseLogin login, string snapshot)
    {
        var start = new ProcessStartInfo(Path.Combine(layout.PostgresBin, "pg_restore.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in RestoreArguments(login, snapshot)) start.ArgumentList.Add(argument);
        start.Environment["PGPASSWORD"] = login.Password;

        using var process = Process.Start(start);
        if (process is null) return "pg_restore did not start.";
        var errors = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode == 0) return null;
        var said = errors.Result.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return said is null
            ? string.Create(CultureInfo.InvariantCulture, $"pg_restore stopped with exit code {process.ExitCode}.")
            : string.Create(CultureInfo.InvariantCulture, $"pg_restore stopped with exit code {process.ExitCode}: {said}");
    }
}
