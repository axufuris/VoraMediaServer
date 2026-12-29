using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Media.Requests;
using Vora.Application.Metadata;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class EditKeepsManualMatchTests
{
    private readonly IMediaRepository _repository = Substitute.For<IMediaRepository>();

    private MediaManager Manager() => new(
        _repository,
        Substitute.For<IClientNotifier>(),
        Substitute.For<ITaskQueueManager>(),
        Substitute.For<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>(),
        Substitute.For<ISystemSettingsRepository>(),
        Array.Empty<ILocalMediaScannerProvider>(),
        Options.Create(new StoragePathsOptions()),
        Substitute.For<IVideoThumbnailStorageService>(),
        Substitute.For<IArtworkThumbnailService>(),
        Substitute.For<ISubtitlePreExtractionManager>(),
        Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(),
        NullLogger<MediaManager>.Instance);

    private Movie Held(params string[] locked)
    {
        var movie = new Movie { Title = "Alien", LockedFields = locked.ToList() };
        _repository.GetForBasicUpdateAsync(movie.Id).Returns(movie);
        return movie;
    }

    private const string Still = "https://image.tmdb.org/t/p/original/still.jpg";
    private const string ShowBackdrop = "https://image.tmdb.org/t/p/original/show-backdrop.jpg";
    private const string NewBackdrop = "https://image.tmdb.org/t/p/original/new-backdrop.jpg";

    private Episode HeldEpisode()
    {
        var episode = new Episode { Title = "Pilot", PosterUrl = $"{Vora.Application.Posters.OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg", OriginalPosterUrl = Still, LastOverlayGeneratedAt = DateTime.UtcNow };
        _repository.GetForBasicUpdateAsync(episode.Id).Returns(episode);
        _repository.GetProjectedAsync(episode.Id, Arg.Any<System.Linq.Expressions.Expression<Func<MediaItem, string?>>>()).Returns(ShowBackdrop);
        return episode;
    }

    [Fact]
    public async Task Saving_an_episode_with_the_shows_backdrop_it_was_shown_keeps_its_still()
    {
        var episode = HeldEpisode();
        var overlay = episode.PosterUrl;

        await Manager().UpdateMediaMetadataAsync(episode.Id, new UpdateMediaRequest { Title = "Pilot", PosterUrl = overlay, BackgroundUrl = ShowBackdrop });

        episode.PosterUrl.Should().Be(overlay);
        episode.OriginalPosterUrl.Should().Be(Still);
        episode.BackgroundUrl.Should().BeNull();
        episode.LastOverlayGeneratedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Choosing_a_new_backdrop_for_an_episode_shows_it_as_the_episodes_still()
    {
        var episode = HeldEpisode();

        await Manager().UpdateMediaMetadataAsync(episode.Id, new UpdateMediaRequest { Title = "Pilot", PosterUrl = episode.PosterUrl, BackgroundUrl = NewBackdrop });

        episode.PosterUrl.Should().Be(NewBackdrop);
        episode.OriginalPosterUrl.Should().Be(NewBackdrop);
        episode.BackgroundUrl.Should().Be(NewBackdrop);
        episode.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task Saving_edited_details_without_the_match_mark_does_not_undo_a_match_made_by_hand()
    {
        var movie = Held(MediaMatchManager.MatchLock, nameof(MediaItem.Overview));

        await Manager().UpdateMediaMetadataAsync(movie.Id, new UpdateMediaRequest { Title = "Alien", LockedFields = [nameof(MediaItem.Title)] });

        movie.LockedFields.Should().BeEquivalentTo(nameof(MediaItem.Title), MediaMatchManager.MatchLock);
    }

    [Fact]
    public async Task Saving_edited_details_never_adds_the_mark_to_a_title_that_was_matched_automatically()
    {
        var movie = Held(nameof(MediaItem.Overview));

        await Manager().UpdateMediaMetadataAsync(movie.Id, new UpdateMediaRequest { Title = "Alien", LockedFields = [nameof(MediaItem.Title)] });

        movie.LockedFields.Should().Equal(nameof(MediaItem.Title));
    }

    [Fact]
    public async Task The_mark_cannot_be_added_by_editing_details_only_by_fixing_the_match()
    {
        var movie = Held();

        await Manager().UpdateMediaMetadataAsync(movie.Id, new UpdateMediaRequest { Title = "Alien", LockedFields = [nameof(MediaItem.Title), "match"] });

        movie.LockedFields.Should().Equal(nameof(MediaItem.Title));
    }
}
