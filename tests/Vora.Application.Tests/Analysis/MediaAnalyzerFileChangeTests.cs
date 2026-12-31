using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Analysis;

public sealed class MediaAnalyzerFileChangeTests : IDisposable
{
    private const string CurrentSprites = "v2-webp-10-320";

    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly ISeriesMultiAudioCanvases _canvases = Substitute.For<ISeriesMultiAudioCanvases>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();
    private readonly MediaAnalyzerManager _manager;
    private readonly List<string> _files = new();

    public MediaAnalyzerFileChangeTests()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting());

        _manager = new MediaAnalyzerManager(
            _media,
            _canvases,
            _analyzer,
            Substitute.For<IMarkerAssembler>(),
            new AudioIntroDetector(new AudioFingerprintComparer()),
            settings,
            Substitute.For<Vora.Application.Settings.IHardwareCapabilityService>(),
            Substitute.For<Vora.Application.Streaming.ISubtitleExtractionService>(),
            Substitute.For<Vora.Application.Subtitles.IExternalSubtitleScanner>(),
            _queue,
            Substitute.For<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>(),
            Substitute.For<IClientNotifier>(),
            new Vora.Plugins.Interfaces.NullTaskProgressReporter(),
            Substitute.For<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions()),
            NullLogger<MediaAnalyzerManager>.Instance);
    }

    public void Dispose()
    {
        foreach (var file in _files) File.Delete(file);
    }

    private string FileOfSize(int bytes)
    {
        // A random name from the system can contain "4k", which reads as a resolution. Hex cannot.
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(path, new byte[bytes]);
        _files.Add(path);
        return path;
    }

    private Movie ItemWithThumbnails(params MediaPart[] parts)
    {
        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Title = "Dead Snow",
            MarkersAnalyzedAt = DateTime.UtcNow,
            VideoThumbnailSpriteVersion = CurrentSprites,
            MediaParts = parts.ToList()
        };
        foreach (var part in parts) part.MediaItemId = movie.Id;
        _media.GetForAnalysisAsync(movie.Id).Returns(movie);
        return movie;
    }

    private void Probes(MediaPart part) =>
        _analyzer.AnalyzeFileAsync(part.FilePath, Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult { Duration = TimeSpan.FromMinutes(91), FileSizeBytes = new FileInfo(part.FilePath).Length });

    [Fact]
    public async Task A_replaced_file_makes_the_thumbnails_and_markers_stale()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(20), LastAnalyzedAt = DateTime.UtcNow.AddDays(-30), FileSizeBytes = 10, VideoThumbnailSpriteVersion = CurrentSprites };
        var movie = ItemWithThumbnails(part);
        Probes(part);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.VideoThumbnailSpriteVersion.Should().BeNull();
        part.VideoThumbnailSpriteVersion.Should().BeNull();
        movie.MarkersAnalyzedAt.Should().BeNull();
    }

    private static readonly TimeSpan Runtime = TimeSpan.FromMinutes(91);

    private MediaPart AnalyzedPart(long storedSize, int fileSize, DateTime? analyzedAt) => new()
    {
        Id = Guid.NewGuid(),
        FilePath = FileOfSize(fileSize),
        LastAnalyzedAt = analyzedAt,
        FileSizeBytes = storedSize,
        Duration = Runtime,
        VideoThumbnailSpriteVersion = CurrentSprites,
        VideoTracks = new List<MediaVideoTrack> { new() { StreamIndex = 0, Codec = "hevc", Width = 3840, Height = 2160, IsDefault = true } }
    };

    private void ProbesAs(MediaPart part, TimeSpan duration, int width = 3840, int height = 2160) =>
        _analyzer.AnalyzeFileAsync(part.FilePath, Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult
            {
                Duration = duration,
                FileSizeBytes = new FileInfo(part.FilePath).Length,
                VideoTracks = new List<VideoTrackInfo> { new() { StreamIndex = 0, Codec = "hevc", Width = width, Height = height, IsDefault = true } }
            });

    [Fact]
    public async Task A_file_whose_tags_were_edited_keeps_its_markers_and_thumbnails()
    {
        var markersAt = DateTime.UtcNow.AddDays(-60);
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: DateTime.UtcNow.AddDays(-60));
        var movie = ItemWithThumbnails(part);
        movie.MarkersAnalyzedAt = markersAt;
        ProbesAs(part, Runtime + TimeSpan.FromMilliseconds(40));

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().Be(markersAt);
        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        part.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        part.FileSizeBytes.Should().Be(12);
        part.LastAnalyzedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        await _media.Received(1).SyncMediaTracksAsync(part.Id, Arg.Any<List<MediaVideoTrack>>(), Arg.Any<List<MediaAudioTrack>>(), Arg.Any<List<MediaSubtitleTrack>>(), Arg.Any<SeriesCanvases>());
    }

    [Fact]
    public async Task A_tag_edit_found_by_the_folder_check_keeps_its_markers_and_thumbnails()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: null);
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().NotBeNull();
        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        part.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
    }

    [Fact]
    public async Task A_replacement_that_runs_longer_makes_the_thumbnails_and_markers_stale()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 20, analyzedAt: null);
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime + TimeSpan.FromSeconds(3));

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().BeNull();
        movie.VideoThumbnailSpriteVersion.Should().BeNull();
        part.VideoThumbnailSpriteVersion.Should().BeNull();
    }

    [Fact]
    public async Task A_replacement_with_another_picture_size_makes_the_thumbnails_and_markers_stale()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 20, analyzedAt: DateTime.UtcNow.AddDays(-2));
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime, width: 1920, height: 1080);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().BeNull();
        movie.VideoThumbnailSpriteVersion.Should().BeNull();
    }

    [Fact]
    public async Task An_older_row_without_a_picture_size_is_judged_on_its_duration()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: DateTime.UtcNow.AddDays(-60));
        part.VideoTracks = new List<MediaVideoTrack> { new() { StreamIndex = 0, Codec = "hevc", IsDefault = true } };
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().NotBeNull();
        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
    }

    [Fact]
    public async Task A_first_analysis_marks_the_markers_stale()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(10) };
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.MarkersAnalyzedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_new_version_without_thumbnails_makes_the_title_stale()
    {
        var original = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(10), LastAnalyzedAt = DateTime.UtcNow, FileSizeBytes = 10, VideoThumbnailSpriteVersion = CurrentSprites };
        var added = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(30) };
        var movie = ItemWithThumbnails(original, added);
        Probes(added);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.VideoThumbnailSpriteVersion.Should().BeNull();
        original.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        await _analyzer.DidNotReceive().AnalyzeFileAsync(original.FilePath, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_first_analysis_of_a_file_that_already_has_thumbnails_keeps_them()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(10), VideoThumbnailSpriteVersion = CurrentSprites };
        var movie = ItemWithThumbnails(part);
        Probes(part);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        part.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
    }

    [Fact]
    public async Task A_missing_file_is_not_probed_and_keeps_everything()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mkv"), LastAnalyzedAt = DateTime.UtcNow.AddDays(-3), FileSizeBytes = 10, Duration = TimeSpan.FromMinutes(91), VideoThumbnailSpriteVersion = CurrentSprites };
        var movie = ItemWithThumbnails(part);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        await _analyzer.DidNotReceive().AnalyzeFileAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        part.Duration.Should().Be(TimeSpan.FromMinutes(91));
        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        movie.MarkersAnalyzedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_probe_that_reads_nothing_keeps_the_parts_tracks_markers_and_thumbnails()
    {
        var analyzedAt = DateTime.UtcNow.AddDays(-3);
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = FileOfSize(20), LastAnalyzedAt = analyzedAt, FileSizeBytes = 10, Duration = TimeSpan.FromMinutes(91), VideoThumbnailSpriteVersion = CurrentSprites };
        var movie = ItemWithThumbnails(part);
        _analyzer.AnalyzeFileAsync(part.FilePath, Arg.Any<CancellationToken>()).Returns(new MediaAnalysisResult());

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        part.LastAnalyzedAt.Should().Be(analyzedAt);
        part.Duration.Should().Be(TimeSpan.FromMinutes(91));
        movie.VideoThumbnailSpriteVersion.Should().Be(CurrentSprites);
        movie.MarkersAnalyzedAt.Should().NotBeNull();
        await _media.DidNotReceive().SyncMediaTracksAsync(Arg.Any<Guid>(), Arg.Any<List<MediaVideoTrack>>(), Arg.Any<List<MediaAudioTrack>>(), Arg.Any<List<MediaSubtitleTrack>>(), Arg.Any<SeriesCanvases>());
    }

    [Fact]
    public async Task A_file_without_a_resolution_in_its_name_takes_the_measured_one_and_is_redrawn()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: null);
        var movie = ItemWithThumbnails(part);
        movie.LastOverlayGeneratedAt = DateTime.UtcNow;
        ProbesAs(part, Runtime, 1920, 800);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        part.Resolution.Should().Be("1080p");
        movie.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_file_replaced_by_another_resolution_under_the_same_name_takes_the_new_one()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: DateTime.UtcNow);
        part.Resolution = "1080p";
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        part.Resolution.Should().Be("2160p");
    }

    [Fact]
    public async Task A_file_that_now_carries_a_second_language_is_redrawn()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: DateTime.UtcNow);
        part.Resolution = "2160p";
        part.AudioTracks = [new MediaAudioTrack { StreamIndex = 1, Codec = "eac3", Language = "eng" }];
        var movie = ItemWithThumbnails(part);
        movie.LastOverlayGeneratedAt = DateTime.UtcNow.AddDays(-1);
        _analyzer.AnalyzeFileAsync(part.FilePath, Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult
            {
                Duration = Runtime,
                FileSizeBytes = new FileInfo(part.FilePath).Length,
                VideoTracks = [new VideoTrackInfo { StreamIndex = 0, Codec = "hevc", Width = 3840, Height = 2160, IsDefault = true }],
                AudioTracks = [new AudioTrackInfo { StreamIndex = 1, Codec = "eac3", Language = "eng" }, new AudioTrackInfo { StreamIndex = 2, Codec = "eac3", Language = "ger" }]
            });

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_file_whose_resolution_is_unchanged_keeps_its_poster()
    {
        var drawnAt = DateTime.UtcNow.AddDays(-1);
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: DateTime.UtcNow);
        part.Resolution = "2160p";
        var movie = ItemWithThumbnails(part);
        movie.LastOverlayGeneratedAt = drawnAt;
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        movie.LastOverlayGeneratedAt.Should().Be(drawnAt);
    }

    [Fact]
    public async Task An_episodes_new_tracks_that_change_its_show_queue_the_shows_poster_redraw()
    {
        var showId = Guid.NewGuid();
        var canvases = new SeriesCanvases(Shows: true, Seasons: true);
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: null);
        var episode = new Episode { Id = Guid.NewGuid(), Title = "Pilot", LibraryId = Guid.NewGuid(), MediaParts = [part] };
        part.MediaItemId = episode.Id;
        _media.GetForAnalysisAsync(episode.Id).Returns(episode);
        _canvases.InLibraryAsync(episode.LibraryId).Returns(canvases);
        _media.SyncMediaTracksAsync(part.Id, Arg.Any<List<MediaVideoTrack>>(), Arg.Any<List<MediaAudioTrack>>(), Arg.Any<List<MediaSubtitleTrack>>(), canvases)
            .Returns([showId]);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(episode.Id, TestContext.Current.CancellationToken);

        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(showId);
    }

    [Fact]
    public async Task A_movies_tracks_never_ask_which_series_canvases_draw_the_tag()
    {
        var part = AnalyzedPart(storedSize: 10, fileSize: 12, analyzedAt: null);
        var movie = ItemWithThumbnails(part);
        ProbesAs(part, Runtime);

        await _manager.AnalyzeMediaFileAsync(movie.Id, TestContext.Current.CancellationToken);

        await _canvases.DidNotReceiveWithAnyArgs().InLibraryAsync(default);
        await _media.Received(1).SyncMediaTracksAsync(part.Id, Arg.Any<List<MediaVideoTrack>>(), Arg.Any<List<MediaAudioTrack>>(), Arg.Any<List<MediaSubtitleTrack>>(), SeriesCanvases.None);
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }
}
