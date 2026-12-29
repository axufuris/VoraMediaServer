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
    private readonly Vora.Application.Posters.ISeriesMultiAudioCanvases _canvases = Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>();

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
        _canvases,
        NullLogger<MediaManager>.Instance);

    private T Stored<T>(T item) where T : MediaItem
    {
        _media.GetForBasicUpdateAsync(item.Id).Returns(item);
        return item;
    }

    [Fact]
    public async Task Deleting_an_episode_that_changes_its_show_queues_the_shows_redraw_after_it_is_gone()
    {
        var showId = Guid.NewGuid();
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid() });
        _media.DeleteMediaItemAsync(episode.Id, _canvases).Returns(showId);

        await Manager().DeleteMediaAsync(episode.Id);

        Received.InOrder(() =>
        {
            _media.DeleteMediaItemAsync(episode.Id, _canvases);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(showId);
        });
    }

    [Fact]
    public async Task Deleting_a_title_that_changes_no_series_poster_queues_nothing()
    {
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid() });
        _media.DeleteMediaItemAsync(episode.Id, _canvases).Returns((Guid?)null);

        await Manager().DeleteMediaAsync(episode.Id);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task Restoring_an_episode_that_changes_its_show_queues_the_shows_redraw()
    {
        var showId = Guid.NewGuid();
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid(), MissingSince = DateTime.UtcNow });
        _media.RestoreMissingMediaAsync(episode.Id, _canvases).Returns(showId);

        await Manager().RestoreFromTrashAsync(episode.Id);

        Received.InOrder(() =>
        {
            _media.RestoreMissingMediaAsync(episode.Id, _canvases);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(showId);
        });
    }

    [Fact]
    public async Task Restoring_an_episode_that_changes_no_series_poster_queues_nothing()
    {
        var episode = Stored(new Episode { Title = "Pilot", SeasonId = Guid.NewGuid(), MissingSince = DateTime.UtcNow });
        _media.RestoreMissingMediaAsync(episode.Id, _canvases).Returns((Guid?)null);

        await Manager().RestoreFromTrashAsync(episode.Id);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task Merging_duplicate_shows_queues_the_redraw_of_the_show_that_is_kept()
    {
        var keeper = Guid.NewGuid();
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.MergeDuplicateTvShowsAsync(null).Returns(new TvShowMergeResultVM { KeeperShowIds = [keeper] });

        await new MediaDedupeManager(dedupe, _media, _queue, _canvases, NullLogger<MediaDedupeManager>.Instance)
            .MergeDuplicateTvShowsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _media.RefreshShowStateAsync(keeper);
            _queue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(keeper);
        });
    }

    [Fact]
    public async Task Deleting_a_duplicate_copy_that_changes_its_show_queues_the_shows_redraw()
    {
        var showId = Guid.NewGuid();
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/media/tv/Show/S01E01.1080p.mkv", MediaItemId = Guid.NewGuid() };
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.GetMediaPartByIdAsync(part.Id).Returns(part);
        dedupe.DeleteMediaPartAsync(part, _canvases).Returns(new RemovedPart(showId, null));

        await new MediaDedupeManager(dedupe, _media, _queue, _canvases, NullLogger<MediaDedupeManager>.Instance).DeleteDuplicatePartAsync(part.Id, deletePhysicalFile: false);

        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(showId);
    }

    [Fact]
    public async Task Deleting_a_duplicate_copy_that_changes_no_series_poster_queues_nothing()
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/media/movies/Heat.mkv", MediaItemId = Guid.NewGuid() };
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.GetMediaPartByIdAsync(part.Id).Returns(part);
        dedupe.DeleteMediaPartAsync(part, _canvases).Returns(RemovedPart.None);

        await new MediaDedupeManager(dedupe, _media, _queue, _canvases, NullLogger<MediaDedupeManager>.Instance).DeleteDuplicatePartAsync(part.Id, deletePhysicalFile: false);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
        _queue.DidNotReceiveWithAnyArgs().QueueGeneratePosterOverlays(default);
    }

    [Fact]
    public async Task Deleting_a_duplicate_copy_that_changes_the_titles_own_poster_queues_its_redraw()
    {
        var movieId = Guid.NewGuid();
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/media/movies/Heat.de.mkv", MediaItemId = movieId };
        var dedupe = Substitute.For<IMediaDedupeRepository>();
        dedupe.GetMediaPartByIdAsync(part.Id).Returns(part);
        dedupe.DeleteMediaPartAsync(part, _canvases).Returns(new RemovedPart(null, movieId));

        await new MediaDedupeManager(dedupe, _media, _queue, _canvases, NullLogger<MediaDedupeManager>.Instance).DeleteDuplicatePartAsync(part.Id, deletePhysicalFile: false);

        _queue.Received(1).QueueGeneratePosterOverlays(movieId);
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }
}
