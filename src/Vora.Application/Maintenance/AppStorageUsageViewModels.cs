namespace Vora.Application.Maintenance;

public enum AppStorageKind
{
    Artwork,
    PosterOverlays,
    ResizedArtworkCache,
    OriginalArtworkCache,
    ProfilePictures,
    ScrubThumbnails,
    DownloadedSubtitles,
    SubtitleCache,
    ActiveTranscodes,
    LiveTvBuffer,
    MusicAudioCache,
    DvrRecordings,
    Backups,
    Logs,
    Plugins,
    GuideCache,
    AudioFingerprints,
    EncryptionKeys,
    Other,
    Database
}

public sealed class AppStorageCategoryVM
{
    public AppStorageKind Kind { get; set; }
    public string? Folder { get; set; }
    public int Files { get; set; }
    public long Bytes { get; set; }
}

public sealed class AppStorageUsageVM
{
    public DateTime MeasuredAt { get; set; }
    public long TotalBytes { get; set; }
    public long FileBytes { get; set; }
    public long? DatabaseBytes { get; set; }
    public List<AppStorageCategoryVM> Categories { get; set; } = new();
}
