using System.Linq.Expressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class OnlineMarkerManagerTests
{
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly FakeProvider _provider = new();
    private readonly Guid _id = Guid.NewGuid();

    public OnlineMarkerManagerTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting());
    }

    private OnlineMarkerManager Manager(params IMarkerProvider[] providers) => new(
        providers.Length == 0 ? new IMarkerProvider[] { _provider } : providers,
        _media,
        _libraries,
        _settings,
        Substitute.For<IClientNotifier>(),
        _queue,
        new NullTaskProgressReporter(),
        _cache,
        NullLogger<OnlineMarkerManager>.Instance);

    private OnlineMarkerTargetDto Target(MarkerSource source = MarkerSource.OnlinePreferred) => new()
    {
        MediaItemId = _id,
        IsMovie = true,
        ExternalIds = new RemoteExternalIdsDto { TmdbId = "329865" },
        Duration = TimeSpan.FromMinutes(116),
        FilePath = "/media/Movies/Arrival (2016)/Arrival (2016).mkv",
        MarkerSource = source,
        EnableIntroDetection = true,
        EnableCreditsDetection = true,
        LibraryType = LibraryType.Movie,
    };

    private static MarkerLookupResult Answer(params OnlineSegment[] segments) => MarkerLookupResult.Found(segments);

    private void Libraries(params LibraryMarkerSettingsDto[] rows) =>
        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryMarkerSettingsDto>>>()).Returns(rows);

    [Fact]
    public async Task Found_markers_are_saved_as_online_beside_detected_ones_without_marking_the_title_analyzed()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>
        {
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(105), End = TimeSpan.FromMinutes(116), Origin = MarkerOrigin.Detected },
        });
        _provider.Answer = Answer(new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(75) });

        var outcome = await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken);

        outcome.Should().Be(OnlineMarkerOutcome.Found);
        _provider.Queries.Single().Should().BeEquivalentTo(new
        {
            ExternalIds = new { TmdbId = "329865" },
            FilePath = "/media/Movies/Arrival (2016)/Arrival (2016).mkv",
            Duration = TimeSpan.FromMinutes(116),
        });
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Any(m => m.Type == MarkerType.Intro && m.Origin == MarkerOrigin.Online && m.End == TimeSpan.FromSeconds(75))
            && ms.Any(m => m.Type == MarkerType.Credits && m.Origin == MarkerOrigin.Detected)), markAnalyzed: false);
        await _media.Received(1).SetOnlineMarkersCheckedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task An_episode_tells_the_provider_its_own_ids_and_the_library_numbering()
    {
        var episode = Target();
        episode.IsMovie = false;
        episode.IsEpisode = true;
        episode.LibraryType = LibraryType.TvShow;
        episode.ExternalIds = new RemoteExternalIdsDto { TmdbId = "1399", TvdbId = "121361" };
        episode.EpisodeIds = new RemoteExternalIdsDto { TvdbId = "3254641" };
        episode.SeasonNumber = 1;
        episode.EpisodeNumber = 2;
        episode.EpisodeOrder = EpisodeOrdering.Tmdb;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(episode);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());

        await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken);

        _provider.Queries.Single().Should().BeEquivalentTo(new
        {
            IsEpisode = true,
            EpisodeIds = new { TvdbId = "3254641" },
            Season = 1,
            Episode = 2,
            Numbering = EpisodeNumbering.Tmdb,
        });
    }

    [Fact]
    public async Task A_file_holding_two_episodes_asks_for_the_first_without_its_length_and_keeps_only_what_starts_it()
    {
        var episode = Target();
        episode.IsMovie = false;
        episode.IsEpisode = true;
        episode.LibraryType = LibraryType.TvShow;
        episode.ExternalIds = new RemoteExternalIdsDto { TvdbId = "77847" };
        episode.SeasonNumber = 3;
        episode.EpisodeNumber = 32;
        episode.EndEpisodeNumber = 33;
        episode.Duration = TimeSpan.FromMinutes(51);
        _media.GetOnlineMarkerTargetAsync(_id).Returns(episode);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>
        {
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(50), End = TimeSpan.FromMinutes(51), Origin = MarkerOrigin.Detected },
        });
        _provider.Answer = Answer(
            new OnlineSegment { Type = OnlineSegmentType.Recap, End = TimeSpan.FromSeconds(20) },
            new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.FromSeconds(20), End = TimeSpan.FromSeconds(55) },
            new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(25) },
            new OnlineSegment { Type = OnlineSegmentType.Preview, Start = TimeSpan.FromMinutes(25.5) });

        await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken);

        var query = _provider.Queries.Single();
        query.Episode.Should().Be(32);
        query.Duration.Should().BeNull();
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 3
            && ms.Any(m => m.Type == MarkerType.Recap && m.Origin == MarkerOrigin.Online)
            && ms.Any(m => m.Type == MarkerType.Intro && m.Origin == MarkerOrigin.Online)
            && ms.Any(m => m.Type == MarkerType.Credits && m.Origin == MarkerOrigin.Detected && m.Start == TimeSpan.FromMinutes(50))), markAnalyzed: false);
    }

    [Fact]
    public async Task Only_the_kinds_the_library_switches_on_are_kept()
    {
        var target = Target();
        target.EnableIntroDetection = false;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = Answer(
            new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(75) },
            new OnlineSegment { Type = OnlineSegmentType.Recap, End = TimeSpan.FromSeconds(30) },
            new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(110) });

        await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Single().Type == MarkerType.Credits), markAnalyzed: false);
    }

    [Fact]
    public async Task Nothing_found_stamps_the_title_so_it_is_not_asked_again_until_its_refresh()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = MarkerLookupResult.NotFound();

        (await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.NotFound);

        await _media.DidNotReceiveWithAnyArgs().ReplaceMarkersAsync(default, default!, default);
        await _media.Received(1).SetOnlineMarkersCheckedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_refresh_that_finds_nothing_keeps_the_online_markers_found_before()
    {
        var target = Target();
        target.OnlineMarkersCheckedAt = DateTime.UtcNow.AddDays(-31);
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>
        {
            new() { Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(75), Origin = MarkerOrigin.Online },
        });
        _provider.Answer = MarkerLookupResult.NotFound();

        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.NotFound);

        await _media.DidNotReceiveWithAnyArgs().ReplaceMarkersAsync(default, default!, default);
        await _media.Received(1).SetOnlineMarkersCheckedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_refresh_replaces_the_kinds_it_answers_and_keeps_the_online_markers_it_leaves_out()
    {
        var target = Target();
        target.OnlineMarkersCheckedAt = DateTime.UtcNow.AddDays(-31);
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>
        {
            new() { Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(75), Origin = MarkerOrigin.Online },
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(108), End = TimeSpan.FromMinutes(116), Origin = MarkerOrigin.Online },
        });
        _provider.Answer = Answer(new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(109) });

        await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Single(m => m.Type == MarkerType.Credits).Start == TimeSpan.FromMinutes(109)
            && ms.Single(m => m.Type == MarkerType.Intro).End == TimeSpan.FromSeconds(75)), markAnalyzed: false);
    }

    [Fact]
    public async Task A_title_whose_length_is_not_known_yet_is_not_asked_or_stamped()
    {
        var target = Target();
        target.Duration = null;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);

        (await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _provider.Queries.Should().BeEmpty();
        await _media.DidNotReceiveWithAnyArgs().SetOnlineMarkersCheckedAtAsync(default, default);
    }

    [Fact]
    public async Task A_provider_that_cannot_answer_leaves_the_title_to_be_asked_again()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _provider.Answer = MarkerLookupResult.Unavailable();

        (await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Unavailable);

        await _media.DidNotReceiveWithAnyArgs().SetOnlineMarkersCheckedAtAsync(default, default);
    }

    [Fact]
    public async Task A_server_detection_library_or_one_with_both_switches_off_is_never_asked_about()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target(MarkerSource.ServerDetection));
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        var switchedOff = Target();
        switchedOff.EnableIntroDetection = false;
        switchedOff.EnableCreditsDetection = false;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(switchedOff);
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _provider.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task Locked_markers_and_a_switched_off_provider_are_left_alone()
    {
        var locked = Target();
        locked.LockedFields = ["Markers"];
        _media.GetOnlineMarkerTargetAsync(_id).Returns(locked);
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _settings.GetPluginSettingAsync(FakeProvider.ProviderId, "is_enabled").Returns("false");
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _provider.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task An_asked_title_is_asked_again_only_when_it_was_asked_before_the_cutoff()
    {
        var checkedTarget = Target();
        checkedTarget.OnlineMarkersCheckedAt = DateTime.UtcNow.AddDays(-1);
        _media.GetOnlineMarkerTargetAsync(_id).Returns(checkedTarget);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = MarkerLookupResult.NotFound();

        (await Manager().LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow.AddDays(-2), TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);
        (await Manager().LookUpAsync(_id, askedBefore: DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.NotFound);
    }

    [Fact]
    public async Task The_first_provider_to_answer_a_kind_wins_it()
    {
        var first = new FakeProvider("a_markers") { Answer = Answer(new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(30) }) };
        var second = new FakeProvider("b_markers") { Answer = Answer(new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(90) }, new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(110) }) };
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());

        await Manager(second, first).LookUpAsync(_id, askedBefore: null, TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Single(m => m.Type == MarkerType.Intro).End == TimeSpan.FromSeconds(30)
            && ms.Single(m => m.Type == MarkerType.Credits).End == TimeSpan.FromMinutes(116)), markAnalyzed: false);
    }

    [Fact]
    public async Task The_sync_asks_again_after_the_server_refresh_days_and_stops_when_no_provider_answers()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { OnlineMarkersRefreshDays = 7 });
        var ids = new List<Guid> { _id, Guid.NewGuid() };
        _media.GetOnlineMarkerSyncTargetIdsAsync(null, Arg.Any<DateTime?>()).Returns(ids);
        _media.GetDisplayTitlesByIdsAsync(ids).Returns(new Dictionary<Guid, string>());
        _media.GetOnlineMarkerTargetAsync(Arg.Any<Guid>()).Returns(Target());
        _provider.Answer = MarkerLookupResult.Unavailable();
        _provider.Paused = true;

        await Manager().SyncAsync(null, TestContext.Current.CancellationToken);

        await _media.Received(1).GetOnlineMarkerSyncTargetIdsAsync(null, Arg.Is<DateTime?>(d => d != null && d.Value < DateTime.UtcNow.AddDays(-6.9) && d.Value > DateTime.UtcNow.AddDays(-7.1)));
        _provider.Queries.Should().HaveCount(1);
    }

    [Fact]
    public async Task The_sync_stops_after_twenty_titles_in_a_row_get_no_answer()
    {
        var ids = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToList();
        _media.GetOnlineMarkerSyncTargetIdsAsync(null, Arg.Any<DateTime?>()).Returns(ids);
        _media.GetDisplayTitlesByIdsAsync(ids).Returns(new Dictionary<Guid, string>());
        _media.GetOnlineMarkerTargetAsync(Arg.Any<Guid>()).Returns(Target());
        _provider.Answer = MarkerLookupResult.Unavailable();

        await Manager().SyncAsync(null, TestContext.Current.CancellationToken);

        _provider.Queries.Should().HaveCount(20);
    }

    [Fact]
    public async Task The_sync_skips_a_title_asked_since_its_list_was_made()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { OnlineMarkersRefreshDays = 30 });
        var ids = new List<Guid> { _id };
        _media.GetOnlineMarkerSyncTargetIdsAsync(null, Arg.Any<DateTime?>()).Returns(ids);
        _media.GetDisplayTitlesByIdsAsync(ids).Returns(new Dictionary<Guid, string>());
        var askedMeanwhile = Target();
        askedMeanwhile.OnlineMarkersCheckedAt = DateTime.UtcNow;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(askedMeanwhile);

        await Manager().SyncAsync(null, TestContext.Current.CancellationToken);

        _provider.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_library_scan_queues_a_sync_only_for_an_online_library_with_a_provider_on()
    {
        var online = Guid.NewGuid();
        var detecting = Guid.NewGuid();
        Libraries(
            new LibraryMarkerSettingsDto { Id = online, Type = LibraryType.TvShow, MarkerSource = MarkerSource.OnlineOnly, EnableIntroDetection = true },
            new LibraryMarkerSettingsDto { Id = detecting, Type = LibraryType.TvShow, MarkerSource = MarkerSource.ServerDetection, EnableIntroDetection = true });

        await Manager().QueueSyncIfOnlineAsync(detecting, "Kids");
        _queue.DidNotReceiveWithAnyArgs().QueueSyncOnlineMarkers(default, default);

        await Manager().QueueSyncIfOnlineAsync(online, "TV");
        _queue.Received(1).QueueSyncOnlineMarkers(online, "TV");

        _settings.GetPluginSettingAsync(FakeProvider.ProviderId, "is_enabled").Returns("false");
        await Manager().QueueSyncIfOnlineAsync(online, "TV");
        _queue.Received(1).QueueSyncOnlineMarkers(online, "TV");
    }

    [Fact]
    public async Task Sharing_sends_hand_edited_markers_and_marks_them_sent()
    {
        var markerId = Guid.NewGuid();
        var sharer = new SharingProvider();
        _media.GetMarkersToShareAsync(Arg.Any<int>()).Returns(
            new List<MarkerShareCandidateDto> { new() { MarkerId = markerId, MediaItemId = _id, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(80), Title = new MarkerTitleDto { ExternalIds = new RemoteExternalIdsDto { TmdbId = "329865" } } } },
            new List<MarkerShareCandidateDto>());

        var shared = await Manager(sharer).ShareAsync(TestContext.Current.CancellationToken);

        shared.Should().Be(1);
        sharer.Shared.Single().Segment.Should().BeEquivalentTo(new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(80) });
        sharer.Shared.Single().Media.ExternalIds.TmdbId.Should().Be("329865");
        await _media.Received(1).MarkMarkersSharedAsync(Arg.Is<IReadOnlyCollection<MarkerShareCandidateDto>>(ms => ms.Single().MarkerId == markerId), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_marker_saved_again_under_a_new_id_during_a_run_is_sent_once()
    {
        var sharer = new SharingProvider();
        MarkerShareCandidateDto Candidate() => new() { MarkerId = Guid.NewGuid(), MediaItemId = _id, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(80) };
        _media.GetMarkersToShareAsync(Arg.Any<int>()).Returns(new List<MarkerShareCandidateDto> { Candidate() }, new List<MarkerShareCandidateDto> { Candidate() }, new List<MarkerShareCandidateDto>());

        (await Manager(sharer).ShareAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        sharer.Shared.Should().HaveCount(1);
    }

    [Fact]
    public async Task Sharing_stops_without_marking_anything_when_the_provider_cannot_take_it()
    {
        var sharer = new SharingProvider { ShareStatus = MarkerShareStatus.Unavailable };
        _media.GetMarkersToShareAsync(Arg.Any<int>()).Returns(
            new List<MarkerShareCandidateDto> { new() { MarkerId = Guid.NewGuid(), Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(100), End = TimeSpan.FromMinutes(110) } });

        (await Manager(sharer).ShareAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        await _media.DidNotReceiveWithAnyArgs().MarkMarkersSharedAsync(default!, default);
    }

    [Fact]
    public async Task Nothing_is_shared_by_a_provider_that_cannot_share_or_has_sharing_off()
    {
        (await Manager().ShareAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await Manager(new SharingProvider { Sharing = false }).ShareAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        await _media.DidNotReceiveWithAnyArgs().GetMarkersToShareAsync(default);
    }

    [Fact]
    public async Task There_is_daily_work_only_with_an_online_library_or_sharing_on()
    {
        Libraries(new LibraryMarkerSettingsDto { Type = LibraryType.Movie, MarkerSource = MarkerSource.ServerDetection, EnableIntroDetection = true, EnableCreditsDetection = true });
        (await Manager().HasDailyWorkAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
        (await Manager(new SharingProvider()).HasDailyWorkAsync(TestContext.Current.CancellationToken)).Should().BeTrue();

        Libraries(new LibraryMarkerSettingsDto { Type = LibraryType.TvShow, MarkerSource = MarkerSource.OnlineOnly, EnableIntroDetection = true });
        (await Manager().HasDailyWorkAsync(TestContext.Current.CancellationToken)).Should().BeTrue();

        _settings.GetPluginSettingAsync(FakeProvider.ProviderId, "is_enabled").Returns("false");
        (await Manager().HasDailyWorkAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Theory]
    [InlineData(MarkerSource.OnlineOnly, false, true)]
    [InlineData(MarkerSource.OnlinePreferred, false, true)]
    [InlineData(MarkerSource.OnlinePreferred, true, false)]
    [InlineData(MarkerSource.ServerDetection, false, false)]
    public async Task Playback_queues_a_lookup_only_for_a_title_never_asked_about(MarkerSource source, bool checkedOnline, bool queued)
    {
        Libraries(new LibraryMarkerSettingsDto { Type = LibraryType.Movie, FindMarkersOnPlayback = true, MarkerSource = MarkerSource.OnlineOnly, EnableIntroDetection = true });
        var target = Target(source);
        target.FindMarkersOnPlayback = true;
        target.OnlineMarkersCheckedAt = checkedOnline ? DateTime.UtcNow : null;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);

        await Manager().FindOnPlaybackIfNeededAsync(_id);

        if (queued) _queue.Received(1).QueueFindMarkersOnPlayback(_id, null);
        else _queue.DidNotReceiveWithAnyArgs().QueueFindMarkersOnPlayback(default, default);
    }

    [Fact]
    public async Task Playback_reads_no_title_while_no_library_finds_markers_on_playback()
    {
        Libraries(new LibraryMarkerSettingsDto { Type = LibraryType.Movie, MarkerSource = MarkerSource.OnlineOnly, EnableIntroDetection = true });

        await Manager().FindOnPlaybackIfNeededAsync(_id);
        await Manager().FindOnPlaybackIfNeededAsync(_id);

        await _media.DidNotReceiveWithAnyArgs().GetOnlineMarkerTargetAsync(default);
        await _libraries.Received(1).GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryMarkerSettingsDto>>>());
        _queue.DidNotReceiveWithAnyArgs().QueueFindMarkersOnPlayback(default, default);
    }

    private class FakeProvider(string id = FakeProvider.ProviderId) : IMarkerProvider
    {
        public const string ProviderId = "fake_markers";

        public MarkerLookupResult Answer { get; set; } = MarkerLookupResult.NotFound();
        public bool Paused { get; set; }
        public List<MarkerLookupQuery> Queries { get; } = new();

        public string Id => id;
        public string Name => id;
        public string Version => "1";
        public string Description => "";
        public bool IsSystemPlugin => true;
        public string Type => "Markers";
        public bool IsPaused => Paused;
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(Answer);
        }
    }

    private sealed class SharingProvider() : FakeProvider("sharing_markers"), IMarkerSharing
    {
        public bool Sharing { get; set; } = true;
        public MarkerShareStatus ShareStatus { get; set; } = MarkerShareStatus.Shared;
        public List<MarkerShareRequest> Shared { get; } = new();

        public Task<bool> IsSharingAsync(CancellationToken cancellationToken = default) => Task.FromResult(Sharing);

        public Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default)
        {
            Shared.Add(request);
            return Task.FromResult(ShareStatus);
        }
    }
}
