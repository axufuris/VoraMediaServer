using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Media.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public sealed class SeriesPosterRedrawTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-series-redraw-").FullName;
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private MediaManager Manager() => new(
        _media,
        Substitute.For<IClientNotifier>(),
        _queue,
        Substitute.For<IOnlineMarkerManager>(),
        Substitute.For<ISystemSettingsRepository>(),
        Array.Empty<ILocalMediaScannerProvider>(),
        Options.Create(new StoragePathsOptions { CustomArtwork = _root }),
        Substitute.For<IVideoThumbnailStorageService>(),
        Substitute.For<IArtworkThumbnailService>(),
        Substitute.For<ISubtitlePreExtractionManager>(),
        NullLogger<MediaManager>.Instance);

    private T Stored<T>(T item) where T : MediaItem
    {
        _media.GetForBasicUpdateAsync(item.Id).Returns(item);
        return item;
    }

    [Fact]
    public async Task Deleting_an_episode_queues_the_redraw_of_its_season_and_show_posters_after_it_is_gone()
    {
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid() });

        await Manager().DeleteMediaAsync(episode.Id);

        Received.InOrder(() =>
        {
            _media.DeleteMediaItemAsync(episode.Id);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(episode.SeasonId);
        });
    }

    [Fact]
    public async Task Deleting_a_season_queues_the_redraw_of_its_show_poster()
    {
        var season = Stored(new Season { Title = "Season 1", TvShowId = Guid.NewGuid() });

        await Manager().DeleteMediaAsync(season.Id);

        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(season.TvShowId);
    }

    [Fact]
    public async Task Purging_an_episode_that_was_already_in_the_trash_redraws_nothing()
    {
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid(), MissingSince = DateTime.UtcNow.AddDays(-40) });

        await Manager().DeleteMediaAsync(episode.Id);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task Deleting_a_movie_redraws_no_series_poster()
    {
        var movie = Stored(new Movie { Title = "Heat" });

        await Manager().DeleteMediaAsync(movie.Id);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task Restoring_an_episode_from_the_trash_queues_the_redraw_of_its_season_and_show_posters()
    {
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid(), MissingSince = DateTime.UtcNow });

        await Manager().RestoreFromTrashAsync(episode.Id);

        Received.InOrder(() =>
        {
            _media.RestoreMissingMediaAsync(episode.Id);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(episode.SeasonId);
        });
    }

    [Fact]
    public async Task Merging_duplicate_shows_queues_the_redraw_of_the_show_that_is_kept()
    {
        var keeper = Guid.NewGuid();
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.MergeDuplicateTvShowsAsync(null).Returns(new TvShowMergeResultVM { KeeperShowIds = [keeper] });

        await new MediaDedupeManager(dedupe, _media, _queue, NullLogger<MediaDedupeManager>.Instance)
            .MergeDuplicateTvShowsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _media.RefreshShowStateAsync(keeper);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(keeper);
        });
    }

    [Fact]
    public async Task Deleting_a_duplicate_copy_that_changes_its_season_queues_the_redraw()
    {
        var seasonId = Guid.NewGuid();
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/media/tv/Show/S01E01.1080p.mkv", MediaItemId = Guid.NewGuid() };
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.GetMediaPartByIdAsync(part.Id).Returns(part);
        dedupe.DeleteMediaPartAsync(part).Returns(seasonId);

        await new MediaDedupeManager(dedupe, _media, _queue, NullLogger<MediaDedupeManager>.Instance).DeleteDuplicatePartAsync(part.Id, deletePhysicalFile: false);

        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(seasonId);
    }

    [Fact]
    public async Task Deleting_a_duplicate_copy_that_changes_no_series_poster_queues_nothing()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/media/movies/Heat.mkv", MediaItemId = Guid.NewGuid() };
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.GetMediaPartByIdAsync(part.Id).Returns(part);
        dedupe.DeleteMediaPartAsync(part).Returns((Guid?)null);

        await new MediaDedupeManager(dedupe, _media, _queue, NullLogger<MediaDedupeManager>.Instance).DeleteDuplicatePartAsync(part.Id, deletePhysicalFile: false);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }
}
