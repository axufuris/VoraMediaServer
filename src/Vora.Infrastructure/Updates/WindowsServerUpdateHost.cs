using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Vora.Application.Updates;

namespace Vora.Infrastructure.Updates;

[SupportedOSPlatform("windows")]
public sealed class WindowsServerUpdateHost(IConfiguration configuration) : IServerUpdateHost
{
    public const string UpdateService = "VoraUpdate";
    public static readonly TimeSpan SnapshotTimeout = TimeSpan.FromHours(2);

    public string UpdateLogFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemTemp", UpdateService);

    public long FreeBytes(string folder) => new DriveInfo(Path.GetPathRoot(folder) ?? folder).AvailableFreeSpace;

    public async Task<string?> SnapshotDatabaseAsync(string destination, CancellationToken cancellationToken)
    {
        var pgDump = Path.Combine(AppContext.BaseDirectory, "postgres", "bin", "pg_dump.exe");
        if (!File.Exists(pgDump)) return $"{pgDump} is missing.";
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection"));
        if (string.IsNullOrEmpty(connection.Database) || string.IsNullOrEmpty(connection.Username)) return "The connection string names no database or user.";

        var partial = destination + ".part";
        var start = new ProcessStartInfo(pgDump)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in (string[])
                 ["--format=custom", $"--file={partial}", $"--host={connection.Host}", $"--port={connection.Port}",
                  $"--username={connection.Username}", $"--dbname={connection.Database}", "--no-password"])
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["PGPASSWORD"] = connection.Password ?? string.Empty;

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{pgDump} did not start.");
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SnapshotTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            File.Delete(partial);
            return $"pg_dump did not finish within {SnapshotTimeout.TotalHours:0} hours.";
        }

        if (process.ExitCode != 0)
        {
            File.Delete(partial);
            var reason = (await errors).Trim();
            return reason.Length > 0 ? reason : $"pg_dump stopped with exit code {process.ExitCode}.";
        }
        File.Move(partial, destination, overwrite: true);
        return null;
    }

    public void StartUpdateService()
    {
        using var service = new ServiceController(UpdateService);
        service.Start();
    }
}

public sealed class UnavailableServerUpdateHost : IServerUpdateHost
{
    public string UpdateLogFolder => string.Empty;

    public long FreeBytes(string folder) => 0;

    public Task<string?> SnapshotDatabaseAsync(string destination, CancellationToken cancellationToken) =>
        Task.FromResult<string?>("Updates are installed only on Windows.");

    public void StartUpdateService() => throw new InvalidOperationException("Updates are installed only on Windows.");
}
