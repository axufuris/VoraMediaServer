using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Posters;

public sealed class PosterOverlaySourceTests : IDisposable
{
    private const string Layout = """[{"type":"resolution"}]""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-overlay-source-" + Guid.NewGuid().ToString("N"));
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly IOverlayProvider _provider = Substitute.For<IOverlayProvider>();
    private readonly ILocalArtworkLocator _localArtwork = Substitute.For<ILocalArtworkLocator>();
    private readonly IHttpClientFactory _httpClients = Substitute.For<IHttpClientFactory>();
    private readonly Vora.Application.Tasks.ITaskQueueManager _taskQueue = Substitute.For<Vora.Application.Tasks.ITaskQueueManager>();
    private readonly Timers _timers = new();
    private readonly Guid _library = Guid.NewGuid();
    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private readonly PosterOverlayManager _manager;
    private readonly List<PosterOverlayWrite> _written = [];

    public PosterOverlaySourceTests()
    {
        _media.SetPosterOverlayAsync(Arg.Do<PosterOverlayWrite>(_written.Add)).Returns(true);
        Directory.CreateDirectory(_root);
        _templates.GetAllTemplatesAsync()
            .Returns(new List<OverlayTemplate> { new() { TargetMediaType = "Movie", ConfigurationJson = Layout } });

        _manager = Manager(new MemoryCache(new MemoryCacheOptions()));
    }

    private PosterOverlayManager Manager(IMemoryCache cache) => new(
        _media,
        _templates,
        [_provider],
        Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "custom"), OriginalArtworkCache = Path.Combine(_root, "original") }),
        _httpClients,
        new NullTaskProgressReporter(),
        Substitute.For<IArtworkThumbnailService>(),
        _localArtwork,
        Substitute.For<IServiceScopeFactory>(),
        cache,
        new PosterOverlayGate(_timers, new ServiceCollection().AddSingleton(_taskQueue).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PosterOverlayGate>.Instance),
        _taskQueue,
        NullLogger<PosterOverlayManager>.Instance);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (Movie Movie, string Address, string File) MovieWithLocalPoster()
    {
        var movie = new Movie { Title = "Alien" };
        var file = Path.Combine(_root, "poster.jpg");
        File.WriteAllBytes(file, [1]);
        var address = $"{LocalArtworkAddress.Prefix}{movie.Id}/poster.jpg?v=1";
        movie.PosterUrl = movie.OriginalPosterUrl = address;
        _media.GetForPosterOverlayAsync(movie.Id).Returns(movie);
        _localArtwork.LocateAsync(address).Returns(new LocalArtworkFile(file, false));
        return (movie, address, file);
    }

    [Fact]
    public async Task A_local_poster_is_drawn_on_from_the_media_folder_and_shown_as_the_finished_overlay()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("/api/artwork/custom/alien_overlay_1.jpg");

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        var written = _written.Should().ContainSingle().Subject;
        written.Drawn.PosterUrl.Should().Be("/api/artwork/custom/alien_overlay_1.jpg");
        written.Drawn.LastOverlayGeneratedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task When_there_is_nothing_to_draw_the_poster_keeps_its_address_and_never_becomes_a_path_on_disk()
    {
        var (movie, address, file) = MovieWithLocalPoster();
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(file);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.PosterUrl.Should().Be(address);
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/w500/AbC123xyz.jpg", "tporiginalAbC123xyz.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/8ZTVqvKDQ8emSGUEMjsS4yHAwrp.jpg", "tporiginal8ZTVqvKDQ8emSGUEMjsS4yHAwrp.jpg")]
    public async Task A_poster_already_cached_is_drawn_on_without_being_downloaded_again(string posterUrl, string cachedName)
    {
        var movie = new Movie { Title = "Alien", PosterUrl = posterUrl, OriginalPosterUrl = posterUrl };
        _media.GetForPosterOverlayAsync(movie.Id).Returns(movie);
        var cached = Path.Combine(_root, "original", cachedName);
        File.WriteAllBytes(cached, [1]);
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), cached, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("/api/artwork/custom/alien_overlay_1.jpg");

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.PosterUrl.Should().Be("/api/artwork/custom/alien_overlay_1.jpg");
        _httpClients.DidNotReceive().CreateClient(Arg.Any<string>());
    }

    [Fact]
    public async Task A_poster_address_that_climbs_out_of_the_artwork_folder_is_not_read()
    {
        File.WriteAllBytes(Path.Combine(_root, "secret_overlay_1.jpg"), [1]);
        var address = @"/api/artwork/custom/..\secret_overlay_1.jpg";
        var movie = new Movie { Title = "Alien", PosterUrl = address, OriginalPosterUrl = address };
        _media.GetForPosterOverlayAsync(movie.Id).Returns(movie);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().BeEmpty();
        await _provider.DidNotReceive().GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_local_poster_that_has_gone_from_disk_is_left_as_it_is()
    {
        var (movie, address, _) = MovieWithLocalPoster();
        _localArtwork.LocateAsync(address).Returns(LocalArtworkFile.None);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().BeEmpty();
        await _provider.DidNotReceive().GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private sealed class Artwork(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return respond(cancellationToken);
        }
    }

    private Artwork Serving(Func<CancellationToken, Task<HttpResponseMessage>> respond)
    {
        var artwork = new Artwork(respond);
        _httpClients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(artwork, disposeHandler: false));
        return artwork;
    }

    private static Task<HttpResponseMessage> Fails(CancellationToken _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));

    private static Task<HttpResponseMessage> Downloads(CancellationToken _) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });

    private Movie MovieWithRemotePoster()
    {
        const string posterUrl = "https://image.tmdb.org/t/p/w500/Unreachable.jpg";
        var movie = new Movie { Title = "Alien", PosterUrl = posterUrl, OriginalPosterUrl = posterUrl, LibraryId = _library };
        _media.GetForPosterOverlayAsync(movie.Id).Returns(movie);
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("/api/artwork/custom/alien_overlay_1.jpg");
        return movie;
    }

    private sealed class Timers : TimeProvider
    {
        public List<Timer> Created { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(() => callback(state), dueTime);
            Created.Add(timer);
            return timer;
        }

        public sealed class Timer(Action fire, TimeSpan dueTime) : ITimer
        {
            public TimeSpan DueTime { get; } = dueTime;
            public void Fire() => fire();
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private void LibraryPassQueued(int times) =>
        _taskQueue.Received(times).QueueGenerateLibraryPosterOverlays(_library, Arg.Any<string?>());

    [Fact]
    public async Task A_poster_the_artwork_server_could_not_serve_for_now_is_drawn_again_once_the_failed_download_is_forgotten()
    {
        var movie = MovieWithRemotePoster();
        movie.LastOverlayGeneratedAt = Drawn;
        var artwork = Serving(Fails);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt.Should().BeNull();
        var retry = _timers.Created.Should().ContainSingle().Subject;
        retry.DueTime.Should().BeGreaterThan(TimeSpan.FromHours(1));
        LibraryPassQueued(0);

        retry.Fire();

        LibraryPassQueued(1);
        artwork.Requests.Should().Be(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task A_poster_the_artwork_server_no_longer_has_is_not_tried_again_by_itself(HttpStatusCode status)
    {
        var movie = MovieWithRemotePoster();
        movie.LastOverlayGeneratedAt = Drawn;
        Serving(_ => Task.FromResult(new HttpResponseMessage(status)));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt.Should().BeNull();
        _timers.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task A_local_poster_gone_from_the_media_folder_is_not_tried_again_by_itself()
    {
        var (movie, address, _) = MovieWithLocalPoster();
        movie.LastOverlayGeneratedAt = Drawn;
        _localArtwork.LocateAsync(address).Returns(LocalArtworkFile.None);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt.Should().BeNull();
        _timers.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task A_local_poster_whose_folder_is_offline_is_drawn_again_later()
    {
        var (movie, address, _) = MovieWithLocalPoster();
        movie.LibraryId = _library;
        movie.LastOverlayGeneratedAt = Drawn;
        _localArtwork.LocateAsync(address).Returns(new LocalArtworkFile(null, FolderOffline: true));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt.Should().BeNull();
        _timers.Created.Should().ContainSingle().Which.Fire();
        LibraryPassQueued(1);
    }

    [Fact]
    public async Task A_saved_copy_that_is_not_an_image_is_thrown_away_and_downloaded_again_next_time()
    {
        var movie = MovieWithRemotePoster();
        var cached = Path.Combine(_root, "original", PosterOverlayManager.OriginalArtworkCacheFileName(movie.OriginalPosterUrl ?? "") ?? "unnamed");
        File.WriteAllBytes(cached, [1]);
        var drawable = false;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), cached, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => drawable ? Task.FromResult("/api/artwork/custom/alien_overlay_1.jpg") : Task.FromException<string>(new InvalidImageContentException("not an image")));
        var artwork = Serving(Downloads);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        File.Exists(cached).Should().BeFalse();
        artwork.Requests.Should().Be(0);
        _timers.Created.Should().ContainSingle();

        drawable = true;
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(1);
        File.Exists(cached).Should().BeTrue();
        _written.Should().ContainSingle().Which.Drawn.PosterUrl.Should().Be("/api/artwork/custom/alien_overlay_1.jpg");
    }

    [Fact]
    public async Task A_saved_copy_that_reads_as_an_image_is_kept_when_the_drawing_fails_on_something_else()
    {
        var movie = MovieWithRemotePoster();
        var cached = Path.Combine(_root, "original", PosterOverlayManager.OriginalArtworkCacheFileName(movie.OriginalPosterUrl ?? "") ?? "unnamed");
        using (var image = new Image<Rgba32>(4, 6))
        {
            await image.SaveAsPngAsync(cached, TestContext.Current.CancellationToken);
        }
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), cached, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidImageContentException("a badge is not an image")));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        File.Exists(cached).Should().BeTrue();
        _timers.Created.Should().ContainSingle();
    }

    [Fact]
    public async Task A_local_poster_that_is_not_an_image_is_never_deleted()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        movie.LibraryId = _library;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidImageContentException("not an image")));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        File.Exists(file).Should().BeTrue();
        _timers.Created.Should().ContainSingle();
    }

    [Fact]
    public async Task A_poster_whose_drawing_failed_is_drawn_again_later()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        movie.LibraryId = _library;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new IOException("the canvas was locked")));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _timers.Created.Should().ContainSingle().Which.Fire();
        LibraryPassQueued(1);
    }

    [Fact]
    public async Task A_poster_that_keeps_failing_stops_asking_for_passes_of_its_own_after_three_tries()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        movie.LibraryId = _library;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidOperationException("the drawing failed")));

        for (var tries = 1; tries <= 3; tries++)
        {
            await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
            _timers.Created.Should().HaveCount(tries);
            _timers.Created[^1].Fire();
        }
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _timers.Created.Should().HaveCount(3);
        LibraryPassQueued(3);
    }

    [Fact]
    public async Task A_poster_drawn_after_failing_for_now_starts_its_tries_over()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        movie.LibraryId = _library;
        var failing = true;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => failing ? Task.FromException<string>(new InvalidOperationException("the drawing failed")) : Task.FromResult("/api/artwork/custom/alien_overlay_1.jpg"));
        for (var tries = 1; tries <= 3; tries++)
        {
            await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
            _timers.Created[^1].Fire();
        }

        failing = false;
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
        failing = true;
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _timers.Created.Should().HaveCount(4);
    }

    [Fact]
    public async Task A_poster_that_failed_to_download_is_not_asked_for_again_within_the_hour()
    {
        var movie = MovieWithRemotePoster();
        var artwork = Serving(Fails);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(1);
        _written.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_download_is_remembered_by_the_servers_cache_and_not_by_the_class()
    {
        var movie = MovieWithRemotePoster();
        var artwork = Serving(Fails);
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        await Manager(new MemoryCache(new MemoryCacheOptions())).GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(2);
    }

    [Fact]
    public async Task A_poster_whose_download_was_cancelled_is_asked_for_again_next_time()
    {
        var movie = MovieWithRemotePoster();
        using var cancelled = new CancellationTokenSource();
        Serving(_ =>
        {
            cancelled.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(cancelled.Token);
        });

        var cancelledRun = () => _manager.GenerateOverlaysForMediaAsync(movie.Id, cancelled.Token);
        await cancelledRun.Should().ThrowAsync<OperationCanceledException>();

        var artwork = Serving(Downloads);
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(1);
        _written.Should().ContainSingle().Which.Drawn.PosterUrl.Should().Be("/api/artwork/custom/alien_overlay_1.jpg");
    }

    [Fact]
    public async Task A_download_cancelled_as_it_arrives_leaves_nothing_in_the_cache_and_the_next_one_is_kept_whole()
    {
        var movie = MovieWithRemotePoster();
        var cache = Path.Combine(_root, "original");
        using var cancelled = new CancellationTokenSource();
        Serving(_ =>
        {
            cancelled.Cancel();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        });

        var cancelledRun = () => _manager.GenerateOverlaysForMediaAsync(movie.Id, cancelled.Token);
        await cancelledRun.Should().ThrowAsync<OperationCanceledException>();
        Directory.GetFiles(cache).Should().BeEmpty();

        Serving(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        var kept = Directory.GetFiles(cache).Should().ContainSingle().Subject;
        Path.GetFileName(kept).Should().Be(PosterOverlayManager.OriginalArtworkCacheFileName(movie.OriginalPosterUrl ?? ""));
        File.ReadAllBytes(kept).Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData(1, "1 hour")]
    [InlineData(2, "2 hours")]
    [InlineData(0.5, "30 minutes")]
    public void A_retry_delay_reads_as_words(double hours, string words) =>
        PosterOverlayManager.InWords(TimeSpan.FromHours(hours)).Should().Be(words);

    [Fact]
    public async Task A_download_that_timed_out_counts_as_a_failure()
    {
        var movie = MovieWithRemotePoster();
        var artwork = Serving(_ => Task.FromException<HttpResponseMessage>(new TaskCanceledException("timed out")));

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(1);
    }

    [Fact]
    public async Task A_download_that_could_not_be_saved_is_asked_for_again_next_time()
    {
        var movie = MovieWithRemotePoster();
        var cache = Path.Combine(_root, "original");
        Directory.CreateDirectory(Path.Combine(cache, PosterOverlayManager.OriginalArtworkCacheFileName(movie.OriginalPosterUrl ?? "") ?? "unnamed"));
        var artwork = Serving(Downloads);

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);
        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        artwork.Requests.Should().Be(2);
        Directory.GetFiles(cache).Should().BeEmpty();
        _written.Should().BeEmpty();
    }

    [Fact]
    public async Task A_template_edited_while_a_poster_is_drawn_leaves_that_poster_older_than_the_edit()
    {
        var (movie, _, file) = MovieWithLocalPoster();
        var editedAt = DateTime.MinValue;
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), file, Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await Task.Delay(20);
                editedAt = DateTime.UtcNow;
                await Task.Delay(20);
                return "/api/artwork/custom/alien_overlay_1.jpg";
            });

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt.Should().BeBefore(editedAt);
    }

    [Fact]
    public async Task A_draw_takes_its_stamp_before_it_reads_the_templates_and_the_title()
    {
        var (movie, _, _) = MovieWithLocalPoster();
        var readAt = new List<DateTime>();
        _templates.GetAllTemplatesAsync().Returns(_ =>
        {
            readAt.Add(DateTime.UtcNow);
            return new List<OverlayTemplate> { new() { TargetMediaType = "Movie", ConfigurationJson = Layout } };
        });
        _media.GetForPosterOverlayAsync(movie.Id).Returns(_ =>
        {
            readAt.Add(DateTime.UtcNow);
            return movie;
        });
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Layout, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("/api/artwork/custom/alien_overlay_1.jpg");

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        readAt.Should().HaveCount(2);
        var stamp = _written.Should().ContainSingle().Which.Drawn.LastOverlayGeneratedAt;
        readAt.Should().OnlyContain(read => stamp <= read);
    }

    [Fact]
    public async Task A_title_in_media_trash_is_not_drawn()
    {
        var (movie, _, _) = MovieWithLocalPoster();
        movie.MissingSince = DateTime.UtcNow;

        await _manager.GenerateOverlaysForMediaAsync(movie.Id, TestContext.Current.CancellationToken);

        _written.Should().BeEmpty();
        await _provider.DidNotReceive().GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
