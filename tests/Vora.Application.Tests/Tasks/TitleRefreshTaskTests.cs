using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Tasks;

namespace Vora.Application.Tests.Tasks;

public class TitleRefreshTaskTests
{
    private readonly TaskQueueManager _queue = new(Substitute.For<IClientNotifier>(), Substitute.For<ITaskJournal>());
    private readonly IMetadataManager _metadata = Substitute.For<IMetadataManager>();
    private readonly IPosterOverlayManager _overlays = Substitute.For<IPosterOverlayManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IMediaDedupeManager _dedupe = Substitute.For<IMediaDedupeManager>();

    private async Task RunNextAsync()
    {
        var sp = new ServiceCollection().AddSingleton(_metadata).AddSingleton(_overlays).AddSingleton(_notifier).AddSingleton(_dedupe).BuildServiceProvider();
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
    public async Task A_fix_match_refreshes_the_show_through_the_path_that_forgets_the_old_shows_season_artwork()
    {
        var show = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([]);
        _queue.QueueRefreshMatchedMediaItem(show, Guid.NewGuid(), isTvShow: true, forgetOldMatch: true);

        await RunNextAsync();

        await _metadata.Received(1).RefreshMatchedTitleAsync(show, true, Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().RefreshTitleAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _overlays.Received(1).GenerateOverlaysForMediaAsync(show, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_draws_the_shows_seasons_and_episodes_after_the_show_and_tells_clients_about_them()
    {
        var show = Guid.NewGuid();
        var season = Guid.NewGuid();
        var library = Guid.NewGuid();
        _overlays.GenerateOverlaysForShowSeasonsAsync(show, Arg.Any<CancellationToken>()).Returns([season]);
        _queue.QueueRefreshMatchedMediaItem(show, library, isTvShow: true, forgetOldMatch: true);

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
        _queue.QueueRefreshMatchedMediaItem(movie, Guid.NewGuid(), isTvShow: false, forgetOldMatch: false);

        await RunNextAsync();

        await _metadata.Received(1).RefreshMatchedTitleAsync(movie, false, Arg.Any<CancellationToken>());
        await _overlays.Received(1).GenerateOverlaysForMediaAsync(movie, Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForShowSeasonsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _overlays.DidNotReceive().GenerateOverlaysForShowEpisodesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
