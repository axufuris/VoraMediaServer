using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Analysis.Results;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class MediaAnalyzerOnlineSourceTests
{
    private const string File = "/media/movies/Arrival.mkv";

    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly IMarkerAssembler _assembler = Substitute.For<IMarkerAssembler>();
    private readonly IOnlineMarkerManager _online = Substitute.For<IOnlineMarkerManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly MediaAnalyzerManager _manager;
    private readonly Guid _id = Guid.NewGuid();

    public MediaAnalyzerOnlineSourceTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.OnAdditionAndSchedule });

        _manager = new MediaAnalyzerManager(
            _media,
            Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(),
            _analyzer,
            _assembler,
            new AudioIntroDetector(new AudioFingerprintComparer()),
            _settings,
            Substitute.For<IHardwareCapabilityService>(),
            Substitute.For<Vora.Application.Streaming.ISubtitleExtractionService>(),
            Substitute.For<Vora.Application.Subtitles.IExternalSubtitleScanner>(),
            Substitute.For<ITaskQueueManager>(),
            _online,
            Substitute.For<IClientNotifier>(),
            new Vora.Plugins.Interfaces.NullTaskProgressReporter(),
            Substitute.For<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions()),
            NullLogger<MediaAnalyzerManager>.Instance);

        _media.GetProjectedAsync(_id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Movie");
        _media.GetSilenceDetectionInputsAsync(_id).Returns(new SilenceDetectionInputsDto { FilePaths = [File], Duration = TimeSpan.FromMinutes(116) });
        _analyzer.ReadChaptersAsync(File, Arg.Any<CancellationToken>()).Returns(new List<MediaChapter>());
        _analyzer.AnalyzeSilenceDetectionsAsync(File, Arg.Any<SilenceDetectionParameters>(), Arg.Any<CancellationToken>()).Returns(new MediaAnalysisResult());
        _assembler.Assemble(Arg.Any<MarkerAssemblerInput>()).Returns(new List<DetectedMarker>
        {
            new() { Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(40) },
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(108), End = TimeSpan.FromMinutes(116) },
        });
    }

    private void Gate(MarkerSource source) =>
        _media.GetMarkerDetectionGateAsync(_id).Returns(new MarkerDetectionGateDto
        {
            EnableIntroDetection = true,
            EnableCreditsDetection = true,
            LibraryType = LibraryType.Movie,
            MarkerSource = source,
        });

    private void Stored(params MediaItemMarker[] markers) => _media.GetMarkersAsync(_id).Returns(markers.ToList());

    private static MediaItemMarker Online(MarkerType type, double start, double end) =>
        new() { Type = type, Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(end), Origin = MarkerOrigin.Online };

    private static MediaItemMarker HandEdited(MarkerType type, double start, double end) =>
        new() { Type = type, Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(end), Origin = MarkerOrigin.Manual };

    [Fact]
    public async Task Online_intro_and_credits_mean_no_decode_at_all()
    {
        Gate(MarkerSource.OnlinePreferred);
        Stored(Online(MarkerType.Intro, 0, 75), Online(MarkerType.Credits, 6500, 6960));

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _online.Received(1).LookUpAsync(_id, null, Arg.Any<CancellationToken>());
        await _analyzer.DidNotReceiveWithAnyArgs().AnalyzeSilenceDetectionsAsync(default!, default!, TestContext.Current.CancellationToken);
        await _media.Received(1).SetMarkersAnalyzedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Detection_fills_in_credits_and_keeps_the_online_intro()
    {
        Gate(MarkerSource.OnlinePreferred);
        Stored(Online(MarkerType.Intro, 0, 75));

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => !i.DetectIntro && i.DetectCredits));
        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync(File, Arg.Is<SilenceDetectionParameters>(p => p.SkipHeadWindow && !p.SkipTailWindow), Arg.Any<CancellationToken>());
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Single(m => m.Type == MarkerType.Intro).Origin == MarkerOrigin.Online
            && ms.Single(m => m.Type == MarkerType.Intro).End == TimeSpan.FromSeconds(75)
            && ms.Single(m => m.Type == MarkerType.Credits).Origin == MarkerOrigin.Detected));
    }

    [Fact]
    public async Task Online_credits_mean_only_the_opening_is_decoded()
    {
        Gate(MarkerSource.OnlinePreferred);
        Stored(Online(MarkerType.Credits, 6500, 6960));

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => i.DetectIntro && !i.DetectCredits));
        await _analyzer.Received(1).AnalyzeSilenceDetectionsAsync(File, Arg.Is<SilenceDetectionParameters>(p => !p.SkipHeadWindow && p.SkipTailWindow), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_online_intro_saved_while_the_file_was_decoding_is_kept()
    {
        Gate(MarkerSource.OnlinePreferred);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>(), new List<MediaItemMarker> { Online(MarkerType.Intro, 0, 75) });

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Single(m => m.Type == MarkerType.Intro).Origin == MarkerOrigin.Online
            && ms.Single(m => m.Type == MarkerType.Credits).Origin == MarkerOrigin.Detected));
    }

    [Fact]
    public async Task A_new_title_is_still_looked_up_online_when_detection_waits_for_the_schedule()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RunDetections = DetectionTrigger.OnSchedule });
        var libraryId = Guid.NewGuid();

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, isAdditionTrigger: true, cancellationToken: TestContext.Current.CancellationToken);
        await _manager.TriggerLibrarySilenceDetectionAsync(libraryId, "Movies", isAdditionTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _online.Received(1).LookUpAsync(_id, null, Arg.Any<CancellationToken>());
        await _online.Received(1).QueueSyncIfOnlineAsync(libraryId, "Movies");
        await _media.DidNotReceiveWithAnyArgs().GetMarkerDetectionGateAsync(default);
        await _analyzer.DidNotReceiveWithAnyArgs().AnalyzeSilenceDetectionsAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Online_only_never_decodes()
    {
        Gate(MarkerSource.OnlineOnly);
        Stored();

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _online.Received(1).LookUpAsync(_id, Arg.Is<DateTime?>(d => d != null && d.Value > DateTime.UtcNow.AddMinutes(-1)), Arg.Any<CancellationToken>());
        await _analyzer.DidNotReceiveWithAnyArgs().ReadChaptersAsync(default!, TestContext.Current.CancellationToken);
        await _analyzer.DidNotReceiveWithAnyArgs().AnalyzeSilenceDetectionsAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Server_detection_never_asks_online_and_replaces_detected_and_online_markers()
    {
        Gate(MarkerSource.ServerDetection);
        Stored(Online(MarkerType.Intro, 0, 75), new MediaItemMarker { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(100), End = TimeSpan.FromMinutes(116) });

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _online.DidNotReceiveWithAnyArgs().LookUpAsync(default, default, TestContext.Current.CancellationToken);
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms => ms.All(m => m.Origin == MarkerOrigin.Detected) && ms.Count() == 2));
    }

    [Theory]
    [InlineData(MarkerSource.ServerDetection)]
    [InlineData(MarkerSource.OnlinePreferred)]
    public async Task A_hand_edited_intro_survives_a_forced_analyze_and_is_not_detected_again(MarkerSource source)
    {
        Gate(source);
        Stored(HandEdited(MarkerType.Intro, 4, 62));

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => !i.DetectIntro && i.DetectCredits));
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Single(m => m.Type == MarkerType.Intro).Origin == MarkerOrigin.Manual
            && ms.Single(m => m.Type == MarkerType.Intro).End == TimeSpan.FromSeconds(62)
            && ms.Single(m => m.Type == MarkerType.Credits).Origin == MarkerOrigin.Detected));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_episode_whose_online_intro_a_fix_match_dropped_is_detected_again_on_the_nightly_run(bool fixMatchDroppedOnlineMarkers)
    {
        _media.GetProjectedAsync(_id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns(nameof(Episode));
        _media.GetMarkerDetectionGateAsync(_id).Returns(new MarkerDetectionGateDto
        {
            EnableIntroDetection = true,
            EnableCreditsDetection = true,
            LibraryType = LibraryType.TvShow,
            MarkerSource = MarkerSource.OnlinePreferred,
            MarkersAnalyzedAt = fixMatchDroppedOnlineMarkers ? null : new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
        });
        Stored(new MediaItemMarker { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(108), End = TimeSpan.FromMinutes(116), Origin = MarkerOrigin.Detected });

        await _manager.TriggerMediaItemSilenceDetectionAsync(_id, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        if (fixMatchDroppedOnlineMarkers)
        {
            _assembler.Received(1).Assemble(Arg.Is<MarkerAssemblerInput>(i => i.DetectIntro));
            await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
                ms.Single(m => m.Type == MarkerType.Intro).Origin == MarkerOrigin.Detected));
        }
        else
        {
            await _media.DidNotReceiveWithAnyArgs().ReplaceMarkersAsync(default, default!);
        }
    }

    [Fact]
    public async Task An_online_only_season_is_looked_up_and_stamped_analyzed_so_the_nightly_run_leaves_it()
    {
        var seasonId = Guid.NewGuid();
        var episodes = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };
        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns(nameof(Season));
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(episodes);
        _media.GetProjectedAsync(episodes[0], Arg.Any<Expression<Func<MediaItem, MarkerSource?>>>()).Returns(MarkerSource.OnlineOnly);
        _media.GetSeasonEpisodesToLookUpOnlineAsync(seasonId, null).Returns(episodes);

        await _manager.TriggerMediaItemSilenceDetectionAsync(seasonId, forceOverride: false, isScheduleTrigger: true, cancellationToken: TestContext.Current.CancellationToken);

        await _online.Received(1).LookUpAsync(episodes[0], null, Arg.Any<CancellationToken>());
        await _online.Received(1).LookUpAsync(episodes[1], null, Arg.Any<CancellationToken>());
        await _media.Received(1).SetSeasonMarkersAnalyzedAtAsync(seasonId, Arg.Any<DateTime>());
        await _media.DidNotReceiveWithAnyArgs().GetSeasonFingerprintInputsAsync(default);
        await _media.DidNotReceiveWithAnyArgs().GetMarkerDetectionGateAsync(default);
    }
}
