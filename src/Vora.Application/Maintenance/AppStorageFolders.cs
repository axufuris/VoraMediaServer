using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Backups;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Subtitles;
using Vora.Application.Thumbnails;

namespace Vora.Application.Maintenance;

public sealed record AppStorageFolders
{
    public const string ImageCacheFolderName = "imagecache";
    public const string AudioCacheFolderName = "audiocache";

    public required string DataFolder { get; init; }
    public required string CustomArtwork { get; init; }
    public required string OriginalArtworkCache { get; init; }
    public required string UserImages { get; init; }
    public required string VideoThumbnails { get; init; }
    public required string Subtitles { get; init; }
    public required string Transcode { get; init; }
    public required string SubtitleCache { get; init; }
    public required string Recordings { get; init; }
    public string? Backups { get; init; }
    public required string Logs { get; init; }
    public required string Plugins { get; init; }
    public required string EpgCache { get; init; }
    public required string AudioFingerprints { get; init; }
    public required string DataProtection { get; init; }
    public required string ConvertedBooks { get; init; }
    public required string ComicPages { get; init; }
    public required string ReadAlong { get; init; }
    public required string Models { get; init; }
    public required string OfflineCopies { get; init; }
    public string? Metadata { get; init; }

    public string ImageCache => Path.Combine(CustomArtwork, ImageCacheFolderName);
    public string AudioCache => Path.Combine(Transcode, AudioCacheFolderName);
    public string Timeshift => Path.Combine(Transcode, TimeshiftCoordinator.TimeshiftSubdirectory);

    public IReadOnlyList<string> Roots =>
        new[]
        {
            CustomArtwork, UserImages, VideoThumbnails, Subtitles, OriginalArtworkCache, Plugins, Backups, Recordings,
            Transcode, AudioFingerprints, Logs, DataProtection, EpgCache, Metadata, ConvertedBooks, ComicPages, ReadAlong, Models, OfflineCopies
        }
        .OfType<string>()
        .Where(folder => !string.IsNullOrWhiteSpace(folder))
        .ToList();
}

public interface IAppStorageFolderResolver
{
    Task<AppStorageFolders> ResolveAsync(CancellationToken cancellationToken = default);
}

public sealed class AppStorageFolderResolver : IAppStorageFolderResolver
{
    private readonly ISystemSettingsRepository _settings;
    private readonly IVideoThumbnailStorageService _videoThumbnails;
    private readonly ISubtitleExtractionService _subtitleCache;
    private readonly IBackupManager _backups;
    private readonly StoragePathsOptions _paths;
    private readonly ILogger<AppStorageFolderResolver> _logger;

    public AppStorageFolderResolver(
        ISystemSettingsRepository settings,
        IVideoThumbnailStorageService videoThumbnails,
        ISubtitleExtractionService subtitleCache,
        IBackupManager backups,
        IOptions<StoragePathsOptions> paths,
        ILogger<AppStorageFolderResolver> logger)
    {
        _settings = settings;
        _videoThumbnails = videoThumbnails;
        _subtitleCache = subtitleCache;
        _backups = backups;
        _paths = paths.Value;
        _logger = logger;
    }

    public async Task<AppStorageFolders> ResolveAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settings.GetSettingsAsync();
        var transcode = StreamManager.ResolveTempDirectory(settings);

        return new AppStorageFolders
        {
            DataFolder = StorageRoots.DataFolder(_paths),
            CustomArtwork = StorageRoots.CustomArtwork(_paths),
            OriginalArtworkCache = StorageRoots.OriginalArtworkCache(_paths),
            UserImages = StorageRoots.UserImages(_paths),
            VideoThumbnails = _videoThumbnails.RootDirectory,
            Subtitles = SubtitleStorePath.Resolve(_paths),
            Transcode = transcode,
            SubtitleCache = _subtitleCache.GetCacheDirectory(transcode),
            Recordings = StorageRoots.IptvDvr(_paths, settings.DvrStoragePath),
            Backups = await BackupFolderAsync(cancellationToken),
            Logs = StorageRoots.Logs(_paths),
            Plugins = StorageRoots.Plugins(_paths),
            EpgCache = StorageRoots.EpgCache(_paths),
            AudioFingerprints = StorageRoots.AudioFingerprints(_paths),
            DataProtection = StorageRoots.DataProtection(_paths),
            ConvertedBooks = StorageRoots.ConvertedBooks(_paths),
            ComicPages = StorageRoots.ComicPages(_paths),
            ReadAlong = StorageRoots.ReadAlong(_paths),
            Models = StorageRoots.Models(_paths),
            OfflineCopies = StorageRoots.OfflineCopies(_paths),
            Metadata = string.IsNullOrWhiteSpace(_paths.Metadata) ? null : _paths.Metadata
        };
    }

    private async Task<string?> BackupFolderAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _backups.GetEffectiveDirectoryAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not open the backup folder.");
            return null;
        }
    }
}
