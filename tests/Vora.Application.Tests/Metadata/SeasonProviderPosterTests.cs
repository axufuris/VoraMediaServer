using Microsoft.Extensions.Options;
using Vora.Application.Actors;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public sealed class SeasonProviderPosterTests : IDisposable
{
    private const string PosterA = "https://image.tmdb.org/t/p/w500/a.jpg";
    private const string PosterB = "https://image.tmdb.org/t/p/w500/b.jpg";

    private readonly string _artwork = Path.Combine(Path.GetTempPath(), "vora-season-poster-" + Guid.NewGuid().ToString("N"));
    private readonly MetadataMappingService _mapper;

    public SeasonProviderPosterTests()
    {
        Directory.CreateDirectory(_artwork);
        var pluginSettings = Substitute.For<IPluginSettingsProvider>();
        pluginSettings.GetMetadataLanguageAsync().Returns("eng");
        _mapper = new MetadataMappingService(Substitute.For<IMediaRepository>(), Substitute.For<IMediaArtworkRepository>(), Substitute.For<IActorRepository>(), Substitute.For<ICollectionRepository>(),
            Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(), Options.Create(new StoragePathsOptions { CustomArtwork = _artwork }), pluginSettings, Substitute.For<IMetadataFetchService>());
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

    private Task RefreshAsync(TvShow show, string? seasonPoster) =>
        _mapper.ApplyTextMetadataAsync(show, new MetadataResult
        {
            Title = "Show",
            Seasons = [new SeasonResult { Id = 11, SeasonNumber = 1, PosterUrl = seasonPoster }]
        }, false, "tmdb_metadata", "TMDB");

    private string OverlayFile(Season season)
    {
        var name = $"{season.Id}_overlay_1.jpg";
        File.WriteAllBytes(Path.Combine(_artwork, name), [1]);
        return $"{OverlayAddress.Prefix}{name}";
    }

    [Fact]
    public async Task A_new_provider_poster_replaces_both_addresses_so_the_season_has_no_overlay()
    {
        var (show, season) = ShowWithSeason(PosterA, PosterA);

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        PosterOverlayState.Of(season).HasOverlay.Should().BeFalse();
    }

    [Fact]
    public async Task A_new_provider_poster_takes_the_overlay_off_and_deletes_its_file()
    {
        var (show, season) = ShowWithSeason(null, PosterA);
        season.PosterUrl = OverlayFile(season);

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
        Directory.GetFiles(_artwork).Should().BeEmpty();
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
    public async Task A_locked_season_poster_is_left_alone()
    {
        var (show, season) = ShowWithSeason(PosterA, PosterA);
        season.LockField(nameof(season.PosterUrl));

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterA);
        season.OriginalPosterUrl.Should().Be(PosterA);
    }

    [Fact]
    public async Task A_season_left_with_a_plain_poster_beside_an_older_original_is_put_right()
    {
        var (show, season) = ShowWithSeason(PosterB, PosterA);

        await RefreshAsync(show, PosterB);

        season.PosterUrl.Should().Be(PosterB);
        season.OriginalPosterUrl.Should().Be(PosterB);
    }
}
