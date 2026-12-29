using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Media.ViewModels;
using Vora.Application.Metadata;
using Vora.Application.Notifications;
using Vora.Application.Posters;
using Vora.Application.Tasks;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Tasks;

public class TitleRefreshTaskTests
{
    private readonly TaskQueueManager _queue = new(Substitute.For<IClientNotifier>(), Substitute.For<ITaskJournal>());
    private readonly IMetadataManager _metadata = Substitute.For<IMetadataManager>();
    private readonly IPosterOverlayManager _overlays = Substitute.For<IPosterOverlayManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IMediaDedupeManager _dedupe = Substitute.For<IMediaDedupeManager>();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IAdminNotificationManager _notices = Substitute.For<IAdminNotificationManager>();
    private static readonly ExternalIdSet NewShow = ExternalIdSet.From("1399", null, "121361");

    public TitleRefreshTaskTests()
    {
        Applies(MatchOutcome.Forgotten);
        _dedupe.MergeDuplicateTvShowsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(_ => new TvShowMergeResultVM());
        _media.MediaItemExistsAsync(Arg.Any<Guid>()).Returns(true);
    }

    private void Applies(MatchOutcome outcome) =>
        _metadata.ApplyMatchAsync(Arg.Any<Guid>(), Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>())
            .Returns(new MatchApplied(outcome, "Dark"));

    private void Merges(Guid dropped, Guid into) =>
        _dedupe.MergeDuplicateTvShowsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new TvShowMergeResultVM { MergedInto = { [dropped] = into } }, new TvShowMergeResultVM());

    private async Task RunNextAsync()
    {
        var sp = new ServiceCollection().AddSingleton(_metadata).AddSingleton(_overlays).AddSingleton(_notifier).AddSingleton(_dedupe).AddSingleton(_media).AddSingleton(_notices).BuildServiceProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await foreach (var task in _queue.DequeueAsync(cts.Token))
        {
            await task.WorkItem(CancellationToken.None, sp);
            return;
        }
    }

    [Fact]
    public async Task The_title_menus_refresh_takes_the_one_per_title_path_once()
    {
        var show = Guid.NewGuid();
        _queue.QueueRefreshMediaItemMetadata(show, "The Wire", forceOverride: true);

        await RunNextAsync();

        await _metadata.Received(1).RefreshTitleAsync(show, true, Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().TriggerMediaItemMetadataRefreshAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().TriggerMediaItemArtworkRefreshAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _overlays.Received(1).GenerateOverlaysForMediaAsync(show, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_applies_the_chosen_ids_in_the_task_and_then_refreshes_the_show_by_force()
    {
        var show = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, chosenIds: NewShow);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _metadata.ApplyMatchAsync(show, NewShow, Arg.Any<CancellationToken>());
            _metadata.RefreshTitleAsync(show, true, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForMediaAsync(show, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_fix_match_whose_title_is_gone_stops_before_the_merge_and_the_refresh()
    {
        var show = Guid.NewGuid();
        Applies(MatchOutcome.TitleGone);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, chosenIds: NewShow);

        await RunNextAsync();

        await _metadata.Received(1).ApplyMatchAsync(show, NewShow, Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForMediaAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _dedupe.DidNotReceive().MergeDuplicateTvShowsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_whose_new_title_cannot_be_looked_up_fails_the_task_tells_the_admins_and_redraws_the_page()
    {
        var show = Guid.NewGuid();
        Applies(MatchOutcome.LookupFailed);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, chosenIds: NewShow, mergeWith: Guid.NewGuid());

        var run = () => RunNextAsync();

        (await run.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("\"Dark\"");
        await _notices.Received(1).RaiseAsync(AdminNotificationSeverity.Warning, "Fix match of \"Dark\" failed",
            Arg.Is<string>(message => message.Contains("TMDB 1399") && message.Contains("TVDB 121361")), TaskQueueManager.FixMatchFailedContext(show));
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(show);
        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForMediaAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _dedupe.DidNotReceive().MergeDuplicateTvShowsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_that_cannot_be_saved_fails_the_task_tells_the_admins_and_redraws_the_page()
    {
        var show = Guid.NewGuid();
        _metadata.ApplyMatchAsync(Arg.Any<Guid>(), Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MatchApplied>(new InvalidOperationException("save failed")));
        _media.GetProjectedAsync(show, Arg.Any<System.Linq.Expressions.Expression<Func<Vora.Domain.Entities.Media.MediaItem, string>>>()).Returns("Dark");
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, chosenIds: NewShow);

        var run = () => RunNextAsync();

        (await run.Should().ThrowAsync<InvalidOperationException>()).WithMessage("save failed");
        await _notices.Received(1).RaiseAsync(AdminNotificationSeverity.Warning, "Fix match of \"Dark\" failed",
            Arg.Is<string>(message => message.Contains("could not be saved") && message.Contains("keeps its old match")), TaskQueueManager.FixMatchFailedContext(show));
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(show);
        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void The_failure_context_names_the_title_so_its_page_can_tell_the_notice_is_about_it()
    {
        var show = Guid.Parse("6f0d3c55-8a52-4d47-9a76-0c6b2c1f6a10");

        TaskQueueManager.FixMatchFailedContext(show).Should().Be("""{"fixMatchFailed":"6f0d3c55-8a52-4d47-9a76-0c6b2c1f6a10"}""");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_fix_match_onto_a_show_already_in_the_library_applies_the_ids_then_merges_then_refreshes_the_survivor(bool survives)
    {
        var show = Guid.NewGuid();
        var existing = Guid.NewGuid();
        var library = Guid.NewGuid();
        var survivor = survives ? show : existing;
        if (!survives) Merges(show, existing);
        _overlays.GenerateOverlaysForShowSeasonsAsync(survivor, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, chosenIds: NewShow, mergeWith: existing);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _metadata.ApplyMatchAsync(show, NewShow, Arg.Any<CancellationToken>());
            _dedupe.MergeDuplicateTvShowsAsync(library, Arg.Any<CancellationToken>());
            _metadata.RefreshTitleAsync(survivor, true, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForMediaAsync(survivor, Arg.Any<CancellationToken>());
            _dedupe.MergeDuplicateTvShowsAsync(library, Arg.Any<CancellationToken>());
        });
        await _metadata.DidNotReceive().ApplyMatchAsync(existing, Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_show_a_fix_match_refreshes_is_the_one_the_merge_kept_not_the_one_it_was_told_to_merge_with()
    {
        var show = Guid.NewGuid();
        var predicted = Guid.NewGuid();
        var keeper = Guid.NewGuid();
        var library = Guid.NewGuid();
        Merges(show, keeper);
        _media.MediaItemExistsAsync(show).Returns(false);
        _overlays.GenerateOverlaysForShowSeasonsAsync(keeper, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, chosenIds: NewShow, mergeWith: predicted);

        await RunNextAsync();

        await _metadata.Received(1).RefreshTitleAsync(keeper, true, Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().RefreshTitleAsync(predicted, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _overlays.Received(1).GenerateOverlaysForMediaAsync(keeper, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_run_again_after_its_merge_refreshes_the_show_that_holds_the_chosen_ids()
    {
        var show = Guid.NewGuid();
        var keeper = Guid.NewGuid();
        var library = Guid.NewGuid();
        Applies(MatchOutcome.TitleGone);
        _media.MediaItemExistsAsync(show).Returns(false);
        _media.FindOtherItemByExternalIdAsync(library, show, true, MediaMatchIds.Tmdb, "1399").Returns(new Vora.Application.Media.Dtos.MatchedItemIds(keeper, "1399", null, "121361"));
        _overlays.GenerateOverlaysForShowSeasonsAsync(keeper, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, chosenIds: NewShow, mergeWith: Guid.NewGuid());

        await RunNextAsync();

        await _metadata.Received(1).RefreshTitleAsync(keeper, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_whose_show_is_gone_with_no_show_holding_its_ids_refreshes_nothing()
    {
        var show = Guid.NewGuid();
        var predicted = Guid.NewGuid();
        Applies(MatchOutcome.TitleGone);
        _media.MediaItemExistsAsync(show).Returns(false);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, chosenIds: NewShow, mergeWith: predicted);

        await RunNextAsync();

        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_draws_the_shows_seasons_and_episodes_after_the_show_and_tells_clients_about_them()
    {
        var show = Guid.NewGuid();
        var season = Guid.NewGuid();
        var library = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([season]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, chosenIds: NewShow);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _overlays.GenerateOverlaysForMediaAsync(show, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForShowEpisodesAsync(show, Arg.Any<CancellationToken>());
            _notifier.NotifyMediaItemUpdatedAsync(show);
            _notifier.NotifyMediaItemUpdatedAsync(season);
            _dedupe.MergeDuplicateTvShowsAsync(library, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_fix_match_of_a_movie_draws_only_the_movie()
    {
        var movie = Guid.NewGuid();
        var chosen = ExternalIdSet.From(tmdbId: "329865");
        Applies(MatchOutcome.Kept);
        _queue.QueueRefreshMatchedMediaItem(movie, Guid.NewGuid(), isTvShow: false, chosenIds: chosen);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _metadata.ApplyMatchAsync(movie, chosen, Arg.Any<CancellationToken>());
            _metadata.RefreshTitleAsync(movie, true, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForMediaAsync(movie, Arg.Any<CancellationToken>());
            _notifier.NotifyMediaItemUpdatedAsync(movie);
        });
        await _overlays.DidNotReceive().GenerateOverlaysForShowSeasonsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForShowEpisodesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_matched_refresh_with_no_ids_to_apply_only_refreshes_as_before()
    {
        var movie = Guid.NewGuid();
        _queue.QueueRefreshMatchedMediaItem(movie, Guid.NewGuid(), isTvShow: false);

        await RunNextAsync();

        await _metadata.DidNotReceive().ApplyMatchAsync(Arg.Any<Guid>(), Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>());
        await _metadata.Received(1).RefreshTitleAsync(movie, true, Arg.Any<CancellationToken>());
    }
}
