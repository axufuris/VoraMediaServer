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

    private const string ShowOverlay = $"{Vora.Application.Posters.OverlayAddress.Prefix}show_overlay_1.jpg";
    private const string NewPoster = "https://image.tmdb.org/t/p/original/new-poster.jpg";
    private const string ShowLogo = "https://image.tmdb.org/t/p/original/show-logo.png";
    private const string NewLogo = "https://image.tmdb.org/t/p/original/season-logo.png";

    private Season HeldSeasonWithoutArtwork()
    {
        var show = new TvShow { Title = "Dark", PosterUrl = ShowOverlay, OriginalPosterUrl = ShowBackdrop, BackgroundUrl = ShowBackdrop, LogoUrl = ShowLogo };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShow = show, TvShowId = show.Id };
        _repository.GetForBasicUpdateAsync(season.Id).Returns(season);
        _repository.GetProjectedAsync(season.Id, Arg.Any<System.Linq.Expressions.Expression<Func<MediaItem, string?>>>())
            .Returns(call => call.Arg<System.Linq.Expressions.Expression<Func<MediaItem, string?>>>().Compile()(season));
        return season;
    }

    [Fact]
    public async Task Saving_a_season_with_the_shows_poster_it_was_shown_leaves_it_without_one_of_its_own()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", PosterUrl = ShowOverlay });

        season.PosterUrl.Should().BeNull();
        season.OriginalPosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task Saving_a_season_with_the_shows_backdrop_it_was_shown_leaves_it_without_one_of_its_own()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", PosterUrl = ShowOverlay, BackgroundUrl = ShowBackdrop });

        season.BackgroundUrl.Should().BeNull();
        season.PosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task Choosing_a_new_poster_for_a_season_without_one_gives_it_that_poster()
    {
        var season = HeldSeasonWithoutArtwork();
        season.LastOverlayGeneratedAt = DateTime.UtcNow;

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", PosterUrl = NewPoster, BackgroundUrl = NewBackdrop });

        season.PosterUrl.Should().Be(NewPoster);
        season.OriginalPosterUrl.Should().Be(NewPoster);
        season.BackgroundUrl.Should().Be(NewBackdrop);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_stale_page_offering_the_shows_overlay_never_replaces_a_seasons_own_poster()
    {
        var season = HeldSeasonWithoutArtwork();
        season.PosterUrl = NewPoster;
        season.OriginalPosterUrl = NewPoster;

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", PosterUrl = ShowOverlay, BackgroundUrl = ShowOverlay });

        season.PosterUrl.Should().Be(NewPoster);
        season.OriginalPosterUrl.Should().Be(NewPoster);
        season.BackgroundUrl.Should().BeNull();
    }

    [Fact]
    public async Task Saving_a_season_with_the_shows_logo_it_was_shown_leaves_it_without_one_of_its_own()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", LogoUrl = ShowLogo });

        season.LogoUrl.Should().BeNull();
    }

    [Fact]
    public async Task Choosing_a_new_logo_for_a_season_gives_it_that_logo()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateMediaMetadataAsync(season.Id, new UpdateMediaRequest { Title = "Season 1", LogoUrl = NewLogo });

        season.LogoUrl.Should().Be(NewLogo);
    }

    [Fact]
    public async Task Saving_a_seasons_own_form_with_the_shows_poster_it_was_shown_leaves_it_without_one_of_its_own()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateSeasonMetadataAsync(season.Id, new UpdateSeasonRequest { Title = "Season 1", PosterUrl = ShowOverlay });

        season.PosterUrl.Should().BeNull();
        season.OriginalPosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task A_seasons_own_form_never_stores_another_titles_overlay()
    {
        var season = HeldSeasonWithoutArtwork();
        season.PosterUrl = NewPoster;
        season.OriginalPosterUrl = NewPoster;

        await Manager().UpdateSeasonMetadataAsync(season.Id, new UpdateSeasonRequest { Title = "Season 1", PosterUrl = ShowOverlay });

        season.PosterUrl.Should().Be(NewPoster);
        season.OriginalPosterUrl.Should().Be(NewPoster);
    }

    [Fact]
    public async Task A_seasons_own_form_takes_a_new_poster()
    {
        var season = HeldSeasonWithoutArtwork();

        await Manager().UpdateSeasonMetadataAsync(season.Id, new UpdateSeasonRequest { Title = "Season 1", PosterUrl = NewPoster });

        season.PosterUrl.Should().Be(NewPoster);
        season.OriginalPosterUrl.Should().Be(NewPoster);
    }

    [Fact]
    public async Task A_dialog_opened_before_the_overlay_was_redrawn_never_makes_the_old_overlay_the_original()
    {
        var movie = Held();
        var stale = $"{Vora.Application.Posters.OverlayAddress.Prefix}{movie.Id}_overlay_1.jpg";
        var redrawn = $"{Vora.Application.Posters.OverlayAddress.Prefix}{movie.Id}_overlay_2.jpg";
        var drawnAt = DateTime.UtcNow;
        movie.PosterUrl = redrawn;
        movie.OriginalPosterUrl = NewPoster;
        movie.BackgroundUrl = NewBackdrop;
        movie.LogoUrl = NewLogo;
        movie.LastOverlayGeneratedAt = drawnAt;

        await Manager().UpdateMediaMetadataAsync(movie.Id, new UpdateMediaRequest { Title = "Alien", PosterUrl = stale, BackgroundUrl = stale, LogoUrl = stale });

        movie.PosterUrl.Should().Be(redrawn);
        movie.OriginalPosterUrl.Should().Be(NewPoster);
        movie.BackgroundUrl.Should().Be(NewBackdrop);
        movie.LogoUrl.Should().Be(NewLogo);
        movie.LastOverlayGeneratedAt.Should().Be(drawnAt);
    }

    [Fact]
    public async Task A_seasons_own_form_opened_before_its_overlay_was_redrawn_keeps_the_original()
    {
        var season = HeldSeasonWithoutArtwork();
        var stale = $"{Vora.Application.Posters.OverlayAddress.Prefix}{season.Id}_overlay_1.jpg";
        var redrawn = $"{Vora.Application.Posters.OverlayAddress.Prefix}{season.Id}_overlay_2.jpg";
        season.PosterUrl = redrawn;
        season.OriginalPosterUrl = NewPoster;

        await Manager().UpdateSeasonMetadataAsync(season.Id, new UpdateSeasonRequest { Title = "Season 1", PosterUrl = stale });

        season.PosterUrl.Should().Be(redrawn);
        season.OriginalPosterUrl.Should().Be(NewPoster);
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
