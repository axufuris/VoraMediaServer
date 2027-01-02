namespace Vora.Application.Settings;

public static class StorageRoots
{
    private const string ShippedDataFolderName = "data";

    public static string CustomArtwork(StoragePathsOptions paths) => CustomArtwork(paths, AppContext.BaseDirectory);

    public static string OriginalArtworkCache(StoragePathsOptions paths) => OriginalArtworkCache(paths, AppContext.BaseDirectory);

    public static string UserImages(StoragePathsOptions paths) => UserImages(paths, AppContext.BaseDirectory);

    public static string Plugins(StoragePathsOptions paths) => Plugins(paths, AppContext.BaseDirectory);

    public static string AudioFingerprints(StoragePathsOptions paths) => AudioFingerprints(paths, AppContext.BaseDirectory);

    public static string Templates(StoragePathsOptions paths) => Templates(paths, AppContext.BaseDirectory);

    public static string Themes(StoragePathsOptions paths) => Themes(paths, AppContext.BaseDirectory);

    public static string ConvertedBooks(StoragePathsOptions paths) => ConvertedBooks(paths, AppContext.BaseDirectory);

    public static string ComicPages(StoragePathsOptions paths) => ComicPages(paths, AppContext.BaseDirectory);
    public static string ReadAlong(StoragePathsOptions paths) => ReadAlong(paths, AppContext.BaseDirectory);

    public static string Models(StoragePathsOptions paths) => Models(paths, AppContext.BaseDirectory);

    public static string OfflineCopies(StoragePathsOptions paths) => OfflineCopies(paths, AppContext.BaseDirectory);

    public static string EpgCache(StoragePathsOptions paths) => EpgCache(paths, AppContext.BaseDirectory);

    public static string IptvDvr(StoragePathsOptions paths, string? configuredInSettings) =>
        IptvDvr(paths, configuredInSettings, AppContext.BaseDirectory);

    public static string VideoThumbnails(StoragePathsOptions paths) => VideoThumbnails(paths, AppContext.BaseDirectory);

    public static string Logs(StoragePathsOptions paths) => Logs(paths, AppContext.BaseDirectory);

    public static string Backups(StoragePathsOptions paths) => Backups(paths, AppContext.BaseDirectory);

    public static string DataProtection(StoragePathsOptions paths) => DataProtection(paths, AppContext.BaseDirectory);

    public static string DataFolder(StoragePathsOptions paths) => DataFolder(paths, AppContext.BaseDirectory);

    public static IReadOnlyList<(string Setting, string Folder)> All(StoragePathsOptions paths, string? dvrFolderInSettings = null) =>
        All(paths, dvrFolderInSettings, AppContext.BaseDirectory);

    internal static string CustomArtwork(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.CustomArtwork) ?? InDataFolder(paths, appFolder, "custom_artwork");

    internal static string OriginalArtworkCache(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.OriginalArtworkCache) ?? InDataFolder(paths, appFolder, "original_artwork_cache");

    internal static string UserImages(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.UserImages) ?? InDataFolder(paths, appFolder, "users");

    internal static string Plugins(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Plugins) ?? InDataFolder(paths, appFolder, "plugins");

    internal static string AudioFingerprints(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.AudioFingerprints) ?? InDataFolder(paths, appFolder, "audiofingerprints");

    internal static string Templates(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Templates) ?? InDataFolder(paths, appFolder, "templates");

    internal static string Themes(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Themes) ?? InDataFolder(paths, appFolder, "themes");

    internal static string ConvertedBooks(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.ConvertedBooks) ?? InDataFolder(paths, appFolder, Path.Combine("bookcache", "converted"));

    internal static string ComicPages(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.ComicPages) ?? InDataFolder(paths, appFolder, Path.Combine("bookcache", "pages"));
    internal static string ReadAlong(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.ReadAlong) ?? InDataFolder(paths, appFolder, "readalong");

    internal static string Models(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Models) ?? InDataFolder(paths, appFolder, "models");

    internal static string OfflineCopies(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.OfflineCopies) ?? InDataFolder(paths, appFolder, "offlinecopies");

    internal static string EpgCache(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.EpgCache) ?? InDataFolder(paths, appFolder, Path.Combine("iptv", "epg_cache"));

    internal static string IptvDvr(StoragePathsOptions paths, string? configuredInSettings, string appFolder) =>
        Configured(configuredInSettings) ?? Configured(paths.IptvDvr) ?? InDataFolder(paths, appFolder, Path.Combine("iptv", "dvr"));

    internal static string VideoThumbnails(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.VideoThumbnails) ?? InDataFolder(paths, appFolder, "video-thumbnails");

    internal static string Logs(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Logs) ?? InDataFolder(paths, appFolder, "logs");

    internal static string Backups(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.Backups) ?? InDataFolder(paths, appFolder, "backups");

    internal static string DataProtection(StoragePathsOptions paths, string appFolder) =>
        Configured(paths.DataProtection) ?? InDataFolder(paths, appFolder, "dp-keys");

    internal static string DataFolder(StoragePathsOptions paths, string appFolder) =>
        ConfiguredDataFolder(paths) ?? Path.Combine(appFolder, ShippedDataFolderName);

    internal static IReadOnlyList<(string Setting, string Folder)> All(StoragePathsOptions paths, string? dvrFolderInSettings, string appFolder) =>
    [
        (nameof(StoragePathsOptions.CustomArtwork), CustomArtwork(paths, appFolder)),
        (nameof(StoragePathsOptions.OriginalArtworkCache), OriginalArtworkCache(paths, appFolder)),
        (nameof(StoragePathsOptions.UserImages), UserImages(paths, appFolder)),
        (nameof(StoragePathsOptions.Plugins), Plugins(paths, appFolder)),
        (nameof(StoragePathsOptions.Templates), Templates(paths, appFolder)),
        (nameof(StoragePathsOptions.Themes), Themes(paths, appFolder)),
        (nameof(StoragePathsOptions.ConvertedBooks), ConvertedBooks(paths, appFolder)),
        (nameof(StoragePathsOptions.ComicPages), ComicPages(paths, appFolder)),
        (nameof(StoragePathsOptions.ReadAlong), ReadAlong(paths, appFolder)),
        (nameof(StoragePathsOptions.Models), Models(paths, appFolder)),
        (nameof(StoragePathsOptions.OfflineCopies), OfflineCopies(paths, appFolder)),
        (nameof(StoragePathsOptions.EpgCache), EpgCache(paths, appFolder)),
        (nameof(StoragePathsOptions.IptvDvr), IptvDvr(paths, dvrFolderInSettings, appFolder)),
        (nameof(StoragePathsOptions.VideoThumbnails), VideoThumbnails(paths, appFolder)),
        (nameof(StoragePathsOptions.AudioFingerprints), AudioFingerprints(paths, appFolder)),
        (nameof(StoragePathsOptions.Logs), Logs(paths, appFolder)),
        (nameof(StoragePathsOptions.Backups), Backups(paths, appFolder)),
        (nameof(StoragePathsOptions.DataProtection), DataProtection(paths, appFolder)),
    ];

    private static string InDataFolder(StoragePathsOptions paths, string appFolder, string name) =>
        Path.Combine(DataFolder(paths, appFolder), name);

    private static string? ConfiguredDataFolder(StoragePathsOptions paths)
    {
        string?[] besideOneAnother =
        [
            paths.CustomArtwork, paths.OriginalArtworkCache, paths.UserImages, paths.Plugins, paths.Subtitles,
            paths.VideoThumbnails, paths.Backups, paths.Logs, paths.DataProtection, paths.Metadata, paths.AudioFingerprints,
            paths.Templates, paths.Themes
        ];

        foreach (var path in besideOneAnother)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;

            var parent = Path.GetDirectoryName(path.TrimEnd('/', '\\'));
            if (!string.IsNullOrWhiteSpace(parent)) return parent;
        }

        return null;
    }

    private static string? Configured(string? path) => string.IsNullOrWhiteSpace(path) ? null : path;
}
