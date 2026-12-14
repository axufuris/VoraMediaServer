using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class OnlineMarkerManagerTests
{
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();
    private readonly FakeProvider _provider = new();
    private readonly Guid _id = Guid.NewGuid();

    private OnlineMarkerManager Manager(params IMarkerProvider[] providers) => new(
        providers.Length == 0 ? new IMarkerProvider[] { _provider } : providers,
        _media,
        _settings,
        Substitute.For<IClientNotifier>(),
        _queue,
        new NullTaskProgressReporter(),
        NullLogger<OnlineMarkerManager>.Instance);

    private OnlineMarkerTargetDto Target(MarkerSource source = MarkerSource.OnlinePreferred) => new()
    {
        MediaItemId = _id,
        IsMovie = true,
        TmdbId = "329865",
        Duration = TimeSpan.FromMinutes(116),
        MarkerSource = source,
        LibraryType = LibraryType.Movie,
    };

    [Fact]
    public async Task Found_markers_are_saved_as_online_beside_detected_ones_without_marking_the_title_analyzed()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>
        {
            new() { Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(105), End = TimeSpan.FromMinutes(116), Origin = MarkerOrigin.Detected },
        });
        _provider.Answer = MarkerLookupResult.Found(new[] { new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(75) } });

        var outcome = await Manager().LookUpAsync(_id, force: false, TestContext.Current.CancellationToken);

        outcome.Should().Be(OnlineMarkerOutcome.Found);
        _provider.Queries.Single().TmdbId.Should().Be("329865");
        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Count() == 2
            && ms.Any(m => m.Type == MarkerType.Intro && m.Origin == MarkerOrigin.Online && m.End == TimeSpan.FromSeconds(75))
            && ms.Any(m => m.Type == MarkerType.Credits && m.Origin == MarkerOrigin.Detected)), markAnalyzed: false);
        await _media.Received(1).SetOnlineMarkersCheckedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Nothing_found_stamps_the_title_so_it_is_not_asked_again_until_its_refresh()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = MarkerLookupResult.NotFound();

        (await Manager().LookUpAsync(_id, force: false, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.NotFound);

        await _media.DidNotReceiveWithAnyArgs().ReplaceMarkersAsync(default, default!, default);
        await _media.Received(1).SetOnlineMarkersCheckedAtAsync(_id, Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_provider_that_cannot_answer_leaves_the_title_to_be_asked_again()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = MarkerLookupResult.Unavailable();

        (await Manager().LookUpAsync(_id, force: false, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Unavailable);

        await _media.DidNotReceiveWithAnyArgs().SetOnlineMarkersCheckedAtAsync(default, default);
    }

    [Theory]
    [InlineData(MarkerSource.ServerDetection)]
    [InlineData(MarkerSource.Off)]
    public async Task A_library_that_does_not_look_online_is_never_asked_about(MarkerSource source)
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target(source));

        (await Manager().LookUpAsync(_id, force: true, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _provider.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task Locked_markers_and_a_switched_off_provider_are_left_alone()
    {
        var locked = Target();
        locked.LockedFields = ["Markers"];
        _media.GetOnlineMarkerTargetAsync(_id).Returns(locked);
        (await Manager().LookUpAsync(_id, force: true, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _settings.GetPluginSettingAsync(FakeProvider.ProviderId, "is_enabled").Returns("false");
        (await Manager().LookUpAsync(_id, force: true, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);

        _provider.Queries.Should().BeEmpty();
    }

    [Fact]
    public async Task An_already_checked_title_is_only_asked_again_when_forced()
    {
        var checkedTarget = Target();
        checkedTarget.OnlineMarkersCheckedAt = DateTime.UtcNow.AddDays(-1);
        _media.GetOnlineMarkerTargetAsync(_id).Returns(checkedTarget);
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());
        _provider.Answer = MarkerLookupResult.NotFound();

        (await Manager().LookUpAsync(_id, force: false, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.Skipped);
        (await Manager().LookUpAsync(_id, force: true, TestContext.Current.CancellationToken)).Should().Be(OnlineMarkerOutcome.NotFound);
    }

    [Fact]
    public async Task The_lower_priority_number_wins_a_kind_both_providers_answer()
    {
        var first = new FakeProvider("first") { Answer = MarkerLookupResult.Found(new[] { new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(30) } }) };
        var second = new FakeProvider("second") { Answer = MarkerLookupResult.Found(new[] { new OnlineSegment { Type = OnlineSegmentType.Intro, End = TimeSpan.FromSeconds(90) }, new OnlineSegment { Type = OnlineSegmentType.Credits, Start = TimeSpan.FromMinutes(110) } }) };
        _settings.GetPluginSettingAsync("first", "priority").Returns("200");
        _settings.GetPluginSettingAsync("second", "priority").Returns("10");
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target());
        _media.GetMarkersAsync(_id).Returns(new List<MediaItemMarker>());

        await Manager(first, second).LookUpAsync(_id, force: false, TestContext.Current.CancellationToken);

        await _media.Received(1).ReplaceMarkersAsync(_id, Arg.Is<IEnumerable<MediaItemMarker>>(ms =>
            ms.Single(m => m.Type == MarkerType.Intro).End == TimeSpan.FromSeconds(90)
            && ms.Single(m => m.Type == MarkerType.Credits).End == TimeSpan.FromMinutes(116)), markAnalyzed: false);
    }

    [Fact]
    public async Task Sharing_sends_hand_edited_markers_and_marks_them_sent()
    {
        var markerId = Guid.NewGuid();
        _provider.Sharing = MarkerSharing.HandEdited;
        _media.GetMarkersToShareAsync(false, Arg.Any<int>()).Returns(
            new List<MarkerShareCandidateDto> { new() { MarkerId = markerId, MediaItemId = _id, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(80), Origin = MarkerOrigin.Manual, TmdbId = "329865" } },
            new List<MarkerShareCandidateDto>());

        var shared = await Manager().ShareAsync(TestContext.Current.CancellationToken);

        shared.Should().Be(1);
        _provider.Shared.Single().Segment.Should().BeEquivalentTo(new OnlineSegment { Type = OnlineSegmentType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(80) });
        await _media.Received(1).MarkMarkersSharedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == markerId), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Sharing_stops_without_marking_anything_when_the_provider_cannot_take_it()
    {
        _provider.Sharing = MarkerSharing.HandEditedAndDetected;
        _provider.ShareStatus = MarkerShareStatus.Unavailable;
        _media.GetMarkersToShareAsync(true, Arg.Any<int>()).Returns(
            new List<MarkerShareCandidateDto> { new() { MarkerId = Guid.NewGuid(), Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(100), End = TimeSpan.FromMinutes(110), Origin = MarkerOrigin.Detected, TmdbId = "1" } });

        (await Manager().ShareAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        await _media.DidNotReceiveWithAnyArgs().MarkMarkersSharedAsync(default!, default);
    }

    [Fact]
    public async Task Nothing_is_shared_while_sharing_is_off()
    {
        _provider.Sharing = MarkerSharing.Off;

        (await Manager().ShareAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        await _media.DidNotReceiveWithAnyArgs().GetMarkersToShareAsync(default, default);
    }

    [Theory]
    [InlineData(MarkerSource.ServerDetection, false, false, true)]
    [InlineData(MarkerSource.ServerDetection, true, false, false)]
    [InlineData(MarkerSource.OnlineOnly, true, false, true)]
    [InlineData(MarkerSource.OnlineOnly, false, true, false)]
    [InlineData(MarkerSource.OnlinePreferred, true, false, true)]
    [InlineData(MarkerSource.OnlinePreferred, true, true, false)]
    [InlineData(MarkerSource.Off, false, false, false)]
    public async Task Playback_queues_a_search_only_for_markers_still_missing(MarkerSource source, bool analyzed, bool checkedOnline, bool queued)
    {
        var target = Target(source);
        target.FindMarkersOnPlayback = true;
        target.MarkersAnalyzedAt = analyzed ? DateTime.UtcNow : null;
        target.OnlineMarkersCheckedAt = checkedOnline ? DateTime.UtcNow : null;
        _media.GetOnlineMarkerTargetAsync(_id).Returns(target);

        await Manager().FindOnPlaybackIfNeededAsync(_id);

        if (queued) _queue.Received(1).QueueFindMarkersOnPlayback(_id, null);
        else _queue.DidNotReceiveWithAnyArgs().QueueFindMarkersOnPlayback(default, default);
    }

    [Fact]
    public async Task Playback_queues_nothing_while_the_library_setting_is_off()
    {
        _media.GetOnlineMarkerTargetAsync(_id).Returns(Target(MarkerSource.ServerDetection));

        await Manager().FindOnPlaybackIfNeededAsync(_id);

        _queue.DidNotReceiveWithAnyArgs().QueueFindMarkersOnPlayback(default, default);
    }

    private sealed class FakeProvider(string id = FakeProvider.ProviderId) : IMarkerProvider
    {
        public const string ProviderId = "fake_markers";

        public MarkerLookupResult Answer { get; set; } = MarkerLookupResult.NotFound();
        public MarkerSharing Sharing { get; set; } = MarkerSharing.Off;
        public MarkerShareStatus ShareStatus { get; set; } = MarkerShareStatus.Shared;
        public List<MarkerLookupQuery> Queries { get; } = new();
        public List<MarkerShareRequest> Shared { get; } = new();

        public string Id => id;
        public string Name => id;
        public string Version => "1";
        public string Description => "";
        public bool IsSystemPlugin => true;
        public string Type => "Markers";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(Answer);
        }

        public Task<MarkerSharing> GetSharingAsync(CancellationToken cancellationToken = default) => Task.FromResult(Sharing);

        public Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default)
        {
            Shared.Add(request);
            return Task.FromResult(ShareStatus);
        }
    }
}
