using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Backups;
using Vora.Application.Maintenance;
using Vora.Transcoding.Updates;

namespace Vora.Application.Updates;

public sealed class ServerUpdateRunner(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpFactory,
    ServerInstall install,
    RunningServerVersion running,
    IServerUpdateHost host,
    ServerUpdateState state,
    IClientNotifier notifier,
    TimeProvider clock,
    ILogger<ServerUpdateRunner> logger)
{
    public const long SpareBytes = 1024L * 1024 * 1024;
    public const string SnapshotPattern = "vora-*.dump";
    public static readonly TimeSpan InstallDeadline = TimeSpan.FromMinutes(10);

    public bool TryStart(FoundUpdate update, bool automatic = false)
    {
        if (!state.TryBegin()) return false;
        state.Report(new UpdateProgress(update.Version, "Getting ready", null));
        if (automatic) RecordAutomatic(new AutomaticUpdateRecord(update.Version, clock.GetUtcNow(), null));
        _ = Task.Run(() => RunAsync(update, automatic));
        return true;
    }

    public async Task RunAsync(FoundUpdate update, bool automatic = false)
    {
        string? failure;
        try
        {
            failure = await InstallAsync(update, CancellationToken.None);
            if (failure is null)
            {
                await Task.Delay(InstallDeadline, clock);
                failure = $"Vora {update.Version} was not installed. The update's log is in {host.UpdateLogFolder}.";
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Updating to Vora {Version} failed", update.Version);
            failure = ex.Message;
        }

        logger.LogError("Updating to Vora {Version} stopped: {Reason}", update.Version, failure);
        if (automatic) RecordAutomatic(new AutomaticUpdateRecord(update.Version, clock.GetUtcNow(), failure));
        state.Report(new UpdateProgress(update.Version, state.Progress?.Stage ?? "Getting ready", failure));
        state.End();
        await notifier.NotifyServerUpdateChangedAsync();
    }

    public async Task<string?> InstallAsync(FoundUpdate update, CancellationToken cancellationToken)
    {
        var folder = install.UpdatesFolder;
        Directory.CreateDirectory(folder);

        await StageAsync(update, "Checking free space");
        var databaseBytes = 0L;
        if (install.BundledDatabase)
        {
            using var scope = scopes.CreateScope();
            databaseBytes = await scope.ServiceProvider.GetRequiredService<IDatabaseSizeReader>().GetSizeBytesAsync(cancellationToken);
        }
        var needed = update.Manifest.Size * 2 + databaseBytes + SpareBytes;
        var free = host.FreeBytes(folder);
        if (free < needed)
        {
            return $"The update needs about {Gigabytes(needed)} free on the drive of {folder}, and there is {Gigabytes(free)}. Nothing was changed.";
        }

        ClearEarlierFiles(update);

        if (install.BundledDatabase)
        {
            await StageAsync(update, "Saving a copy of the database");
            var stamp = clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var refusal = await host.SnapshotDatabaseAsync(Path.Combine(folder, $"vora-{running.Version}-{stamp}.dump"), cancellationToken);
            if (refusal is not null) return $"Copying the database failed, so nothing was changed: {refusal}";
        }

        await StageAsync(update, "Making a backup");
        using (var scope = scopes.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IBackupManager>().CreateBackupAsync("update", cancellationToken);
        }

        await StageAsync(update, $"Downloading Vora {update.Version}");
        var request = new UpdateRequest(UpdateProducts.Server, update.Version);
        var http = httpFactory.CreateClient(ServerUpdateChecker.HttpClientName);
        var installer = Path.Combine(folder, update.Manifest.File);
        var downloadRefusal = await UpdateDownloads.EnsureInstallerAsync(
            http, new Uri(install.ReleaseFiles(update.Version), update.Manifest.File), update.Manifest, installer, cancellationToken);
        if (downloadRefusal is not null) return $"The download was refused: {downloadRefusal}";

        await UpdateDownloads.WriteRequestAsync(folder, request, update.ManifestBytes, update.Signature, cancellationToken);
        await new UpdateAttempt(running.Version, update.Version, clock.GetUtcNow()).WriteAsync(folder, cancellationToken);

        await StageAsync(update, $"Installing Vora {update.Version}. Vora restarts by itself in a few minutes");
        try
        {
            host.StartUpdateService();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return $"The update service did not start: {ex.Message}";
        }
        return null;
    }

    private void ClearEarlierFiles(FoundUpdate update)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            UpdateProducts.InstallerName(UpdateProducts.Server, running.Version),
            update.Manifest.File
        };
        var earlier = Directory.EnumerateFiles(install.UpdatesFolder, SnapshotPattern)
            .Concat(Directory.EnumerateFiles(install.UpdatesFolder, UpdateProducts.InstallerName(UpdateProducts.Server, "*")))
            .Where(path => !keep.Contains(Path.GetFileName(path)));
        foreach (var path in earlier)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Could not delete {File} from an earlier update: {Reason}", path, ex.Message);
            }
        }
    }

    private void RecordAutomatic(AutomaticUpdateRecord record)
    {
        try
        {
            record.Write(install.UpdatesFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not record the automatic update to Vora {Version}: {Reason}", record.Version, ex.Message);
        }
    }

    private async Task StageAsync(FoundUpdate update, string stage)
    {
        logger.LogInformation("Updating to Vora {Version}: {Stage}.", update.Version, stage);
        state.Report(new UpdateProgress(update.Version, stage, null));
        await notifier.NotifyServerUpdateChangedAsync();
    }

    private static string Gigabytes(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024 * 1024):0.0} GB");
}
