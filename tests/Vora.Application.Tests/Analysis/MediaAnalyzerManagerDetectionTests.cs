using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Analysis;

public class MediaAnalyzerManagerDetectionTests
{
    private readonly IMediaRepository _media;
    private readonly IMediaAnalyzerService _analyzer;
    private readonly IMarkerAssembler _assembler;
    private readonly ISystemSettingsRepository _settings;
    private readonly ITaskQueueManager _queue;
    private readonly IClientNotifier _notifier;
    private readonly MediaAnalyzerManager _manager;

    public MediaAnalyzerManagerDetectionTests()
    {
        _media = Substitute.For<IMediaRepository>();
        _media.GetMarkersAsync(Arg.Any<Guid>()).Returns(_ => new List<MediaItemMarker>());
        _analyzer = Substitute.For<IMediaAnalyzerService>();
        _assembler = Substitute.For<IMarkerAssembler>();
        _settings = Substitute.For<ISystemSettingsRepository>();
        _queue = Substitute.For<ITaskQueueManager>();
        _notifier = Substitute.For<IClientNotifier>();

        _settings.GetSettingsAsync().Returns(new ServerSetting
        {
            RunDetections = DetectionTrigger.OnAdditionAndSchedule,
            SilenceThresholdOffsetDb = -10,
            SilenceMinDurationMovieSec = 3,
            SilenceMinDurationEpisodeSec = 2,
            BlackFrameMinDurationSec = 1,
            EpisodeIntroClusterToleranceSec = 3,
            EpisodeIntroClusterMinAgreementPct = 60
        });

        var scopeFactory = Substitute.For<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>();
        var scope = Substitute.For<Microsoft.Extensions.DependencyInjection.IServiceScope>();
        var scopedProvider = Substitute.For<IServiceProvider>();
        scopeFactory.CreateScope().Returns(scope);
        scope.ServiceProvider.Returns(scopedProvider);

        _manager = new MediaAnalyzerManager(
            _media, Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(), _analyzer, _assembler,
            new AudioIntroDetector(new AudioFingerprintComparer()),
            _settings,
            Substitute.For<Vora.Application.Settings.IHardwareCapabilityService>(),
            Substitute.For<Vora.Application.Streaming.ISubtitleExtractionService>(),
            Substitute.For<Vora.Application.Subtitles.IExternalSubtitleScanner>(),
            _queue,
            Substitute.For<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>(),
            _notifier,
            new Vora.Plugins.Interfaces.NullTaskProgressReporter(),
            scopeFactory,
            Microsoft.Extensions.Options.Options.Create(new Vora.Application.Settings.StoragePathsOptions()),
            NullLogger<MediaAnalyzerManager>.Instance);

        // The season path fans out episode detection through a DI scope; resolve
        // it back to this same manager so the parallel branch exercises the SUT.
        scopedProvider.GetService(typeof(IMediaAnalyzerManager)).Returns(_manager);
    }

    private void StubMovieReady(Guid id, string filePath, TimeSpan duration, double? meanDb)
    {
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = true, EnableCreditsDetection = true });
        _media.GetSilenceDetectionInputsAsync(id).Returns(new SilenceDetectionInputsDto
        { FilePaths = new List<string> { filePath }, Duration = duration });
        _analyzer.ProbeMeanVolumeDbAsync(filePath, Arg.Any<CancellationToken>()).Returns(meanDb);
        _analyzer.AnalyzeSilenceDetectionsAsync(filePath, Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult { Duration = duration });
        _assembler.Assemble(Arg.Any<MarkerAssemblerInput>()).Returns(new List<DetectedMarker>
        {
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(80), End = duration }
        });
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_passes_probed_threshold_with_offset_to_analyzer()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv",
            Arg.Is<SilenceDetectionParameters>(p =>
                p.NoiseThresholdDb == -30 &&
                p.MinSilenceDurationSec == 3 &&
                p.MinBlackFrameDurationSec == 1), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_falls_back_to_minus_40_threshold_when_probe_returns_null()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: null);

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.NoiseThresholdDb == -40), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_skips_marker_assembly_when_duration_is_null()
    {
        var id = Guid.NewGuid();
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = true, EnableCreditsDetection = true });
        _media.GetSilenceDetectionInputsAsync(id).Returns(new SilenceDetectionInputsDto
        { FilePaths = new List<string> { "/m/a.mkv" }, Duration = null });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.DidNotReceiveWithAnyArgs().Assemble(default!);
        await _media.DidNotReceive().ReplaceMarkersAsync(Arg.Any<Guid>(), Arg.Any<List<MediaItemMarker>>());
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_persists_markers_and_notifies_on_success()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Credits)));
        await _notifier.Received(1).NotifyMediaAnalysisUpdatedAsync(id);
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_skips_when_library_detection_disabled_and_not_forced()
    {
        var id = Guid.NewGuid();
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = false, EnableCreditsDetection = false });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: false, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().GetMediaFilePathsAsync(Arg.Any<Guid>());
        await _analyzer.DidNotReceiveWithAnyArgs().ProbeMeanVolumeDbAsync(string.Empty, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(LibraryType.HomeVideo, false)]
    [InlineData(LibraryType.Movie, true)]
    public async Task A_scan_looks_for_markers_only_in_libraries_that_have_them(LibraryType type, bool detects)
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = true, EnableCreditsDetection = true, LibraryType = type });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: false, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(detects ? 1 : 0).AnalyzeSilenceDetectionsAsync("/m/a.mkv", Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_movie_library_with_intro_detection_off_gets_no_intro_search(bool forced)
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = false, EnableCreditsDetection = true, LibraryType = LibraryType.Movie });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: forced, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => !i.DetectIntro && i.DetectCredits));
    }

    [Fact]
    public async Task A_movie_library_with_intro_detection_on_searches_for_an_intro()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = true, EnableCreditsDetection = true, LibraryType = LibraryType.Movie });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => i.DetectIntro && i.DetectCredits));
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_skips_when_no_file_paths_found()
    {
        var id = Guid.NewGuid();
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { EnableIntroDetection = true, EnableCreditsDetection = true });
        _media.GetSilenceDetectionInputsAsync(id).Returns(new SilenceDetectionInputsDto
        { FilePaths = new List<string>() });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.DidNotReceiveWithAnyArgs().ProbeMeanVolumeDbAsync(string.Empty, TestContext.Current.CancellationToken);
        _assembler.DidNotReceiveWithAnyArgs().Assemble(default!);
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_skips_already_analyzed_item_when_not_forced()
    {
        var id = Guid.NewGuid();
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { MarkersAnalyzedAt = DateTime.UtcNow, EnableIntroDetection = true, EnableCreditsDetection = true });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: false, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().GetMediaFilePathsAsync(Arg.Any<Guid>());
        await _analyzer.DidNotReceiveWithAnyArgs().ProbeMeanVolumeDbAsync(string.Empty, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Movies_hand_the_picture_samples_and_chapter_starts_to_the_assembler()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        var samples = new List<PictureSample> { new() { Time = TimeSpan.FromSeconds(5000), Saturation = 0.5, LowLuma = 16, MeanLuma = 25, PeakLuma = 230 } };
        _analyzer.AnalyzeSilenceDetectionsAsync("/m/a.mkv", Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult { PictureSamples = samples });
        _analyzer.ReadChaptersAsync("/m/a.mkv", Arg.Any<CancellationToken>()).Returns(new List<MediaChapter>
        {
            new() { Title = "Chapter 1", Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(4900) },
            new() { Title = "Chapter 2", Start = TimeSpan.FromSeconds(4900), End = TimeSpan.FromMinutes(90) }
        });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: false, forceOverride: true, fingerprintIntro: null, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i =>
            i.PictureSamples == samples && i.ChapterStarts.SequenceEqual(new[] { TimeSpan.FromSeconds(4900) })));
    }

    [Fact]
    public async Task Episodes_hand_the_picture_samples_to_the_assembler()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);
        var samples = new List<PictureSample> { new() { Time = TimeSpan.FromSeconds(2500), Saturation = 30, LowLuma = 30, MeanLuma = 110, PeakLuma = 230 } };
        _analyzer.AnalyzeSilenceDetectionsAsync("/m/ep.mkv", Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>())
            .Returns(new MediaAnalysisResult { PictureSamples = samples });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, fingerprintIntro: null, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => i.IsEpisode && i.PictureSamples == samples));
    }

    [Fact]
    public async Task A_credits_chapter_does_not_stop_the_search_for_an_expected_credits_scene()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        _media.GetSilenceDetectionInputsAsync(id).Returns(new SilenceDetectionInputsDto
        { FilePaths = new List<string> { "/m/a.mkv" }, Duration = TimeSpan.FromMinutes(90), HasPostCreditsStinger = true });
        _analyzer.ReadChaptersAsync("/m/a.mkv", Arg.Any<CancellationToken>()).Returns(new List<MediaChapter>
        {
            new() { Title = "Intro", Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(60) },
            new() { Title = "End Credits", Start = TimeSpan.FromMinutes(82), End = TimeSpan.FromMinutes(90) }
        });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: false, forceOverride: true, fingerprintIntro: null, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv", Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_reanalyzes_already_analyzed_item_when_forced()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);
        _media.GetMarkerDetectionGateAsync(id).Returns(new MarkerDetectionGateDto
        { MarkersAnalyzedAt = DateTime.UtcNow, EnableIntroDetection = true, EnableCreditsDetection = true });

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv", Arg.Any<SilenceDetectionParameters>(), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_windows_the_decode_for_long_items()
    {
        // 90 min: head = IntroWindow (480) + 120 margin = 600; tail = 5400*0.6 - 60 = 3180.
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(90), meanDb: -20);

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.HeadWindowEndSeconds == 600 && p.TailWindowStartSeconds == 3180),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_uses_full_pass_when_windows_would_overlap()
    {
        // 10 min: tail (600*0.6 - 60 = 300) falls before head end (600), so a split
        // would gain nothing — both windows null → single full-file pass.
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/a.mkv", TimeSpan.FromMinutes(10), meanDb: -20);

        await _manager.TriggerMediaItemSilenceDetectionAsync(id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/a.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.HeadWindowEndSeconds == null && p.TailWindowStartSeconds == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunMediaItemSilenceDetectionAsync_uses_episode_silence_duration_for_episodes()
    {
        // Routed via Season → Episode path; the manager should pass the EpisodeSilence duration setting
        var seasonId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { episodeId });

        // Episode stubs
        StubMovieReady(episodeId, "/m/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -25);
        _media.GetMarkersForSeasonAsync(seasonId).Returns(new List<MediaItemMarker>());

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/ep.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.MinSilenceDurationSec == 2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fingerprint_intro_skips_the_head_decode_and_overrides_the_intro()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);
        var fingerprintIntro = new DetectedMarker
        {
            Type = MarkerType.Intro,
            Start = TimeSpan.FromSeconds(90),
            End = TimeSpan.FromSeconds(150)
        };

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, fingerprintIntro, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/ep.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.SkipHeadWindow), Arg.Any<CancellationToken>());
        await _media.Received().ReplaceMarkersAsync(id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Intro && m.Start == TimeSpan.FromSeconds(90) && m.End == TimeSpan.FromSeconds(150))));
    }

    private void StubSubtitles(Guid id, string filePath, Vora.Application.Subtitles.SubtitleTrackTargetDto track) =>
        _media.GetSubtitleExtractionTargetsForItemAsync(id).Returns(new List<Vora.Application.Subtitles.SubtitleExtractionTargetDto>
        {
            new() { MediaItemId = id, FilePath = filePath, Tracks = [track] }
        });

    private static readonly DetectedMarker FingerprintIntro = new()
    {
        Type = MarkerType.Intro,
        Start = TimeSpan.FromSeconds(90),
        End = TimeSpan.FromSeconds(150)
    };

    [Fact]
    public async Task A_previously_on_line_decodes_the_start_up_to_the_fingerprint_intro_and_hands_the_recap_to_the_assembler()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/tv/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);
        StubSubtitles(id, "/tv/ep.mkv", new() { StreamIndex = 3, Codec = "subrip", Language = "eng" });
        _analyzer.ReadSubtitleCuesAsync("/tv/ep.mkv", null, 3, 90, Arg.Any<CancellationToken>()).Returns(new List<SubtitleCue>
        {
            new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Previously on The Terminal List..."),
        });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, FingerprintIntro, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/tv/ep.mkv",
            Arg.Is<SilenceDetectionParameters>(p => !p.SkipHeadWindow && p.HeadWindowEndSeconds == 90), Arg.Any<CancellationToken>());
        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(input =>
            input.RecapCueStart == TimeSpan.FromSeconds(1) && input.KnownIntroStart == TimeSpan.FromSeconds(90) && !input.DetectIntro));
    }

    [Fact]
    public async Task Subtitles_without_a_recap_line_keep_the_fingerprint_episodes_start_undecoded()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/tv/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);
        StubSubtitles(id, "/tv/ep.mkv", new() { StreamIndex = 3, Codec = "subrip", Language = "eng" });
        _analyzer.ReadSubtitleCuesAsync("/tv/ep.mkv", null, 3, 90, Arg.Any<CancellationToken>()).Returns(new List<SubtitleCue>
        {
            new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6), "We go in at dawn."),
        });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, FingerprintIntro, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/tv/ep.mkv",
            Arg.Is<SilenceDetectionParameters>(p => p.SkipHeadWindow), Arg.Any<CancellationToken>());
        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(input => input.RecapCueStart == null));
    }

    [Fact]
    public async Task Only_the_episodes_own_file_and_a_text_track_are_read_for_a_recap_line()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/tv/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);
        _media.GetSubtitleExtractionTargetsForItemAsync(id).Returns(new List<Vora.Application.Subtitles.SubtitleExtractionTargetDto>
        {
            new() { MediaItemId = id, FilePath = "/tv/ep.mkv", Tracks = [new() { StreamIndex = 2, Codec = "hdmv_pgs_subtitle", Language = "eng" }] },
            new() { MediaItemId = id, FilePath = "/tv/ep.2160p.mkv", Tracks = [new() { StreamIndex = 3, Codec = "subrip", Language = "eng" }] },
        });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, FingerprintIntro, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.DidNotReceive().ReadSubtitleCuesAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_movie_is_never_searched_for_a_recap_line()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/movies/film.mkv", TimeSpan.FromMinutes(120), meanDb: -20);
        StubSubtitles(id, "/movies/film.mkv", new() { StreamIndex = 3, Codec = "subrip", Language = "eng" });

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: false, forceOverride: true, fingerprintIntro: null, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.DidNotReceive().ReadSubtitleCuesAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<double>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task No_fingerprint_intro_keeps_the_head_decode()
    {
        var id = Guid.NewGuid();
        StubMovieReady(id, "/m/ep.mkv", TimeSpan.FromMinutes(45), meanDb: -20);

        await _manager.AnalyzeMediaItemMarkersAsync(id, isEpisode: true, forceOverride: true, fingerprintIntro: null, cancellationToken: TestContext.Current.CancellationToken);

        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync("/m/ep.mkv",
            Arg.Is<SilenceDetectionParameters>(p => !p.SkipHeadWindow), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FinalizeSeasonMarkersAsync_snaps_intro_ends_to_canonical_median_when_agreement_met()
    {
        var seasonId = Guid.NewGuid();
        var ep1 = Guid.NewGuid();
        var ep2 = Guid.NewGuid();
        var ep3 = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        // Return non-empty list so RunSeasonSilenceDetectionAsync proceeds past its guard and reaches
        // FinalizeSeasonMarkersAsync. Per-episode detection no-ops because GetMediaFilePathsAsync defaults to null.
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { ep1 });

        _media.GetMarkersForSeasonAsync(seasonId).Returns(new List<MediaItemMarker>
        {
            new() { MediaItemId = ep1, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(120) },
            new() { MediaItemId = ep2, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(122) },
            new() { MediaItemId = ep3, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(123) }
        });
        _media.AreMarkersLockedAsync(Arg.Any<Guid>()).Returns(false);

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        // Median of (120, 122, 123) is 122; tolerance is 3s, so all three fall within cluster.
        // Episode 1 (end=120) and ep3 (end=123) differ from 122 — both should be snapped to 122.
        await _media.Received().ReplaceMarkersAsync(ep1, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Intro && m.End == TimeSpan.FromSeconds(122))));
        await _media.Received().ReplaceMarkersAsync(ep3, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Intro && m.End == TimeSpan.FromSeconds(122))));
    }

    [Fact]
    public async Task FinalizeSeasonMarkersAsync_does_not_snap_when_agreement_below_threshold()
    {
        var seasonId = Guid.NewGuid();
        var ep1 = Guid.NewGuid();
        var ep2 = Guid.NewGuid();
        var ep3 = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { ep1 });

        // Spread is wide: 60, 120, 180. Median is 120, tolerance is 3s → only 1/3 = 33% in cluster < 60% threshold.
        _media.GetMarkersForSeasonAsync(seasonId).Returns(new List<MediaItemMarker>
        {
            new() { MediaItemId = ep1, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(60) },
            new() { MediaItemId = ep2, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(120) },
            new() { MediaItemId = ep3, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(180) }
        });
        _media.AreMarkersLockedAsync(Arg.Any<Guid>()).Returns(false);

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        // No snap should occur — none of the episodes' markers should be persisted via finalize.
        await _media.DidNotReceive().ReplaceMarkersAsync(ep1, Arg.Any<IEnumerable<MediaItemMarker>>());
        await _media.DidNotReceive().ReplaceMarkersAsync(ep2, Arg.Any<IEnumerable<MediaItemMarker>>());
        await _media.DidNotReceive().ReplaceMarkersAsync(ep3, Arg.Any<IEnumerable<MediaItemMarker>>());
    }

    [Fact]
    public async Task FinalizeSeasonMarkersAsync_respects_marker_locks_per_episode()
    {
        var seasonId = Guid.NewGuid();
        var lockedEp = Guid.NewGuid();
        var unlockedEp = Guid.NewGuid();
        var thirdEp = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { unlockedEp });
        _media.GetMarkersForSeasonAsync(seasonId).Returns(new List<MediaItemMarker>
        {
            new() { MediaItemId = lockedEp, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(120) },
            new() { MediaItemId = unlockedEp, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(123) },
            new() { MediaItemId = thirdEp, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(124) }
        });
        _media.AreMarkersLockedAsync(lockedEp).Returns(true);
        _media.AreMarkersLockedAsync(unlockedEp).Returns(false);
        _media.AreMarkersLockedAsync(thirdEp).Returns(false);

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().ReplaceMarkersAsync(lockedEp, Arg.Any<IEnumerable<MediaItemMarker>>());
    }

    [Fact]
    public async Task FinalizeSeasonMarkersAsync_snaps_credits_starts_to_canonical_median()
    {
        var seasonId = Guid.NewGuid();
        var ep1 = Guid.NewGuid();
        var ep2 = Guid.NewGuid();
        var ep3 = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { ep1 });
        _media.GetMarkersForSeasonAsync(seasonId).Returns(new List<MediaItemMarker>
        {
            new() { MediaItemId = ep1, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(40), End = TimeSpan.FromMinutes(45) },
            new() { MediaItemId = ep2, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(40).Add(TimeSpan.FromSeconds(2)), End = TimeSpan.FromMinutes(45) },
            new() { MediaItemId = ep3, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(40).Add(TimeSpan.FromSeconds(3)), End = TimeSpan.FromMinutes(45) }
        });
        _media.AreMarkersLockedAsync(Arg.Any<Guid>()).Returns(false);

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        // Median = 40m+2s = 2402s. ep1 (40m=2400s) and ep3 (40m+3s=2403s) should snap; ep2 already at median.
        await _media.Received().ReplaceMarkersAsync(ep1, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Credits && m.Start == TimeSpan.FromMinutes(40).Add(TimeSpan.FromSeconds(2)))));
        await _media.Received().ReplaceMarkersAsync(ep3, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Any(m => m.Type == MarkerType.Credits && m.Start == TimeSpan.FromMinutes(40).Add(TimeSpan.FromSeconds(2)))));
    }

    [Fact]
    public async Task TriggerLibrarySilenceDetectionAsync_does_not_detect_on_a_scan_when_detections_are_never()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.Never });

        await _manager.TriggerLibrarySilenceDetectionAsync(Guid.NewGuid(), isAdditionTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().GetTopLevelMediaItemIdsByLibraryAsync(Arg.Any<Guid>());
        await _media.DidNotReceive().GetMarkerDetectionTargetIdsAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task TriggerLibrarySilenceDetectionAsync_does_not_detect_on_a_scan_when_detections_are_schedule_only()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.OnSchedule });

        await _manager.TriggerLibrarySilenceDetectionAsync(Guid.NewGuid(), isAdditionTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().GetTopLevelMediaItemIdsByLibraryAsync(Arg.Any<Guid>());
        await _media.DidNotReceive().GetMarkerDetectionTargetIdsAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task TriggerLibrarySilenceDetectionAsync_detects_on_a_scan_when_detections_run_on_addition()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.OnAddition });
        _media.GetMarkerDetectionTargetIdsAsync(Arg.Any<Guid>()).Returns(new List<Guid>());

        await _manager.TriggerLibrarySilenceDetectionAsync(Guid.NewGuid(), isAdditionTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).GetMarkerDetectionTargetIdsAsync(Arg.Any<Guid>());
        await _media.DidNotReceive().GetTopLevelMediaItemIdsByLibraryAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task TriggerLibrarySilenceDetectionAsync_runs_when_forced_even_if_detections_are_never()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.Never });
        _media.GetTopLevelMediaItemIdsByLibraryAsync(Arg.Any<Guid>()).Returns(new List<Guid>());

        await _manager.TriggerLibrarySilenceDetectionAsync(Guid.NewGuid(), forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).GetTopLevelMediaItemIdsByLibraryAsync(Arg.Any<Guid>());
    }
}
