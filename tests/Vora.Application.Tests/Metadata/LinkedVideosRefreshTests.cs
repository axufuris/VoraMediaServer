using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Tmdb;
using LocalMetadataMode = Vora.Domain.Enums.LocalMetadataMode;

namespace Vora.Application.Tests.Metadata;

public class LinkedVideosRefreshTests
{
    private sealed class Answers(Func<Uri, string> body) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("A request without an address.");
            Asked.Add(uri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body(uri), Encoding.UTF8, "application/json") });
        }
    }

    private const string TmdbVideos = """
        { "id": 278, "results": [
            { "site": "YouTube", "key": "trailer1", "name": "Official Trailer", "type": "Trailer", "official": true },
            { "site": "YouTube", "key": "bts1", "name": "Behind the Scenes", "type": "Behind the Scenes", "official": true },
            { "site": "Vimeo", "key": "999", "name": "Elsewhere", "type": "Trailer", "official": false }
        ] }
        """;

    private const string TmdbSeason = """
        { "episodes": [], "videos": { "results": [
            { "site": "YouTube", "key": "s2trailer", "name": "Season 2 Trailer", "type": "Trailer", "official": true }
        ] } }
        """;

    private readonly Answers _tmdb = new(uri => uri.AbsolutePath.Contains("/season/") ? TmdbSeason : TmdbVideos);
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ILocalMediaReader _local = Substitute.For<ILocalMediaReader>();
    private readonly MetadataFetchService _fetch;

    public LinkedVideosRefreshTests()
    {
        var provider = new TmdbMetadataProvider(new HttpClient(_tmdb), Keys());
        _fetch = new MetadataFetchService([provider], [], [], _local, Substitute.For<IVideoFrameArtworkService>(), _settings);
    }

    private static IServiceScopeFactory Keys()
    {
        var settings = Substitute.For<IPluginSettingsProvider>();
        settings.GetSettingAsync("tmdb_metadata", "api_key").Returns("key");
        settings.GetMetadataLanguageAsync().Returns("eng");
        return new ServiceCollection().AddSingleton(settings).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static MediaLibrary Library(LibraryType type = LibraryType.Movie, LocalMetadataMode mode = LocalMetadataMode.Off) =>
        new() { Name = "Library", Type = type, MetadataProviderId = "tmdb_metadata", LocalMetadataMode = mode };

    private static Movie Shawshank(MediaLibrary? library = null) =>
        new() { Title = "The Shawshank Redemption", TmdbId = "278", Library = library ?? Library() };

    [Fact]
    public async Task TMDB_answers_a_titles_videos_alone_in_the_servers_language()
    {
        var provider = new TmdbMetadataProvider(new HttpClient(_tmdb), Keys());

        var movie = await provider.FetchVideosAsync("278", isShow: false, TestContext.Current.CancellationToken);
        var show = await provider.FetchVideosAsync("1399", isShow: true, TestContext.Current.CancellationToken);

        _tmdb.Asked.Select(uri => uri.AbsolutePath).Should().Equal("/3/movie/278/videos", "/3/tv/1399/videos");
        _tmdb.Asked.Should().OnlyContain(uri => uri.Query.Contains("language=en"));
        movie.Should().NotBeNull();
        movie!.Select(video => video.Key).Should().Equal("trailer1", "bts1");
        show.Should().NotBeNull();
    }

    [Fact]
    public async Task A_movie_or_show_asks_TMDB_for_its_videos_by_its_TMDB_id()
    {
        var videos = await _fetch.GetVideosAsync(Shawshank(), TestContext.Current.CancellationToken);

        _tmdb.Asked.Should().ContainSingle().Which.AbsolutePath.Should().Be("/3/movie/278/videos");
        videos!.Select(video => video.Key).Should().Equal("trailer1", "bts1");
    }

    [Fact]
    public async Task A_season_asks_for_its_shows_season()
    {
        var library = Library(LibraryType.TvShow);
        var season = new Season { Title = "Season 2", SeasonNumber = 2, Library = library, TvShow = new TvShow { Title = "Game of Thrones", TmdbId = "1399", Library = library } };

        var videos = await _fetch.GetVideosAsync(season, TestContext.Current.CancellationToken);

        _tmdb.Asked.Should().ContainSingle().Which.AbsolutePath.Should().Be("/3/tv/1399/season/2");
        videos!.Select(video => video.Key).Should().Equal("s2trailer");
    }

    [Fact]
    public async Task With_TMDB_switched_off_on_the_Plugins_page_nothing_is_asked()
    {
        _settings.GetPluginSettingAsync("tmdb_metadata", "is_enabled").Returns("false");

        var videos = await _fetch.GetVideosAsync(Shawshank(), TestContext.Current.CancellationToken);

        _tmdb.Asked.Should().BeEmpty();
        videos.Should().BeNull("a title nobody was asked about keeps the videos it has");
    }

    [Fact]
    public async Task A_home_video_or_a_title_without_a_TMDB_id_is_not_asked()
    {
        var homeVideo = await _fetch.GetVideosAsync(new Movie { Title = "Birthday", TmdbId = "278", Library = Library(LibraryType.HomeVideo) }, TestContext.Current.CancellationToken);
        var unmatched = await _fetch.GetVideosAsync(new Movie { Title = "Unknown", Library = Library() }, TestContext.Current.CancellationToken);

        _tmdb.Asked.Should().BeEmpty();
        homeVideo.Should().BeNull();
        unmatched.Should().BeNull();
    }

    [Fact]
    public async Task A_library_that_prefers_local_metadata_keeps_its_NFO_trailers_first()
    {
        var movie = Shawshank(Library(mode: LocalMetadataMode.Prefer));
        var nfo = new MetadataResult { TmdbId = "278", Videos = [new VideoResult { Key = "nfo1", Name = "Trailer", Site = "YouTube", Type = "Trailer" }] };
        _local.ReadDocumentAsync(movie.Id).Returns(new LocalDocument(nfo, ExternalIdSet.From(), null));

        var videos = await _fetch.GetVideosAsync(movie, TestContext.Current.CancellationToken);

        videos!.Select(video => video.Key).Should().Equal("nfo1", "trailer1", "bts1");
    }

    private sealed class LibraryPass
    {
        public IMediaRepository Media { get; } = Substitute.For<IMediaRepository>();
        public IMetadataFetchService Fetch { get; } = Substitute.For<IMetadataFetchService>();
        public IMetadataMappingService Mapping { get; } = Substitute.For<IMetadataMappingService>();
        public MetadataManager Manager { get; }

        public LibraryPass()
        {
            Manager = new MetadataManager(
                Media, Substitute.For<IActorRepository>(), Substitute.For<IServiceScopeFactory>(), Substitute.For<IClientNotifier>(), Fetch, Mapping,
                Substitute.For<ISystemSettingsRepository>(), Array.Empty<IMetadataProvider>(),
                new NullTaskProgressReporter(), Substitute.For<ILocalMetadataChangeFinder>(), Substitute.For<ISeasonRatingsRefresher>(),
                Substitute.For<Vora.Application.Posters.IOverlaySweepService>(), Substitute.For<Vora.Application.Artwork.IMediaArtworkRepository>(), Substitute.For<Vora.Application.Metadata.Local.ILocalMediaReader>(), NullLogger<MetadataManager>.Instance);
            Media.GetDisplayTitlesByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new Dictionary<Guid, string>());
        }

        public Movie Owns(MediaLibrary library)
        {
            var movie = Shawshank(library);
            Media.GetForVideosSyncAsync(movie.Id).Returns(movie);
            return movie;
        }
    }

    [Fact]
    public async Task The_library_pass_applies_each_titles_answer_and_saves_it()
    {
        var pass = new LibraryPass();
        var library = Library();
        var answered = pass.Owns(library);
        var unanswered = pass.Owns(library);
        pass.Media.GetLinkedVideoOwnerIdsAsync(library.Id).Returns([answered.Id, unanswered.Id]);
        IReadOnlyList<VideoResult> trailers = [new VideoResult { Key = "trailer1", Name = "Official Trailer", Site = "YouTube", Type = "Trailer" }];
        pass.Fetch.GetVideosAsync(Arg.Is<MediaItem>(answered), Arg.Any<CancellationToken>()).Returns(trailers);
        pass.Fetch.GetVideosAsync(Arg.Is<MediaItem>(unanswered), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<VideoResult>?)null);

        await pass.Manager.TriggerLibraryVideosRefreshAsync(library.Id, TestContext.Current.CancellationToken);

        await pass.Mapping.Received(1).ApplyVideosAsync(answered, trailers);
        await pass.Mapping.DidNotReceive().ApplyVideosAsync(Arg.Is<MediaItem>(unanswered), Arg.Any<IReadOnlyList<VideoResult>>());
        await pass.Media.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task The_library_pass_asks_nothing_once_the_library_stops_finding_extras()
    {
        var pass = new LibraryPass();
        var library = Library();
        library.FindExtras = false;
        var movie = pass.Owns(library);
        pass.Media.GetLinkedVideoOwnerIdsAsync(library.Id).Returns([movie.Id]);

        await pass.Manager.TriggerLibraryVideosRefreshAsync(library.Id, TestContext.Current.CancellationToken);

        await pass.Fetch.DidNotReceive().GetVideosAsync(Arg.Any<MediaItem>(), Arg.Any<CancellationToken>());
    }
}
