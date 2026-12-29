using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Tasks;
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
    private static readonly ExternalIdSet OldShow = ExternalIdSet.From(null, null, "111");

    private async Task RunNextAsync()
    {
        var sp = new ServiceCollection().AddSingleton(_metadata).AddSingleton(_overlays).AddSingleton(_notifier).AddSingleton(_dedupe).AddSingleton(_media).BuildServiceProvider();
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
    public async Task A_fix_match_forgets_the_old_show_in_the_task_and_then_refreshes_the_show_by_force()
    {
        var show = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, matchedBefore: OldShow);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _metadata.ForgetOldMatchAsync(show, OldShow, Arg.Any<CancellationToken>());
            _metadata.RefreshTitleAsync(show, true, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForMediaAsync(show, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_fix_match_whose_new_show_cannot_be_looked_up_fails_before_the_refresh()
    {
        var show = Guid.NewGuid();
        _metadata.ForgetOldMatchAsync(show, OldShow, Arg.Any<CancellationToken>()).Returns(Task.FromException<bool>(new InvalidOperationException("not found")));
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, matchedBefore: OldShow, mergeWith: Guid.NewGuid());

        var run = RunNextAsync;

        await run.Should().ThrowAsync<InvalidOperationException>();
        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _dedupe.DidNotReceive().MergeDuplicateTvShowsAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_fix_match_onto_a_show_already_in_the_library_forgets_the_old_show_then_merges_then_refreshes_the_survivor(bool survives)
    {
        var show = Guid.NewGuid();
        var existing = Guid.NewGuid();
        var library = Guid.NewGuid();
        var survivor = survives ? show : existing;
        _media.MediaItemExistsAsync(show).Returns(survives);
        _overlays.GenerateOverlaysForShowSeasonsAsync(survivor, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, matchedBefore: OldShow, mergeWith: existing);

        await RunNextAsync();

        Received.InOrder(() =>
        {
            _metadata.ForgetOldMatchAsync(show, OldShow, Arg.Any<CancellationToken>());
            _dedupe.MergeDuplicateTvShowsAsync(library, Arg.Any<CancellationToken>());
            _metadata.RefreshTitleAsync(survivor, true, Arg.Any<CancellationToken>());
            _overlays.GenerateOverlaysForMediaAsync(survivor, Arg.Any<CancellationToken>());
            _dedupe.MergeDuplicateTvShowsAsync(library, Arg.Any<CancellationToken>());
        });
        await _metadata.DidNotReceive().ForgetOldMatchAsync(existing, Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_draws_the_shows_seasons_and_episodes_after_the_show_and_tells_clients_about_them()
    {
        var show = Guid.NewGuid();
        var season = Guid.NewGuid();
        var library = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([season]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, matchedBefore: OldShow);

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
        _queue.QueueRefreshMatchedMediaItem(movie, Guid.NewGuid(), isTvShow: false);

        await RunNextAsync();

        await _metadata.DidNotReceive().ForgetOldMatchAsync(Arg.Any<Guid>(), Arg.Any<ExternalIdSet>(), Arg.Any<CancellationToken>());
        await _metadata.Received(1).RefreshTitleAsync(movie, true, Arg.Any<CancellationToken>());
        await _overlays.Received(1).GenerateOverlaysForMediaAsync(movie, Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForShowSeasonsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForShowEpisodesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
