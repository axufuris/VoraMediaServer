using Vora.Application.Actors;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using ArtworkKind = Vora.Domain.Enums.ArtworkKind;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public sealed class SeasonProviderPosterTests : IDisposable
{
    private const string PosterA = "https://image.tmdb.org/t/p/w500/a.jpg";
    private const string PosterB = "https://image.tmdb.org/t/p/w500/b.jpg";
    private const string PosterAFullSize = "https://image.tmdb.org/t/p/original/a.jpg";
    private const string TopVoted = "https://image.tmdb.org/t/p/original/top.jpg";
    private const string TvdbPick = "https://artworks.thetvdb.com/banners/seasons/1.jpg";
    private const string OtherShowPoster = "https://image.tmdb.org/t/p/w500/other.jpg";

    private readonly string _artwork = Path.Combine(Path.GetTempPath(), "vora-season-poster-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<Guid, List<MediaArtwork>> _storedArtwork = [];
    private readonly MetadataMappingService _mapper;

    public SeasonProviderPosterTests()
    {
        Directory.CreateDirectory(_artwork);
        var pluginSettings = Substitute.For<IPluginSettingsProvider>();
        pluginSettings.GetMetadataLanguageAsync().Returns("eng");
        var artworkRows = Substitute.For<IMediaArtworkRepository>();
        artworkRows.When(r => r.ReplaceProviderMediaArtworkAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<MediaArtwork>>()))
            .Do(call => _storedArtwork[call.Arg<Guid>()] = call.Arg<IEnumerable<MediaArtwork>>().ToList());
        artworkRows.GetProviderPosterUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .SelectMany(id => _storedArtwork.GetValueOrDefault(id, []).Where(a => a.Kind == ArtworkKind.Poster).Select(a => (id, a.Url)))
                .ToArray());
        _mapper = new MetadataMappingService(Substitute.For<IMediaRepository>(), artworkRows, Substitute.For<IActorRepository>(), Substitute.For<ICollectionRepository>(),
            Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(), pluginSettings, Substitute.For<IMetadataFetchService>());
    }

    public void Dispose() => Directory.Delete(_artwork, recursive: true);

    private static (TvShow Show, Season Season) ShowWithSeason(string? posterUrl, string? originalPosterUrl)
    {
        var library = new MediaLibrary { Name = "TV" };
        var show = new TvShow { Title = "Show", Library = library };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShow = show, Library = library, PosterUrl = posterUrl, OriginalPosterUrl = originalPosterUrl };
        show.Seasons.Add(season);
        return (show, season);
    }

    private Task RefreshAsync(TvShow show, string? seasonPoster, bool forceOverride = false) =>
        RefreshAsync(show, forceOverride, seasonPoster);

    private Task RefreshAsync(TvShow show, bool forceOverride, params string?[] seasonPosters) =>
        _mapper.ApplyTextMetadataAsync(show, new MetadataResult
        {
            Title = "Show",
            Seasons = seasonPosters.Select((poster, index) => new SeasonResult { Id = 11 + index, SeasonNumber = index + 1, PosterUrl = poster }).ToList()
        }, forceOverride, "tmdb_metadata", "TMDB");

    private string OverlayFile(Season season)
    {
        var name = $"{season.Id}_overlay_1.jpg";
        File.WriteAllBytes(Path.Combine(_artwork, name), [1]);
        return $"{OverlayAddress.Prefix}{name}";
    }

    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private Task<bool> ArtworkStepAsync(MediaItem item, string topPoster) =>
        _mapper.ApplyArtworkAsync(item, [new MediaArtwork { Kind = ArtworkKind.Poster, Url = topPoster, VoteAverage = 5 }], forceOverride: false);

    [Fact]
    public async Task A_season_without_a_poster_of_its_own_takes_the_shows_and_is_sent_to_be_drawn()
    {
        var (show, season) = ShowWithSeason(null, null);
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_poster_the_seasons_artwork_step_chose_is_kept_across_a_show_refresh()
    {
        var (show, season) = ShowWithSeason(null, null);
        await RefreshAsync(show, PosterA);
        (await ArtworkStepAsync(season, TopVoted)).Should().BeTrue();
        var overlay = OverlayFile(season);
        season.PosterUrl = overlay;
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, PosterA);
        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(overlay);
        season.OriginalPosterUrl.Should().Be(TopVoted);
        season.LastOverlayGeneratedAt.Should().Be(Drawn);
    }

    [Fact]
    public async Task The_same_image_at_another_size_is_not_a_new_poster_and_keeps_its_larger_address()
    {
        var (show, season) = ShowWithSeason(null, null);
        await RefreshAsync(show, PosterA);
        var overlay = OverlayFile(season);
        season.PosterUrl = overlay;
        season.LastOverlayGeneratedAt = Drawn;

        await ArtworkStepAsync(season, PosterAFullSize);
        await RefreshAsync(show, PosterA);

        season.PosterUrl.Should().Be(overlay);
        season.OriginalPosterUrl.Should().Be(PosterAFullSize);
        season.LastOverlayGeneratedAt.Should().Be(Drawn);
        Directory.GetFiles(_artwork).Should().ContainSingle();
    }

    [Fact]
    public async Task A_title_whose_artwork_step_picks_the_same_image_at_full_size_keeps_its_overlay()
    {
        var overlay = $"{OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg";
        var movie = new Movie { Title = "Heat", PosterUrl = overlay, OriginalPosterUrl = PosterA, LastOverlayGeneratedAt = Drawn };

        await ArtworkStepAsync(movie, PosterAFullSize);

        movie.PosterUrl.Should().Be(overlay);
        movie.OriginalPosterUrl.Should().Be(PosterAFullSize);
        movie.LastOverlayGeneratedAt.Should().Be(Drawn);
    }

    [Fact]
    public async Task A_plain_poster_follows_its_image_to_the_larger_size_and_never_back()
    {
        var movie = new Movie { Title = "Heat", PosterUrl = PosterA, OriginalPosterUrl = PosterA, LastOverlayGeneratedAt = Drawn };

        (await ArtworkStepAsync(movie, PosterAFullSize)).Should().BeTrue();
        (await ArtworkStepAsync(movie, PosterA)).Should().BeFalse();

        movie.PosterUrl.Should().Be(PosterAFullSize);
        movie.OriginalPosterUrl.Should().Be(PosterAFullSize);
        movie.LastOverlayGeneratedAt.Should().Be(Drawn);
    }

    [Fact]
    public async Task A_new_poster_from_the_artwork_step_sends_the_title_to_be_drawn_again()
    {
        var overlay = $"{OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg";
        var movie = new Movie { Title = "Heat", PosterUrl = overlay, OriginalPosterUrl = PosterA, LastOverlayGeneratedAt = Drawn };

        (await ArtworkStepAsync(movie, TopVoted)).Should().BeTrue();

        movie.PosterUrl.Should().Be(TopVoted);
        movie.OriginalPosterUrl.Should().Be(TopVoted);
        movie.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_new_provider_poster_leaves_the_old_overlay_file_for_the_refresh_to_drop_after_its_save()
    {
        var (show, season) = ShowWithSeason(null, null);
        season.PosterUrl = OverlayFile(season);

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        Directory.GetFiles(_artwork).Should().ContainSingle();
    }

    [Fact]
    public async Task The_same_provider_poster_keeps_the_overlay_drawn_on_it()
    {
        var (show, season) = ShowWithSeason(null, PosterA);
        var overlay = OverlayFile(season);
        season.PosterUrl = overlay;

        await RefreshAsync(show, PosterA);

        season.PosterUrl.Should().Be(overlay);
        season.OriginalPosterUrl.Should().Be(PosterA);
        Directory.GetFiles(_artwork).Should().ContainSingle();
    }

    [Fact]
    public async Task A_provider_with_no_season_poster_leaves_the_poster_alone()
    {
        var (show, season) = ShowWithSeason(PosterA, PosterA);

        await RefreshAsync(show, null);

        season.PosterUrl.Should().Be(PosterA);
        season.OriginalPosterUrl.Should().Be(PosterA);
    }

    [Fact]
    public async Task A_provider_with_no_season_poster_keeps_a_poster_the_season_has_no_original_for()
    {
        var (show, season) = ShowWithSeason(PosterA, null);
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, null);

        season.PosterUrl.Should().Be(PosterA);
        season.OriginalPosterUrl.Should().BeNull();
        season.LastOverlayGeneratedAt.Should().Be(Drawn);
    }

    [Fact]
    public async Task A_locked_season_poster_is_left_alone()
    {
        var (show, season) = ShowWithSeason(null, null);
        season.PosterUrl = PosterA;
        season.LockField(nameof(season.PosterUrl));

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterA);
        season.OriginalPosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task A_season_left_with_a_plain_poster_beside_a_stale_original_takes_the_providers_poster_as_its_original()
    {
        var (show, season) = ShowWithSeason(PosterB, PosterA);
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, TopVoted);

        season.PosterUrl.Should().Be(TopVoted);
        season.OriginalPosterUrl.Should().Be(TopVoted);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_season_left_with_a_plain_poster_beside_a_stale_original_keeps_that_poster_when_the_provider_has_none()
    {
        var (show, season) = ShowWithSeason(PosterB, PosterA);
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, null);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_routine_refresh_follows_a_new_tmdb_season_poster()
    {
        var (show, season) = ShowWithSeason(null, PosterA);
        var overlay = OverlayFile(season);
        season.PosterUrl = overlay;
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_forced_refresh_takes_the_new_tmdb_poster_over_the_seasons_artwork_pick()
    {
        var (show, season) = ShowWithSeason(null, null);
        await RefreshAsync(show, PosterA);
        await ArtworkStepAsync(season, TvdbPick);
        season.PosterUrl = OverlayFile(season);
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, PosterB, forceOverride: true);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_tvdb_season_pick_is_kept_on_a_routine_refresh_and_replaced_on_fix_match()
    {
        var (show, season) = ShowWithSeason(null, null);
        await RefreshAsync(show, PosterA);
        await ArtworkStepAsync(season, TvdbPick);
        season.PosterUrl.Should().Be(TvdbPick);

        await RefreshAsync(show, PosterA);

        season.PosterUrl.Should().Be(TvdbPick);
        season.OriginalPosterUrl.Should().Be(TvdbPick);

        await RefreshAsync(show, OtherShowPoster, forceOverride: true);

        season.PosterUrl.Should().Be(OtherShowPoster);
        season.OriginalPosterUrl.Should().Be(OtherShowPoster);
    }

    [Fact]
    public async Task A_season_left_on_a_plain_poster_beside_its_artwork_pick_is_put_back_on_the_pick()
    {
        var (show, season) = ShowWithSeason(null, null);
        await RefreshAsync(show, PosterA);
        await ArtworkStepAsync(season, TvdbPick);
        season.PosterUrl = PosterA;
        season.LastOverlayGeneratedAt = Drawn;

        await RefreshAsync(show, PosterA);

        season.PosterUrl.Should().Be(TvdbPick);
        season.OriginalPosterUrl.Should().Be(TvdbPick);
        season.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task Fixing_the_match_gives_every_season_the_new_shows_poster()
    {
        var library = new MediaLibrary { Name = "TV" };
        var show = new TvShow { Title = "Show", Library = library };
        var picked = new Season { Title = "Season 1", SeasonNumber = 1, TvShow = show, Library = library };
        var followed = new Season { Title = "Season 2", SeasonNumber = 2, TvShow = show, Library = library };
        show.Seasons.Add(picked);
        show.Seasons.Add(followed);
        await RefreshAsync(show, false, PosterA, PosterB);
        await ArtworkStepAsync(picked, TvdbPick);
        foreach (var season in show.Seasons)
        {
            season.PosterUrl = OverlayFile(season);
            season.LastOverlayGeneratedAt = Drawn;
        }

        await RefreshAsync(show, true, OtherShowPoster, TopVoted);

        picked.PosterUrl.Should().Be(OtherShowPoster);
        picked.OriginalPosterUrl.Should().Be(OtherShowPoster);
        followed.PosterUrl.Should().Be(TopVoted);
        followed.OriginalPosterUrl.Should().Be(TopVoted);
        show.Seasons.Should().OnlyContain(season => season.LastOverlayGeneratedAt == null);
    }
}
