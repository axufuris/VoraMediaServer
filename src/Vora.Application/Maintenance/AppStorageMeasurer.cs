using Microsoft.Extensions.Logging;

namespace Vora.Application.Maintenance;

public interface IAppStorageMeasurer
{
    Task<AppStorageUsageVM> MeasureAsync(CancellationToken cancellationToken = default);
}

public sealed class AppStorageMeasurer : IAppStorageMeasurer
{
    public const string OverlayMarker = "_overlay_";

    private static readonly EnumerationOptions OneLevel = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false
    };

    private readonly IAppStorageFolderResolver _folders;
    private readonly IDatabaseSizeReader _database;
    private readonly ILogger<AppStorageMeasurer> _logger;

    public AppStorageMeasurer(IAppStorageFolderResolver folders, IDatabaseSizeReader database, ILogger<AppStorageMeasurer> logger)
    {
        _folders = folders;
        _database = database;
        _logger = logger;
    }

    public async Task<AppStorageUsageVM> MeasureAsync(CancellationToken cancellationToken = default)
    {
        var folders = await _folders.ResolveAsync(cancellationToken);
        var categories = MeasureFolders(Roots(folders), cancellationToken);
        var databaseBytes = await DatabaseBytesAsync(cancellationToken);
        if (databaseBytes is long bytes)
        {
            categories.Add(new AppStorageCategoryVM { Kind = AppStorageKind.Database, Bytes = bytes });
        }

        var fileBytes = categories.Where(c => c.Kind != AppStorageKind.Database).Sum(c => c.Bytes);
        return new AppStorageUsageVM
        {
            FileBytes = fileBytes,
            DatabaseBytes = databaseBytes,
            TotalBytes = fileBytes + (databaseBytes ?? 0),
            Categories = categories.OrderByDescending(c => c.Bytes).ThenBy(c => c.Kind).ToList()
        };
    }

    internal static IReadOnlyList<(AppStorageKind Kind, string? Folder)> Roots(AppStorageFolders folders) =>
    [
        (AppStorageKind.ResizedArtworkCache, folders.ImageCache),
        (AppStorageKind.Artwork, folders.CustomArtwork),
        (AppStorageKind.OriginalArtworkCache, folders.OriginalArtworkCache),
        (AppStorageKind.ProfilePictures, folders.UserImages),
        (AppStorageKind.ScrubThumbnails, folders.VideoThumbnails),
        (AppStorageKind.DownloadedSubtitles, folders.Subtitles),
        (AppStorageKind.SubtitleCache, folders.SubtitleCache),
        (AppStorageKind.LiveTvBuffer, folders.Timeshift),
        (AppStorageKind.MusicAudioCache, folders.AudioCache),
        (AppStorageKind.ActiveTranscodes, folders.Transcode),
        (AppStorageKind.DvrRecordings, folders.Recordings),
        (AppStorageKind.Backups, folders.Backups),
        (AppStorageKind.Logs, folders.Logs),
        (AppStorageKind.Plugins, folders.Plugins),
        (AppStorageKind.GuideCache, folders.EpgCache),
        (AppStorageKind.AudioFingerprints, folders.AudioFingerprints),
        (AppStorageKind.EncryptionKeys, folders.DataProtection),
        (AppStorageKind.Other, folders.DataFolder)
    ];

    private List<AppStorageCategoryVM> MeasureFolders(IReadOnlyList<(AppStorageKind Kind, string? Folder)> roots, CancellationToken cancellationToken)
    {
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var owned = new List<(AppStorageKind Kind, string Folder)>();
        foreach (var (kind, folder) in roots)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            if (claimed.Add(UnusedFileManager.FolderPrefix(folder))) owned.Add((kind, Path.GetFullPath(folder)));
        }

        var categories = new List<AppStorageCategoryVM>();
        foreach (var (kind, folder) in owned)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder)) continue;

            var tally = new Tally(kind, folder);
            var overlays = kind == AppStorageKind.Artwork ? new Tally(AppStorageKind.PosterOverlays, folder) : null;
            Walk(tally, overlays, claimed, cancellationToken);

            categories.Add(tally.ToCategory());
            if (overlays is not null) categories.Add(overlays.ToCategory());
        }
        return categories;
    }

    private void Walk(Tally tally, Tally? overlays, HashSet<string> claimed, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(tally.Folder);
        var unreadable = 0;
        Exception? firstError = null;
        string? firstUnreadable = null;

        while (pending.TryPop(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", OneLevel).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                firstError ??= ex;
                firstUnreadable ??= folder;
                continue;
            }

            var topLevel = string.Equals(folder, tally.Folder, StringComparison.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo directory)
                {
                    if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (claimed.Contains(UnusedFileManager.FolderPrefix(directory.FullName))) continue;
                    pending.Push(directory.FullName);
                    continue;
                }

                if (entry is not FileInfo file || !TryLength(file, out var length)) continue;

                var into = overlays is not null && topLevel && file.Name.Contains(OverlayMarker, StringComparison.Ordinal) ? overlays : tally;
                into.Files++;
                into.Bytes += length;
            }
        }

        if (unreadable > 0)
        {
            _logger.LogWarning(firstError, "Could not read {Count} folder(s) while measuring {Kind} in {Folder}, starting with {First}.",
                unreadable, tally.Kind, tally.Folder, firstUnreadable);
        }
    }

    private static bool TryLength(FileInfo file, out long length)
    {
        try
        {
            length = file.Length;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            length = 0;
            return false;
        }
    }

    private async Task<long?> DatabaseBytesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _database.GetSizeBytesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not read the database size.");
            return null;
        }
    }

    private sealed class Tally(AppStorageKind kind, string folder)
    {
        public AppStorageKind Kind { get; } = kind;
        public string Folder { get; } = folder;
        public int Files { get; set; }
        public long Bytes { get; set; }

        public AppStorageCategoryVM ToCategory() => new() { Kind = Kind, Folder = Folder, Files = Files, Bytes = Bytes };
    }
}
