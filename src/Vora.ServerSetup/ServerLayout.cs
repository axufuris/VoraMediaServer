using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal sealed record ServerLayout(string AppFolder, string DataRoot)
{
    public static readonly IReadOnlyList<(string Setting, string Folder)> StorageFolders =
    [
        ("CustomArtwork", "custom_artwork"),
        ("OriginalArtworkCache", "original_artwork_cache"),
        ("UserImages", "users"),
        ("Plugins", "plugins"),
        ("VideoThumbnails", "video-thumbnails"),
        ("Subtitles", "subtitles"),
        ("Logs", "logs"),
        ("Backups", "backups"),
        ("DataProtection", "dp-keys"),
        ("EpgCache", @"iptv\epg_cache"),
        ("IptvDvr", @"iptv\dvr"),
        ("Metadata", "metadata"),
        ("AudioFingerprints", "audiofingerprints"),
        ("Templates", "templates"),
        ("Themes", "themes"),
        ("ConvertedBooks", @"bookcache\converted"),
        ("ComicPages", @"bookcache\pages"),
        ("ReadAlong", "readalong"),
        ("Models", "models"),
        ("OfflineCopies", "offlinecopies")
    ];

    public static string DefaultDataRoot =>
        ServiceSecurity.Join(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Vora");

    public string ServerExe => Join(AppFolder, "Vora.Api.exe");

    public string UpdaterExe => Join(Join(AppFolder, "updater"), "Vora.Updater.exe");

    public string PostgresBin => Join(Join(AppFolder, "postgres"), "bin");

    public string InitDb => Join(PostgresBin, "initdb.exe");

    public string PgCtl => Join(PostgresBin, "pg_ctl.exe");

    public string ConfigFolder => Join(DataRoot, "config");

    public string ConfigFile => Join(ConfigFolder, "appsettings.json");

    public string Data => Join(DataRoot, "data");

    public string Logs => Join(Data, "logs");

    public string Transcode => Join(DataRoot, "transcode");

    public string Temp => Join(DataRoot, "temp");

    public string Updates => Join(DataRoot, "updates");

    public string PostgresData => Join(DataRoot, "postgres-data");

    public IEnumerable<(string Setting, string Folder)> Storage =>
        StorageFolders.Select(entry => (entry.Setting, Join(Data, entry.Folder)));

    public IEnumerable<string> FoldersToCreate =>
        [DataRoot, ConfigFolder, Data, .. Storage.Select(entry => entry.Folder), Transcode, Temp, Updates];

    private static string Join(string folder, string name) => ServiceSecurity.Join(folder, name);
}
