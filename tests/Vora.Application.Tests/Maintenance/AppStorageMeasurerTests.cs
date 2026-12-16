using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Backups;
using Vora.Application.Maintenance;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Maintenance;

public sealed class AppStorageMeasurerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-usage-" + Guid.NewGuid().ToString("N"));
    private readonly IBackupManager _backups = Substitute.For<IBackupManager>();
    private readonly IDatabaseSizeReader _database = Substitute.For<IDatabaseSizeReader>();
    private readonly ServerSetting _settings;
    private readonly StoragePathsOptions _paths;
    private string? _locked;

    private string Data => Path.Combine(_root, "data");
    private string Artwork => Path.Combine(Data, "custom_artwork");
    private string Thumbnails => Path.Combine(Data, "video-thumbnails");
    private string Backups => Path.Combine(Data, "backups");
    private string Transcode => Path.Combine(_root, "transcode");

    public AppStorageMeasurerTests()
    {
        _paths = new StoragePathsOptions
        {
            CustomArtwork = Artwork,
            VideoThumbnails = Thumbnails,
            Backups = Backups
        };
        _settings = new ServerSetting { TranscoderTempDirectory = Transcode };
        _backups.GetEffectiveDirectoryAsync(Arg.Any<CancellationToken>()).Returns(Backups);
        _database.GetSizeBytesAsync(Arg.Any<CancellationToken>()).Returns(5_000L);
    }

    public void Dispose()
    {
        if (_locked is not null && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private AppStorageMeasurer Measurer()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_settings);
        var thumbnails = Substitute.For<IVideoThumbnailStorageService>();
        thumbnails.RootDirectory.Returns(StorageRoots.VideoThumbnails(_paths));
        var subtitleCache = Substitute.For<ISubtitleExtractionService>();
        subtitleCache.GetCacheDirectory(Arg.Any<string>()).Returns(call => Path.Combine(call.Arg<string>(), "subcache"));
        var folders = new AppStorageFolderResolver(settings, thumbnails, subtitleCache, _backups, Options.Create(_paths), NullLogger<AppStorageFolderResolver>.Instance);
        return new AppStorageMeasurer(folders, _database, NullLogger<AppStorageMeasurer>.Instance);
    }

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private static AppStorageCategoryVM Kind(AppStorageUsageVM usage, AppStorageKind kind) => usage.Categories.Single(c => c.Kind == kind);

    [Fact]
    public async Task Artwork_overlays_and_the_resized_cache_are_counted_apart()
    {
        Write(Path.Combine(Artwork, "media_1_poster_a.jpg"), 100);
        Write(Path.Combine(Artwork, "media_1_still_2.jpg"), 20);
        Write(Path.Combine(Artwork, "coll_2_poster.png"), 30);
        Write(Path.Combine(Artwork, $"{Guid.NewGuid()}_overlay_abc.jpg"), 400);
        Write(Path.Combine(Artwork, "imagecache", "poster", "x_overlay_.webp"), 7);
        Write(Path.Combine(Artwork, "imagecache", "backdrop", "y.webp"), 8);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        Kind(usage, AppStorageKind.Artwork).Should().BeEquivalentTo(new { Files = 3, Bytes = 150L, Folder = Path.GetFullPath(Artwork) });
        Kind(usage, AppStorageKind.PosterOverlays).Should().BeEquivalentTo(new { Files = 1, Bytes = 400L });
        Kind(usage, AppStorageKind.ResizedArtworkCache).Should().BeEquivalentTo(new { Files = 2, Bytes = 15L });
    }

    [Fact]
    public async Task Every_file_counts_once_in_the_most_specific_folder_and_other_skips_every_named_one()
    {
        Write(Path.Combine(Data, "stray.bin"), 11);
        Write(Path.Combine(Data, "Metadata", "old.json"), 12);
        Write(Path.Combine(Data, ".hidden"), 13);
        Write(Path.Combine(Data, "users", "profile_a.png"), 50);
        Write(Path.Combine(Data, "logs", "vora.log"), 60);
        Write(Path.Combine(Data, "dp-keys", "key.xml"), 70);
        Write(Path.Combine(Data, "subtitles", "ab", "x.srt"), 80);
        Write(Path.Combine(Data, "iptv", "dvr", "Show_20260101_200000.ts"), 90);
        Write(Path.Combine(Data, "iptv", "epg_cache", "guide.xml"), 91);
        Write(Path.Combine(Thumbnails, "ab", "item", "sprite.jpg"), 92);
        Write(Path.Combine(Backups, "vora-backup-1.zip"), 93);
        Write(Path.Combine(Artwork, "media_1.jpg"), 94);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        Kind(usage, AppStorageKind.Other).Should().BeEquivalentTo(new { Files = 3, Bytes = 36L, Folder = Path.GetFullPath(Data) });
        Kind(usage, AppStorageKind.ProfilePictures).Bytes.Should().Be(50);
        Kind(usage, AppStorageKind.Logs).Bytes.Should().Be(60);
        Kind(usage, AppStorageKind.EncryptionKeys).Bytes.Should().Be(70);
        Kind(usage, AppStorageKind.DownloadedSubtitles).Bytes.Should().Be(80);
        Kind(usage, AppStorageKind.DvrRecordings).Bytes.Should().Be(90);
        Kind(usage, AppStorageKind.GuideCache).Bytes.Should().Be(91);
        Kind(usage, AppStorageKind.ScrubThumbnails).Bytes.Should().Be(92);
        Kind(usage, AppStorageKind.Backups).Bytes.Should().Be(93);
        Kind(usage, AppStorageKind.Artwork).Bytes.Should().Be(94);
        usage.FileBytes.Should().Be(36 + 50 + 60 + 70 + 80 + 90 + 91 + 92 + 93 + 94);
        usage.Categories.Where(c => c.Kind != AppStorageKind.Database).Sum(c => c.Bytes).Should().Be(usage.FileBytes);
    }

    [Fact]
    public async Task The_transcode_folder_is_split_into_its_caches_and_active_streams()
    {
        Write(Path.Combine(Transcode, "abc.m3u8"), 1);
        Write(Path.Combine(Transcode, "abc_0.ts"), 100);
        Write(Path.Combine(Transcode, "subcache", "p_t_f.vtt"), 20);
        Write(Path.Combine(Transcode, "audiocache", "t_320k_f.mp3"), 30);
        Write(Path.Combine(Transcode, "timeshift", "key", "session", "seg_1.ts"), 40);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        Kind(usage, AppStorageKind.ActiveTranscodes).Should().BeEquivalentTo(new { Files = 2, Bytes = 101L });
        Kind(usage, AppStorageKind.SubtitleCache).Bytes.Should().Be(20);
        Kind(usage, AppStorageKind.MusicAudioCache).Bytes.Should().Be(30);
        Kind(usage, AppStorageKind.LiveTvBuffer).Bytes.Should().Be(40);
    }

    [Fact]
    public async Task A_named_folder_inside_another_is_taken_out_of_it_wherever_it_is_set()
    {
        _paths.Logs = Path.Combine(Artwork, "logs-here");
        Write(Path.Combine(Artwork, "media_1.jpg"), 10);
        Write(Path.Combine(Artwork, "logs-here", "vora.log"), 25);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        Kind(usage, AppStorageKind.Artwork).Bytes.Should().Be(10);
        Kind(usage, AppStorageKind.Logs).Bytes.Should().Be(25);
        usage.FileBytes.Should().Be(35);
    }

    [Fact]
    public async Task Two_settings_on_one_folder_count_it_once()
    {
        _paths.Logs = Backups;
        Write(Path.Combine(Backups, "vora-backup-1.zip"), 40);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        usage.Categories.Where(c => c.Bytes == 40).Should().ContainSingle();
        usage.FileBytes.Should().Be(40);
    }

    [Fact]
    public async Task Folders_that_do_not_exist_are_left_out_and_an_empty_one_shows_nothing_used()
    {
        Directory.CreateDirectory(Artwork);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        usage.Categories.Should().NotContain(c => c.Kind == AppStorageKind.Logs || c.Kind == AppStorageKind.ActiveTranscodes);
        Kind(usage, AppStorageKind.Artwork).Should().BeEquivalentTo(new { Files = 0, Bytes = 0L });
        Kind(usage, AppStorageKind.PosterOverlays).Bytes.Should().Be(0);
    }

    [Fact]
    public async Task The_database_is_its_own_row_in_the_total_and_left_out_when_it_cannot_be_read()
    {
        Write(Path.Combine(Artwork, "media_1.jpg"), 10);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        usage.Categories[0].Should().BeEquivalentTo(new { Kind = AppStorageKind.Database, Folder = (string?)null, Bytes = 5_000L });
        usage.DatabaseBytes.Should().Be(5_000);
        usage.TotalBytes.Should().Be(5_010);

        _database.GetSizeBytesAsync(Arg.Any<CancellationToken>()).Returns<long>(_ => throw new InvalidOperationException("no database"));
        var withoutDatabase = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        withoutDatabase.DatabaseBytes.Should().BeNull();
        withoutDatabase.Categories.Should().NotContain(c => c.Kind == AppStorageKind.Database);
        withoutDatabase.TotalBytes.Should().Be(10);
    }

    [Fact]
    public async Task Categories_come_largest_first()
    {
        Write(Path.Combine(Artwork, "media_1.jpg"), 10);
        Write(Path.Combine(Backups, "vora-backup-1.zip"), 9_000);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        usage.Categories.Select(c => c.Bytes).Should().BeInDescendingOrder();
        usage.Categories[0].Kind.Should().Be(AppStorageKind.Backups);
    }

    [Fact]
    public async Task A_backup_folder_that_cannot_be_opened_leaves_out_only_the_backups()
    {
        _backups.GetEffectiveDirectoryAsync(Arg.Any<CancellationToken>()).Returns<string>(_ => throw new UnauthorizedAccessException("denied"));
        Write(Path.Combine(Backups, "vora-backup-1.zip"), 40);
        Write(Path.Combine(Artwork, "media_1.jpg"), 10);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        usage.Categories.Should().NotContain(c => c.Kind == AppStorageKind.Backups);
        Kind(usage, AppStorageKind.Artwork).Bytes.Should().Be(10);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_does_not_stop_the_others()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Assert.Skip("Needs a Unix user that file permissions apply to.");
            return;
        }

        var locked = _locked = Path.Combine(Thumbnails, "ab");
        Write(Path.Combine(locked, "item", "sprite.jpg"), 92);
        Write(Path.Combine(Thumbnails, "cd", "item", "sprite.jpg"), 8);
        Write(Path.Combine(Artwork, "media_1.jpg"), 10);
        File.SetUnixFileMode(locked, UnixFileMode.None);

        var usage = await Measurer().MeasureAsync(TestContext.Current.CancellationToken);

        Kind(usage, AppStorageKind.ScrubThumbnails).Bytes.Should().Be(8);
        Kind(usage, AppStorageKind.Artwork).Bytes.Should().Be(10);
    }
}
