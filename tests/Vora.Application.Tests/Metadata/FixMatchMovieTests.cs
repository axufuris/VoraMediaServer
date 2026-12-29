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
using Vora.Application.Tasks;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public sealed class FixMatchMovieTests
{
    private const string OldMovieId = "771";
    private const string NewMovieId = "8871";
    private const string OldBackdrop = "https://image.tmdb.org/t/p/original/home-alone-backdrop.jpg";
    private const string OldPoster = "https://image.tmdb.org/t/p/original/home-alone.jpg";
    private const string UploadedPoster = "/api/artwork/custom/movie-upload.jpg";

    private readonly MediaLibrary _library = new() { Name = "Movies", Type = LibraryType.Movie, MetadataProviderId = "tmdb_metadata" };
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaArtworkRepository _artworkRows = Substitute.For<IMediaArtworkRepository>();
    private readonly HashSet<string> _uploaded = new(StringComparer.Ordinal);
    private readonly FakeTmdb _tmdb = new();
    private readonly Movie _movie;
    private readonly MediaCastMember _oldCast;

    public FixMatchMovieTests()
    {
        _artworkRows.GetUploadedArtworkUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(_ => new HashSet<string>(_uploaded, StringComparer.Ordinal));

        _movie = new Movie
        {
            Title = "Home Alone",
            OriginalTitle = "Home Alone",
            TmdbId = OldMovieId,
            LibraryId = _library.Id,
            Library = _library,
            Overview = "An eight-year-old is left behind.",
            Tagline = "A family comedy without the family.",
            PosterUrl = OldPoster,
            OriginalPosterUrl = OldPoster,
            BackgroundUrl = OldBackdrop,
            Budget = 18_000_000,
            Revenue = 476_684_675,
            TheatricalReleaseDate = new DateOnly(1990, 11, 16),
            OnlineMarkersCheckedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
            ThirdPartyRating1 = 7.7m,
            ThirdPartyRating1Name = "imdb",
            Genres = [new Genre { Id = 35, Name = "Comedy" }],
        };
        _oldCast = new MediaCastMember { MediaItemId = _movie.Id, ActorId = Guid.NewGuid(), CharacterName = "Kevin" };
        _movie.Cast.Add(_oldCast);
        _media.GetProjectedAsync(_movie.Id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns(nameof(Movie));
        _media.GetForMetadataSyncAsync(_movie.Id).Returns(_movie);

        _tmdb.Movie = new MetadataResult { Title = "The Grinch", TmdbId = NewMovieId, Overview = "A grumpy creature steals Christmas." };
    }

    private MetadataManager Manager()
    {
        var actors = Substitute.For<IActorRepository>();
        actors.GetActorsByTmdbIdsOrNamesAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<IEnumerable<string>>()).Returns(_ => new List<Actor>());
        var fetch = new MetadataFetchService([_tmdb], [], [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<ISystemSettingsRepository>());
        var mapping = new MetadataMappingService(
            _media, _artworkRows, actors, Substitute.For<ICollectionRepository>(), Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(),
            Substitute.For<IPluginSettingsProvider>(), fetch);
        return new MetadataManager(
            _media, actors, Substitute.For<IServiceScopeFactory>(), Substitute.For<IClientNotifier>(), fetch, mapping,
            Substitute.For<ISystemSettingsRepository>(), [], new NullTaskProgressReporter(), Substitute.For<ILocalMetadataChangeFinder>(),
            Substitute.For<ISeasonRatingsRefresher>(), Substitute.For<IOverlaySweepService>(), _artworkRows, NullLogger<MetadataManager>.Instance);
    }

    private Task<MatchApplied> ApplyMatchAsync(string movieId = NewMovieId) =>
        Manager().ApplyMatchAsync(_movie.Id, ExternalIdSet.From(movieId, null, null), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Fixing_a_movies_match_to_another_movie_drops_what_only_the_old_movie_had()
    {
        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.Forgotten);
        _movie.TmdbId.Should().Be(NewMovieId);
        _movie.IsLocked(MediaMatchManager.MatchLock).Should().BeTrue();
        _movie.Title.Should().Be("The Grinch");
        _movie.Overview.Should().Be("A grumpy creature steals Christmas.");
        _movie.Tagline.Should().BeNull();
        _movie.PosterUrl.Should().BeNull();
        _movie.BackgroundUrl.Should().BeNull();
        _movie.Budget.Should().BeNull();
        _movie.Revenue.Should().BeNull();
        _movie.TheatricalReleaseDate.Should().BeNull();
        _movie.ThirdPartyRating1.Should().BeNull();
        _movie.Genres.Should().BeEmpty();
        _movie.OnlineMarkersCheckedAt.Should().BeNull();
        await _artworkRows.Received(1).ClearProviderArtworkAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _movie.Id })));
        await _media.Received(1).RemoveOnlineMarkersAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _movie.Id })));
        await _media.Received(1).RemoveMediaCastMembersAsync(Arg.Is<IEnumerable<MediaCastMember>>(cast => cast.Contains(_oldCast)));
        await _media.DidNotReceive().RemoveLookedUpLinksAsync(Arg.Any<IReadOnlyCollection<MediaItem>>());
        await _media.Received().SaveChangesAsync();
    }

    [Fact]
    public async Task Fixing_a_movies_match_keeps_its_uploaded_poster_locked_text_and_hand_made_markers()
    {
        _movie.PosterUrl = UploadedPoster;
        _movie.OriginalPosterUrl = UploadedPoster;
        _uploaded.Add(UploadedPoster);
        _movie.LockField(nameof(_movie.Tagline));
        _movie.LockField(MarkerLock.Field);

        await ApplyMatchAsync();

        _movie.PosterUrl.Should().Be(UploadedPoster);
        _movie.Tagline.Should().Be("A family comedy without the family.");
        _movie.OnlineMarkersCheckedAt.Should().NotBeNull();
        await _media.Received(1).RemoveOnlineMarkersAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 0));
    }

    [Fact]
    public async Task Fixing_a_movies_match_back_to_the_same_movie_resets_nothing()
    {
        _tmdb.Movie = new MetadataResult { Title = "Home Alone", TmdbId = OldMovieId };

        var applied = await ApplyMatchAsync(OldMovieId);

        applied.Outcome.Should().Be(MatchOutcome.Kept);
        _movie.BackgroundUrl.Should().Be(OldBackdrop);
        _movie.Budget.Should().Be(18_000_000);
        await _media.Received(1).UpdateMediaItemAsync(_movie);
        await _artworkRows.DidNotReceive().ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _media.DidNotReceive().RemoveOnlineMarkersAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_movie_fix_match_whose_reset_cannot_be_saved_keeps_the_old_match()
    {
        _media.SaveChangesAsync().Returns(Task.FromException(new InvalidOperationException("save failed")));

        var fix = () => ApplyMatchAsync();

        (await fix.Should().ThrowAsync<InvalidOperationException>()).WithMessage("save failed");
        _movie.TmdbId.Should().Be(OldMovieId);
        _movie.IsLocked(MediaMatchManager.MatchLock).Should().BeFalse();
    }

    private sealed class FakeTmdb : IMetadataProvider
    {
        public MetadataResult? Movie { get; set; }

        public string Id => "tmdb_metadata";
        public string Name => "TMDB";
        public string Version => "1.0.0";
        public string Description => "Answers for the chosen movie";
        public bool IsSystemPlugin => true;
        public string Type => "Metadata";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<MetadataResult?> FetchMovieMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(Movie?.TmdbId == id ? Movie : null);

        public Task<MetadataResult?> FetchMovieMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchTvShowMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchTvShowMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchEpisodeMetadataAsync(string showTmdbId, int seasonNumber, int episodeNumber, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<ActorMetadataResult?> FetchActorMetadataAsync(int personId, CancellationToken cancellationToken = default) => Task.FromResult<ActorMetadataResult?>(null);
    }
}
