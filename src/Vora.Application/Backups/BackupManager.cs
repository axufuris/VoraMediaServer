using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Backups.ViewModels;
using Vora.Application.FileSystem;
using Vora.Application.Integrations;
using Vora.Application.Libraries;
using Vora.Application.Posters;
using Vora.Application.Settings.Schedules;
using Vora.Application.Tasks;
using Vora.Application.Templates;
using Vora.Application.Watchers;

namespace Vora.Application.Backups;

public sealed class BackupManagerOptions
{
    public string DefaultDirectory { get; set; } = "backups";
    public int SupportedSchemaVersion { get; set; } = 1;
}

public sealed class BackupManager : IBackupManager
{
    public const string LibraryDefinitionsKey = "library.definitions";
    public const string OutgoingWebhooksKey = "settings.outgoing-webhooks";
    public const string OverlayTemplatesKey = "templates.overlay";

    private const string FilePrefix = "vora-backup-";
    private const string Extension = ".zip";
    private const string FilePattern = FilePrefix + "*" + Extension;
    private const string StampFormat = "yyyyMMdd-HHmmss";
    private const string UploadedMarker = "-uploaded";
    private const int MaxFileNameBytes = 255;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IBackupSettingsStore _settingsStore;
    private readonly IBackupSizeEstimator _sizeEstimator;
    private readonly BackupManagerOptions _options;
    private readonly TimeProvider _clock;
    private readonly IViewerTimeZone? _viewer;
    private readonly ILogger<BackupManager> _logger;

    public BackupManager(
        IServiceScopeFactory scopeFactory,
        IBackupSettingsStore settingsStore,
        IBackupSizeEstimator sizeEstimator,
        BackupManagerOptions options,
        TimeProvider clock,
        ILogger<BackupManager> logger,
        IViewerTimeZone? viewer = null)
    {
        _scopeFactory = scopeFactory;
        _settingsStore = settingsStore;
        _viewer = viewer;
        _sizeEstimator = sizeEstimator;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    private static string Stamp(DateTime utc) => utc.ToString(StampFormat, CultureInfo.InvariantCulture);

    private static bool IsBackupFileName(string? fileName) =>
        !string.IsNullOrEmpty(fileName)
        && fileName.IndexOfAny(['/', '\\']) < 0
        && Path.GetFileName(fileName) == fileName
        && fileName.StartsWith(FilePrefix, StringComparison.Ordinal)
        && fileName.EndsWith(Extension, StringComparison.Ordinal)
        && SafeFileName.Make(fileName, MaxFileNameBytes) == fileName;

    private static bool IsUploaded(string fileName) => fileName.Contains(UploadedMarker, StringComparison.Ordinal);

    private static string? DisplayNameOf(string fileName)
    {
        var marker = fileName.IndexOf(UploadedMarker + "-", StringComparison.Ordinal);
        if (marker < 0) return null;

        var shown = fileName[(marker + UploadedMarker.Length + 1)..^Extension.Length];
        return shown.Length == 0 ? null : SafeFileName.Readable(shown);
    }

    private static string? UploadedName(string? originalFileName)
    {
        if (string.IsNullOrWhiteSpace(originalFileName)) return null;

        var name = originalFileName.Split('/', '\\')[^1];
        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^Extension.Length];
        if (!name.Any(c => c != '.' && !char.IsWhiteSpace(c) && !char.IsControl(c))) return null;

        return SafeFileName.Make(name);
    }

    private static DateTime? StampOf(string fileName)
    {
        var end = FilePrefix.Length + StampFormat.Length;
        if (!fileName.StartsWith(FilePrefix, StringComparison.Ordinal) || fileName.Length <= end || fileName[end] is not ('-' or '.' or ' ')) return null;

        return DateTime.TryParseExact(fileName.AsSpan(FilePrefix.Length, StampFormat.Length), StampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamp)
            ? stamp
            : null;
    }

    public async Task<string> GetEffectiveDirectoryAsync(CancellationToken ct = default)
    {
        var settings = await _settingsStore.GetAsync(ct);
        var dir = !string.IsNullOrWhiteSpace(settings.OverrideDirectory)
            ? settings.OverrideDirectory
            : _options.DefaultDirectory;
        Directory.CreateDirectory(dir);
        return dir;
    }

    public async Task<List<AvailableSectionVM>> GetAvailableSectionsAsync(CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var sections = scope.ServiceProvider.GetServices<IBackupSection>().ToList();
        return sections.Select(s => new AvailableSectionVM
        {
            Key = s.Key,
            DisplayName = s.DisplayName,
            Group = s.Group.ToString(),
            RequiresExplicitConfirm = s.RequiresExplicitConfirm,
            CanGrowLarge = s.CanGrowLarge,
            DestructiveWarning = s.DestructiveWarning
        }).ToList();
    }

    public async Task<BackupSettingsVM> GetSettingsAsync(CancellationToken ct = default)
    {
        var settings = await _settingsStore.GetAsync(ct);
        return await ToSettingsVMAsync(settings, ct);
    }

    public async Task<BackupSettingsVM> UpdateSettingsAsync(BackupSettingsVM request, CancellationToken ct = default)
    {
        var existing = await _settingsStore.GetAsync(ct);
        var sections = await GetAvailableSectionsAsync(ct);
        var updated = BackupSettingsMapper.FromVM(request, existing, sections.Select(s => s.Key), await ViewAsync(ct));
        await _settingsStore.SaveAsync(updated, ct);
        return await ToSettingsVMAsync(updated, ct);
    }

    public Task<BackupSizeEstimateVM> EstimateSectionSizesAsync(bool refresh, CancellationToken ct = default) =>
        _sizeEstimator.EstimateAsync(refresh, ct);

    private async Task<BackupSettingsVM> ToSettingsVMAsync(BackupSettings settings, CancellationToken ct)
    {
        var directory = await GetEffectiveDirectoryAsync(ct);
        var sections = await GetAvailableSectionsAsync(ct);
        return BackupSettingsMapper.ToVM(settings, directory, sections, await ViewAsync(ct));
    }

    private async Task<ScheduleView> ViewAsync(CancellationToken ct) =>
        new(await _settingsStore.GetServerTimeZoneAsync(ct), _viewer?.Zone, UtcNow);

    public async Task<BackupSummaryVM> CreateBackupAsync(string reason, CancellationToken ct = default)
    {
        var dir = await GetEffectiveDirectoryAsync(ct);
        var createdAt = UtcNow;
        var fileName = $"{FilePrefix}{Stamp(createdAt)}.zip";
        var fullPath = Path.Combine(dir, fileName);
        var tmpPath = fullPath + ".tmp";

        var manifest = new BackupManifest
        {
            SchemaVersion = _options.SupportedSchemaVersion,
            VoraServerVersion = GetServerVersion(),
            CreatedAtUtc = createdAt,
            Kind = "configuration",
            Reason = reason
        };

        await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using var writer = new ZipBackupWriter(fs);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var sections = scope.ServiceProvider.GetServices<IBackupSection>().ToList();

            var configuredSettings = await _settingsStore.GetAsync(ct);
            sections = sections.Where(s => BackupSectionSelection.IsIncluded(configuredSettings, s.Key)).ToList();

            foreach (var section in sections)
            {
                ct.ThrowIfCancellationRequested();
                writer.BeginSection(section.Key);
                try
                {
                    await section.WriteAsync(writer, ct);
                    var size = await writer.GetSectionSizeAsync(ct);
                    manifest.Sections.Add(new BackupSectionManifestEntry
                    {
                        Key = section.Key,
                        DisplayName = section.DisplayName,
                        Group = section.Group.ToString(),
                        RequiresExplicitConfirm = section.RequiresExplicitConfirm,
                        DestructiveWarning = section.DestructiveWarning,
                        SizeBytes = size,
                        ItemCount = writer.GetSectionRowCount()
                    });
                    manifest.TotalSizeBytes += size;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Backup section {Key} failed during write", section.Key);
                    throw new InvalidOperationException($"Backup section '{section.Key}' failed: {ex.Message}", ex);
                }
                finally
                {
                    writer.EndSection();
                }
            }

            await writer.WriteManifestAsync(manifest, ct);
        }

        await SelfTestAsync(tmpPath, ct);

        File.Move(tmpPath, fullPath, overwrite: true);

        var settings = await _settingsStore.GetAsync(ct);
        settings.LastSuccessfulRunUtc = UtcNow;
        await _settingsStore.SaveAsync(settings, ct);

        await PruneAsync(dir, settings.MaxToKeep, ct);

        await using var notifyScope = _scopeFactory.CreateAsyncScope();
        var notifier = notifyScope.ServiceProvider.GetService<IClientNotifier>();
        if (notifier != null)
        {
            await notifier.NotifyBackupCreatedAsync(fileName);
        }

        return new BackupSummaryVM
        {
            FileName = fileName,
            CreatedAtUtc = manifest.CreatedAtUtc,
            FileSizeBytes = new FileInfo(fullPath).Length,
            SectionCount = manifest.Sections.Count,
            Reason = manifest.Reason,
            VoraServerVersion = manifest.VoraServerVersion,
            ManifestReadable = true
        };
    }

    public async Task<List<BackupSummaryVM>> ListBackupsAsync(CancellationToken ct = default)
    {
        var dir = await GetEffectiveDirectoryAsync(ct);
        var result = new List<BackupSummaryVM>();

        foreach (var fi in BackupFiles(dir))
        {
            ct.ThrowIfCancellationRequested();
            var summary = new BackupSummaryVM
            {
                FileName = fi.Name,
                DisplayName = DisplayNameOf(fi.Name),
                CreatedAtUtc = StampOrWriteTime(fi),
                FileSizeBytes = fi.Length,
                ManifestReadable = false
            };
            try
            {
                await using var stream = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = new ZipBackupReader(stream);
                var manifest = reader.ReadManifest();
                if (manifest != null)
                {
                    summary.CreatedAtUtc = manifest.CreatedAtUtc;
                    summary.SectionCount = manifest.Sections.Count;
                    summary.Reason = manifest.Reason;
                    summary.VoraServerVersion = manifest.VoraServerVersion;
                    summary.ManifestReadable = true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse manifest for backup {File}", fi.Name);
            }
            result.Add(summary);
        }

        return result.OrderByDescending(b => b.CreatedAtUtc).ToList();
    }

    public async Task<BackupManifestVM?> GetManifestAsync(string fileName, CancellationToken ct = default)
    {
        var fullPath = await ResolveFileAsync(fileName, ct);
        if (fullPath == null) return null;

        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new ZipBackupReader(stream);
        var manifest = reader.ReadManifest();
        if (manifest == null) return null;

        return new BackupManifestVM
        {
            FileName = fileName,
            SchemaVersion = manifest.SchemaVersion,
            VoraServerVersion = manifest.VoraServerVersion,
            CreatedAtUtc = manifest.CreatedAtUtc,
            Kind = manifest.Kind,
            Reason = manifest.Reason,
            TotalSizeBytes = manifest.TotalSizeBytes,
            Sections = manifest.Sections.Select(s => new BackupSectionVM
            {
                Key = s.Key,
                DisplayName = s.DisplayName,
                Group = s.Group,
                RequiresExplicitConfirm = s.RequiresExplicitConfirm,
                DestructiveWarning = s.DestructiveWarning,
                SizeBytes = s.SizeBytes,
                ItemCount = s.ItemCount
            }).ToList(),
            Folders = await BackupFolders.ReadAsync(reader, await LibraryFoldersHereAsync(), Directory.Exists, ct)
        };
    }

    private async Task<IReadOnlyList<LibraryFoldersHere>> LibraryFoldersHereAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var libraries = scope.ServiceProvider.GetService<ILibraryRepository>();
        if (libraries == null) return Array.Empty<LibraryFoldersHere>();
        return (await libraries.GetAllLibrariesAsync()).Select(l => new LibraryFoldersHere(l.Name, l.Type, l.FolderPaths)).ToList();
    }

    public async Task<RestoreBackupResult> RestoreBackupAsync(string fileName, RestoreBackupRequest request, Guid? currentAdminUserId, CancellationToken ct = default)
    {
        var fullPath = await ResolveFileAsync(fileName, ct);
        if (fullPath == null)
        {
            return new RestoreBackupResult { Success = false, Error = "Backup file not found." };
        }

        await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new ZipBackupReader(fs, new BackupPathMap(request.PathMappings));
        var manifest = reader.ReadManifest();
        if (manifest == null)
        {
            return new RestoreBackupResult { Success = false, Error = "Backup is missing a manifest and cannot be restored." };
        }

        if (manifest.SchemaVersion > _options.SupportedSchemaVersion)
        {
            return new RestoreBackupResult
            {
                Success = false,
                Error = $"Backup schema version {manifest.SchemaVersion} is newer than this server supports (version {_options.SupportedSchemaVersion}). Upgrade Vora before restoring."
            };
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var allSections = scope.ServiceProvider.GetServices<IBackupSection>().ToList();
        var selected = allSections
            .Where(s => request.SectionKeys.Contains(s.Key))
            .ToList();

        if (selected.Count == 0)
        {
            return new RestoreBackupResult { Success = false, Error = "No sections selected for restore." };
        }

        if (selected.Any(s => s.Key == "users.profiles") && currentAdminUserId.HasValue && !request.AcknowledgeAdminLoss)
        {
            var ok = await UserSnapshotContainsAsync(reader, currentAdminUserId.Value);
            if (!ok)
            {
                return new RestoreBackupResult
                {
                    Success = false,
                    Error = "This backup does not contain your admin account. Restoring would lock you out. Re-submit with AcknowledgeAdminLoss = true to proceed."
                };
            }
        }

        var result = new RestoreBackupResult { Success = true };

        var transactionFactory = scope.ServiceProvider.GetService<IBackupTransactionFactory>();
        IBackupTransaction? transaction = transactionFactory != null
            ? await transactionFactory.BeginAsync(ct)
            : null;

        try
        {
            foreach (var section in selected)
            {
                ct.ThrowIfCancellationRequested();
                reader.BeginSection(section.Key);
                try
                {
                    var importResult = await section.ReadAsync(reader, ct);
                    result.Sections.Add(new RestoreSectionResult
                    {
                        Key = section.Key,
                        Restored = true,
                        RowsImported = importResult.RowsImported,
                        RowsSkipped = importResult.RowsSkipped,
                        Warnings = importResult.Warnings
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Restore failed for section {Key} — rolling back the entire restore.", section.Key);
                    result.Success = false;
                    result.Sections.Add(new RestoreSectionResult
                    {
                        Key = section.Key,
                        Restored = false,
                        Error = ex.Message
                    });
                    foreach (var prior in result.Sections.Where(r => r.Restored))
                    {
                        prior.Restored = false;
                        prior.Warnings.Add("Rolled back because a later section failed.");
                    }
                    if (string.IsNullOrEmpty(result.Error))
                    {
                        result.Error = $"Section '{section.Key}' failed; the entire restore was rolled back.";
                    }
                    break;
                }
                finally
                {
                    reader.EndSection();
                }
            }

            if (transaction != null)
            {
                if (result.Success)
                {
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                }
            }
        }
        finally
        {
            if (transaction != null)
            {
                await transaction.DisposeAsync();
            }
        }

        if (result.Success)
        {
            _sizeEstimator.Invalidate();
            if (selected.Any(s => s.Key == LibraryDefinitionsKey))
            {
                await AfterRestoreAsync("restarting the folder watchers", async () =>
                {
                    var watchers = scope.ServiceProvider.GetService<IFolderWatcherService>();
                    if (watchers != null) await watchers.RestartAllWatchersAsync();
                });
            }
            if (selected.Any(s => s.Key == OutgoingWebhooksKey))
            {
                await AfterRestoreAsync("reloading the outgoing webhooks", () =>
                {
                    scope.ServiceProvider.GetService<IOutgoingWebhookPublisher>()?.WebhooksChanged();
                    return Task.CompletedTask;
                });
            }
            if (selected.Any(s => s.Key == OverlayTemplatesKey))
            {
                await AfterRestoreAsync("queueing the poster overlays", () => RedrawPosterOverlaysAsync(scope.ServiceProvider));
            }
            await AfterRestoreAsync("keeping the client templates that are no longer built in", async () =>
            {
                var keeper = scope.ServiceProvider.GetService<IRetiredTemplateKeeper>();
                if (keeper != null) await keeper.KeepInUseAsync();
            });
            var notifier = scope.ServiceProvider.GetService<IClientNotifier>();
            if (notifier != null)
            {
                await notifier.NotifyBackupRestoredAsync(fileName, selected.Select(s => s.Key).ToList());
                if (selected.Any(s => s.Key == LibraryDefinitionsKey)) await notifier.NotifyLibrariesChangedAsync();
            }
        }

        return result;
    }

    private async Task AfterRestoreAsync(string step, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The restore finished, but {Step} afterwards failed.", step);
        }
    }

    private static async Task RedrawPosterOverlaysAsync(IServiceProvider services)
    {
        var templates = services.GetService<IOverlayTemplateRepository>();
        if (templates != null) await templates.MarkAllTemplatesChangedAsync();
        services.GetService<ISeriesMultiAudioCanvases>()?.Forget();
        services.GetService<ITaskQueueManager>()?.QueueGenerateLibraryPosterOverlays(Guid.Empty);
    }

    public async Task DeleteBackupAsync(string fileName, CancellationToken ct = default)
    {
        var fullPath = await ResolveFileAsync(fileName, ct);
        if (fullPath != null)
        {
            File.Delete(fullPath);
        }
    }

    public async Task<Stream> OpenBackupStreamAsync(string fileName, CancellationToken ct = default)
    {
        var fullPath = await ResolveFileAsync(fileName, ct);
        if (fullPath == null) throw new FileNotFoundException(fileName);
        return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public async Task<BackupSummaryVM> UploadBackupAsync(Stream input, string? originalFileName, CancellationToken ct = default)
    {
        var dir = await GetEffectiveDirectoryAsync(ct);
        var fullPath = await SaveUploadAsync(dir, input, originalFileName, ct);

        try
        {
            await SelfTestAsync(fullPath, ct);
        }
        catch
        {
            File.Delete(fullPath);
            throw;
        }

        var fi = new FileInfo(fullPath);
        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new ZipBackupReader(stream);
        var manifest = reader.ReadManifest();

        return new BackupSummaryVM
        {
            FileName = fi.Name,
            DisplayName = DisplayNameOf(fi.Name),
            CreatedAtUtc = manifest?.CreatedAtUtc ?? StampOrWriteTime(fi),
            FileSizeBytes = fi.Length,
            SectionCount = manifest?.Sections.Count ?? 0,
            Reason = manifest?.Reason ?? "uploaded",
            VoraServerVersion = manifest?.VoraServerVersion,
            ManifestReadable = manifest != null
        };
    }

    private async Task<string> SaveUploadAsync(string dir, Stream input, string? originalFileName, CancellationToken ct)
    {
        var original = UploadedName(originalFileName);
        var stem = $"{FilePrefix}{Stamp(UtcNow)}{UploadedMarker}{(original == null ? string.Empty : "-" + original)}";
        for (var copy = 1; ; copy++)
        {
            var fullPath = Path.Combine(dir, copy == 1 ? $"{stem}{Extension}" : $"{stem} ({copy}){Extension}");
            FileStream output;
            try
            {
                output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(fullPath))
            {
                continue;
            }

            try
            {
                await using (output)
                {
                    await input.CopyToAsync(output, ct);
                }
            }
            catch
            {
                File.Delete(fullPath);
                throw;
            }
            return fullPath;
        }
    }

    private async Task<string?> ResolveFileAsync(string fileName, CancellationToken ct)
    {
        if (!IsBackupFileName(fileName)) return null;
        var dir = await GetEffectiveDirectoryAsync(ct);
        var path = SafePathResolver.ResolveContainedFilePath(dir, fileName);
        return path != null && File.Exists(path) ? path : null;
    }

    private static IEnumerable<FileInfo> BackupFiles(string dir) =>
        Directory.EnumerateFiles(dir, FilePattern)
            .Where(path => IsBackupFileName(Path.GetFileName(path)))
            .Select(path => new FileInfo(path));

    private static DateTime StampOrWriteTime(FileInfo file) => StampOf(file.Name) ?? file.LastWriteTimeUtc;

    private async Task SelfTestAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new ZipBackupReader(stream);
        var manifest = reader.ReadManifest();
        if (manifest == null)
        {
            throw new InvalidOperationException("Backup self-test failed: manifest missing.");
        }
    }

    private static async Task<bool> UserSnapshotContainsAsync(ZipBackupReader reader, Guid userId)
    {
        var users = await reader.ReadJsonAsync<List<Dictionary<string, object?>>>("users.profiles/users.json", CancellationToken.None);
        if (users == null) return false;
        var target = userId.ToString("D");
        foreach (var u in users)
        {
            if (u.TryGetValue("Id", out var idVal) && idVal != null && string.Equals(idVal.ToString(), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private async Task PruneAsync(string dir, int maxToKeep, CancellationToken ct)
    {
        if (maxToKeep <= 0) return;
        var files = BackupFiles(dir)
            .Where(f => !IsUploaded(f.Name))
            .OrderByDescending(StampOrWriteTime)
            .ThenByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var stale in files.Skip(maxToKeep))
        {
            ct.ThrowIfCancellationRequested();
            try { stale.Delete(); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to prune old backup {File}", stale.Name);
            }
        }
        await Task.CompletedTask;
    }

    private static string GetServerVersion()
    {
        var asm = Assembly.GetEntryAssembly();
        return asm?.GetName().Version?.ToString() ?? "0.0.0.0";
    }
}
