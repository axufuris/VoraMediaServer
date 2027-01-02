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
    ConvertedBooks,
    ComicPages,
    ReadAlong,
    SpeechModels,
    OfflineCopies,
    EncryptionKeys,
    Other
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
    public long ApplicationBytes { get; set; }
    public long? DatabaseBytes { get; set; }
    public List<AppStorageCategoryVM> Categories { get; set; } = new();
}
