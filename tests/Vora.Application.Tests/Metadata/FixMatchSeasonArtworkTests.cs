using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using ArtworkKind = Vora.Domain.Enums.ArtworkKind;

namespace Vora.Application.Tests.Metadata;

public sealed class FixMatchSeasonArtworkTests
{
    private const string NewShowId = "222";
    private const string OldSeasonOnePoster = "https://artworks.thetvdb.com/banners/seasons/old-1.jpg";
    private const string OldSeasonTwoPoster = "https://artworks.thetvdb.com/banners/seasons/old-2.jpg";
    private const string OldSeasonBackdrop = "https://artworks.thetvdb.com/banners/seasons/old-backdrop.jpg";
    private const string NewSeasonPoster = "https://artworks.thetvdb.com/banners/seasons/new-1.jpg";
    private const string UploadedPoster = "/api/artwork/custom/season-upload.jpg";
    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly MediaLibrary _library = new() { Name = "Shows", Type = LibraryType.TvShow, MetadataProviderId = "tvdb_metadata", ArtworkProviderId = "tvdb_artwork" };
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaArtworkRepository _artworkRows = Substitute.For<IMediaArtworkRepository>();
    private readonly IOverlaySweepService _sweep = Substitute.For<IOverlaySweepService>();
    private readonly Dictionary<Guid, List<MediaArtwork>> _storedArtwork = [];
    private readonly HashSet<string> _uploaded = new(StringComparer.Ordinal);
    private readonly FakeTvdb _tvdb = new();
    private readonly SeasonResult _newShowsSeasonOne = new() { Id = 6001, SeasonNumber = 1, Name = "Season 1" };
    private readonly TvdbSeasonArtwork _seasonArtwork = new();
    private readonly TvShow _show;
    private readonly Season _one;
    private readonly Season _two;

    public FixMatchSeasonArtworkTests()
    {
        _artworkRows.When(r => r.ReplaceProviderMediaArtworkAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<MediaArtwork>>()))
            .Do(call => _storedArtwork[call.Arg<Guid>()] = call.Arg<IEnumerable<MediaArtwork>>().ToList());
        _artworkRows.When(r => r.ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>()))
            .Do(call => { foreach (var id in call.Arg<IReadOnlyCollection<Guid>>()) _storedArtwork.Remove(id); });
        _artworkRows.GetProviderPosterUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .SelectMany(id => _storedArtwork.GetValueOrDefault(id, []).Where(a => a.Kind == ArtworkKind.Poster).Select(a => (id, a.Url)))
                .ToArray());
        _artworkRows.GetUploadedArtworkUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(_ => new HashSet<string>(_uploaded, StringComparer.Ordinal));
        _media.GetEpisodeIdsForShowAsync(Arg.Any<Guid>()).Returns(_ => new List<Guid>());

        _show = new TvShow { Title = "Dark", TvdbId = NewShowId, LibraryId = _library.Id, Library = _library, LastMetadataRefresh = Drawn };
        Known(_show, nameof(TvShow));
        _one = OldShowsSeason(1, "5001", OldSeasonOnePoster);
        _two = OldShowsSeason(2, "5002", OldSeasonTwoPoster);
        _one.BackgroundUrl = OldSeasonBackdrop;
        _storedArtwork[_one.Id].Add(new MediaArtwork { MediaItemId = _one.Id, Kind = ArtworkKind.Backdrop, Url = OldSeasonBackdrop, ProviderId = "tvdb_artwork" });
        _seasonArtwork.BySeasonId["5001"] = [Poster(OldSeasonOnePoster), new ArtworkResult { Kind = Vora.Plugins.Dtos.ArtworkKind.Backdrop, Url = OldSeasonBackdrop }];
        _seasonArtwork.BySeasonId["5002"] = [Poster(OldSeasonTwoPoster)];
        _tvdb.Show = new MetadataResult
        {
            Title = "Dark",
            TvdbId = NewShowId,
            Seasons = [_newShowsSeasonOne]
        };
    }

    private static ArtworkResult Poster(string url) => new() { Kind = Vora.Plugins.Dtos.ArtworkKind.Poster, Url = url, VoteAverage = 5 };

    private Season OldShowsSeason(int number, string tvdbId, string poster)
    {
        var season = new Season
        {
            Title = $"Season {number}", SeasonNumber = number, TvShowId = _show.Id, TvShow = _show, LibraryId = _library.Id, Library = _library,
            TvdbId = tvdbId, OriginalPosterUrl = poster, LastOverlayGeneratedAt = Drawn, LastMetadataRefresh = Drawn
        };
        season.PosterUrl = $"{OverlayAddress.Prefix}{season.Id:N}_overlay_1.jpg";
        _show.Seasons.Add(season);
        _storedArtwork[season.Id] = [new MediaArtwork { MediaItemId = season.Id, Kind = ArtworkKind.Poster, Url = poster, ProviderId = "tvdb_artwork" }];
        Known(season, nameof(Season));
        return season;
    }

    private void Known(MediaItem item, string type)
    {
        _media.GetProjectedAsync(item.Id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns(type);
        _media.GetForMetadataSyncAsync(item.Id).Returns(item);
    }

    private MetadataManager Manager()
    {
        var actors = Substitute.For<IActorRepository>();
        actors.GetActorsByTmdbIdsOrNamesAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<IEnumerable<string>>()).Returns(_ => new List<Actor>());
        var fetch = new MetadataFetchService([_tvdb], [], [_seasonArtwork], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<ISystemSettingsRepository>());
        var mapping = new MetadataMappingService(
            _media, _artworkRows, actors, Substitute.For<ICollectionRepository>(), Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(),
            Substitute.For<IPluginSettingsProvider>(), fetch);
        return new MetadataManager(
            _media, actors, Substitute.For<IServiceScopeFactory>(), Substitute.For<IClientNotifier>(), fetch, mapping,
            Substitute.For<ISystemSettingsRepository>(), [], new NullTaskProgressReporter(), Substitute.For<ILocalMetadataChangeFinder>(),
            Substitute.For<ISeasonRatingsRefresher>(), _sweep, _artworkRows, NullLogger<MetadataManager>.Instance);
    }

    private async Task RoutineRefreshesAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Manager().RefreshTitleAsync(_show.Id, forceOverride: false, cancellationToken);
        await Manager().TriggerMediaItemArtworkRefreshAsync(_show.Id, forceOverride: false, cancellationToken);
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_without_season_posters_leaves_no_season_on_the_old_shows_poster()
    {
        var overlays = new[] { _one.PosterUrl, _two.PosterUrl };

        await Manager().RefreshMatchedTitleAsync(_show.Id, TestContext.Current.CancellationToken);

        _show.Seasons.Should().OnlyContain(season => season.PosterUrl == null && season.OriginalPosterUrl == null && season.BackgroundUrl == null);
        _one.TvdbId.Should().Be("6001");
        _two.TvdbId.Should().BeNull();
        _storedArtwork.Should().NotContainKeys(_one.Id, _two.Id);
        _sweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.Order().SequenceEqual(overlays.Order())), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_routine_refresh_after_fixing_the_match_never_brings_the_old_shows_season_posters_back()
    {
        await Manager().RefreshMatchedTitleAsync(_show.Id, TestContext.Current.CancellationToken);

        await RoutineRefreshesAsync();

        _show.Seasons.Should().OnlyContain(season => season.PosterUrl == null && season.OriginalPosterUrl == null && season.BackgroundUrl == null);
        _seasonArtwork.AskedAbout.Should().NotContain(["5001", "5002"]);
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_with_a_season_poster_gives_the_season_that_poster()
    {
        _newShowsSeasonOne.PosterUrl = NewSeasonPoster;

        await Manager().RefreshMatchedTitleAsync(_show.Id, TestContext.Current.CancellationToken);
        await RoutineRefreshesAsync();

        _one.PosterUrl.Should().Be(NewSeasonPoster);
        _one.OriginalPosterUrl.Should().Be(NewSeasonPoster);
        _one.LastOverlayGeneratedAt.Should().BeNull();
        _two.PosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task A_season_poster_uploaded_by_hand_is_kept_across_a_fix_match()
    {
        var overlay = _one.PosterUrl;
        _one.OriginalPosterUrl = UploadedPoster;
        _uploaded.Add(UploadedPoster);

        await Manager().RefreshMatchedTitleAsync(_show.Id, TestContext.Current.CancellationToken);

        _one.PosterUrl.Should().Be(overlay);
        _one.OriginalPosterUrl.Should().Be(UploadedPoster);
        _one.LastOverlayGeneratedAt.Should().Be(Drawn);
        _two.PosterUrl.Should().BeNull();
    }

    private sealed class FakeTvdb : IMetadataProvider
    {
        public MetadataResult? Show { get; set; }

        public string Id => "tvdb_metadata";
        public string Name => "TVDB";
        public string Version => "1.0.0";
        public string Description => "Answers for the new show";
        public bool IsSystemPlugin => true;
        public string Type => "Metadata";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<MetadataResult?> FetchTvShowMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == NewShowId ? Show : null);

        public Task<MetadataResult?> FetchTvShowMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchEpisodeMetadataAsync(string showTmdbId, int seasonNumber, int episodeNumber, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchMovieMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchMovieMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<ActorMetadataResult?> FetchActorMetadataAsync(int personId, CancellationToken cancellationToken = default) => Task.FromResult<ActorMetadataResult?>(null);
    }

    private sealed class TvdbSeasonArtwork : IArtworkProvider
    {
        public Dictionary<string, List<ArtworkResult>> BySeasonId { get; } = [];
        public List<string> AskedAbout { get; } = [];

        public string Id => "tvdb_artwork";
        public string Name => "TVDB Artwork";
        public string Version => "1.0.0";
        public string Description => "Serves season artwork by the season's TVDB id";
        public bool IsSystemPlugin => true;
        public string Type => "Artwork";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<IEnumerable<ArtworkResult>> GetArtworkAsync(string? tmdbId, string? tvdbId, string? imdbId, string mediaType, string? localPath = null, string? title = null, CancellationToken cancellationToken = default)
        {
            if (mediaType != nameof(Season) || tvdbId == null) return Task.FromResult<IEnumerable<ArtworkResult>>([]);

            AskedAbout.Add(tvdbId);
            return Task.FromResult<IEnumerable<ArtworkResult>>(BySeasonId.GetValueOrDefault(tvdbId, []));
        }
    }
}
