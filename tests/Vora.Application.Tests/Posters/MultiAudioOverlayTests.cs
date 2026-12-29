using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Posters.Dtos;
using Vora.Application.Posters.Providers;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Posters;

// The Multi-Audio poster tag (issue #307): the badge file, when it is drawn, how
// the poster's cache name reflects it, and which titles the overlay step flags.
public sealed class MultiAudioOverlayTests : IDisposable
{
    private const int Width = 600;
    private const int Height = 900;
    private const string Layout = """[{"type":"multi_audio","xPct":0.05,"yPct":0.05,"widthPct":0.3,"heightPct":0.1}]""";

    private static readonly string BasePath = Path.Combine(AppContext.BaseDirectory, "Assets", "Overlays");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-multi-audio-" + Guid.NewGuid().ToString("N"));
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly IOverlayProvider _provider = Substitute.For<IOverlayProvider>();
    private readonly Vora.Application.Tasks.ITaskQueueManager _queue = Substitute.For<Vora.Application.Tasks.ITaskQueueManager>();
    private readonly IServiceProvider _scoped = Substitute.For<IServiceProvider>();
    private readonly PosterOverlayManager _manager;
    private OverlayMediaDto? _drawn;

    public MultiAudioOverlayTests()
    {
        _media.SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>()).Returns(true);
        Directory.CreateDirectory(_root);
        _media.GetSeriesAudioTracksAsync(Arg.Any<Guid>()).Returns([]);
        _provider.GenerateOverlayAsync(Arg.Do<OverlayMediaDto>(d => _drawn = d), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => $"/api/artwork/custom/{call.Arg<OverlayMediaDto>().Id}_overlay_x.jpg");

        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(_scoped);
        var scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(scope);

        _manager = new PosterOverlayManager(
            _media,
            _templates,
            [_provider],
            Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "custom"), OriginalArtworkCache = Path.Combine(_root, "original") }),
            Substitute.For<IHttpClientFactory>(),
            new NullTaskProgressReporter(),
            Substitute.For<IArtworkThumbnailService>(),
            Substitute.For<ILocalArtworkLocator>(),
            scopes,
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            new PosterOverlayGate(TimeProvider.System, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PosterOverlayGate>.Instance),
            _queue,
            NullLogger<PosterOverlayManager>.Instance);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
        GC.SuppressFinalize(this);
    }

    // --- the badge -----------------------------------------------------------

    [Fact]
    public void A_multi_audio_title_gets_the_badge_file_and_the_badge_ships_with_the_server()
    {
        var path = BadgeResolver.DetermineBadgePath(new OverlayMediaDto { HasMultipleAudio = true }, "multi_audio", BasePath);

        path.Should().Be(Path.Combine(BasePath, "MultiAudio", "MultiAudio.png"));
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public void A_title_with_one_audio_language_gets_no_badge()
    {
        BadgeResolver.DetermineBadgePath(new OverlayMediaDto { HasMultipleAudio = false }, "multi_audio", BasePath).Should().BeNull();
    }

    // --- drawing -------------------------------------------------------------

    private async Task<(string Url, Image<Rgba32> Poster)> RenderAsync(OverlayMediaDto item)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = Path.Combine(_root, "poster.png");
        if (!File.Exists(source))
        {
            using var white = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            await white.SaveAsPngAsync(source, cancellationToken);
        }

        var url = await new LocalImageSharpOverlayProvider(NullLogger<LocalImageSharpOverlayProvider>.Instance)
            .GenerateOverlayAsync(item, source, Layout, _root, cancellationToken);

        return (url, await Image.LoadAsync<Rgba32>(Path.Combine(_root, url["/api/artwork/custom/".Length..]), cancellationToken));
    }

    [Fact]
    public async Task The_tag_is_drawn_on_a_darkened_box_when_the_title_is_multi_audio()
    {
        var (_, poster) = await RenderAsync(new OverlayMediaDto { Id = Guid.NewGuid(), MediaType = "Movie", HasMultipleAudio = true });
        using var drawn = poster;

        poster[(int)(Width * 0.05) + 4, (int)(Height * 0.05) + 4].R.Should().BeLessThan(120);
        poster[Width / 2, Height / 2].R.Should().BeGreaterThan(230);
    }

    [Fact]
    public async Task Nothing_is_drawn_when_the_title_has_one_audio_language()
    {
        var (_, poster) = await RenderAsync(new OverlayMediaDto { Id = Guid.NewGuid(), MediaType = "Movie", HasMultipleAudio = false });
        using var drawn = poster;

        poster[(int)(Width * 0.05) + 4, (int)(Height * 0.05) + 4].R.Should().BeGreaterThan(230);
    }

    [Fact]
    public async Task A_title_that_gains_a_language_is_drawn_under_a_new_file_name_while_every_other_keeps_its_own()
    {
        var id = Guid.NewGuid();
        var (single, poster1) = await RenderAsync(new OverlayMediaDto { Id = id, MediaType = "Movie" });
        poster1.Dispose();
        var (singleAgain, poster2) = await RenderAsync(new OverlayMediaDto { Id = id, MediaType = "Movie", HasMultipleAudio = false });
        poster2.Dispose();
        var (multi, poster3) = await RenderAsync(new OverlayMediaDto { Id = id, MediaType = "Movie", HasMultipleAudio = true });
        poster3.Dispose();

        singleAgain.Should().Be(single);
        multi.Should().NotBe(single);
    }

    [Fact]
    public void A_template_saved_with_the_tag_reads_back_as_an_element_of_that_type()
    {
        JsonSerializer.Deserialize<List<OverlayElementDto>>(Layout, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
            .Should().ContainSingle().Which.Type.Should().Be("multi_audio");
    }

    // --- which titles the overlay step flags --------------------------------

    private Task<OverlayMediaDto> DrawnAsync(MediaItem item, string mediaType, params MediaAudioTrack[][] audioByPart) =>
        DrawnWithAsync(item, mediaType, Layout, audioByPart);

    private async Task<OverlayMediaDto> DrawnWithAsync(MediaItem item, string mediaType, string layout, params MediaAudioTrack[][] audioByPart)
    {
        var poster = Path.Combine(_root, $"{item.Id:N}.jpg");
        File.WriteAllBytes(poster, [1]);
        item.PosterUrl = poster;
        item.OriginalPosterUrl = poster;
        foreach (var tracks in audioByPart)
        {
            item.MediaParts.Add(new MediaPart { FilePath = $"/media/{Guid.NewGuid():N}.mkv", AudioTracks = tracks.ToList() });
        }

        _media.GetForPosterOverlayAsync(item.Id).Returns(item);
        _templates.GetAllTemplatesAsync()
            .Returns(new List<OverlayTemplate> { new() { TargetMediaType = mediaType, ConfigurationJson = layout } });

        _drawn = null;
        await _manager.GenerateOverlaysForMediaAsync(item.Id, TestContext.Current.CancellationToken);

        return _drawn.Should().NotBeNull().And.Subject.As<OverlayMediaDto>();
    }

    private static MediaAudioTrack Track(string language) => new() { Language = language, Codec = "eac3", Channels = 6 };

    [Fact]
    public async Task A_movie_with_english_and_japanese_audio_is_flagged()
    {
        var dto = await DrawnAsync(new Movie { Title = "Film" }, "Movie", [Track("eng"), Track("jpn")]);

        dto.HasMultipleAudio.Should().BeTrue();
    }

    [Fact]
    public async Task A_movie_whose_versions_each_carry_a_different_language_is_flagged()
    {
        var dto = await DrawnAsync(new Movie { Title = "Film" }, "Movie", [Track("eng")], [Track("fra")]);

        dto.HasMultipleAudio.Should().BeTrue();
    }

    [Fact]
    public async Task A_movie_whose_versions_all_carry_the_same_language_is_not_flagged()
    {
        var dto = await DrawnAsync(new Movie { Title = "Film" }, "Movie", [Track("eng")], [Track("eng")]);

        dto.HasMultipleAudio.Should().BeFalse();
    }

    [Fact]
    public async Task An_episode_with_two_languages_is_flagged()
    {
        var dto = await DrawnAsync(new Episode { Title = "Pilot", EpisodeNumber = 1 }, "Episode", [Track("eng"), Track("spa")]);

        dto.HasMultipleAudio.Should().BeTrue();
    }

    [Fact]
    public async Task A_movie_whose_second_language_is_a_commentary_is_not_flagged()
    {
        var dto = await DrawnAsync(new Movie { Title = "Film" }, "Movie", [Track("eng"), new MediaAudioTrack { Language = "fre", Title = "Commentary", Codec = "aac", Channels = 2 }]);

        dto.HasMultipleAudio.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_show_and_a_season_draw_the_tag_when_their_episodes_qualify(bool seriesIsMultiAudio)
    {
        var show = new TvShow { Title = "Show" };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id };
        var episode = Guid.NewGuid();
        List<SeriesAudioTrack> tracks = seriesIsMultiAudio
            ? [new(season.Id, 1, episode, "eng", null), new(season.Id, 1, episode, "jpn", null)]
            : [new(season.Id, 1, episode, "eng", null)];
        _media.GetSeriesAudioTracksAsync(show.Id).Returns(tracks);
        _media.GetSeriesAudioTracksAsync(season.Id).Returns(tracks);

        (await DrawnAsync(show, "TvShow")).HasMultipleAudio.Should().Be(seriesIsMultiAudio);
        (await DrawnAsync(season, "Season")).HasMultipleAudio.Should().Be(seriesIsMultiAudio);
    }

    [Fact]
    public async Task A_dual_language_specials_season_draws_the_tag_on_itself_but_not_on_the_show()
    {
        var show = new TvShow { Title = "Show" };
        var specials = new Season { Title = "Specials", SeasonNumber = 0, TvShowId = show.Id };
        var special = Guid.NewGuid();
        List<SeriesAudioTrack> tracks = [new(specials.Id, 0, special, "eng", null), new(specials.Id, 0, special, "jpn", null), new(Guid.NewGuid(), 1, Guid.NewGuid(), "eng", null)];
        _media.GetSeriesAudioTracksAsync(show.Id).Returns(tracks);
        _media.GetSeriesAudioTracksAsync(specials.Id).Returns(tracks.Take(2).ToList());

        (await DrawnAsync(show, "TvShow")).HasMultipleAudio.Should().BeFalse();
        (await DrawnAsync(specials, "Season")).HasMultipleAudio.Should().BeTrue();
    }

    [Fact]
    public async Task A_show_whose_template_has_no_tag_does_not_read_its_episodes()
    {
        var show = new TvShow { Title = "Show" };

        var dto = await DrawnWithAsync(show, "TvShow", """[{"type":"resolution","previewImage":"/Overlays/MultiAudio/multi_audio.png"}]""");

        dto.HasMultipleAudio.Should().BeFalse();
        await _media.DidNotReceive().GetSeriesAudioTracksAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task The_series_posters_awaiting_a_redraw_are_drawn_and_returned()
    {
        var show = new TvShow { Title = "Show" };
        await DrawnAsync(show, "TvShow");
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);
        _drawn = null;

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeEquivalentTo([show.Id]);
        _drawn.Should().NotBeNull().And.Subject.As<OverlayMediaDto>().Id.Should().Be(show.Id);
    }

    [Fact]
    public async Task An_awaiting_poster_drawn_again_as_it_was_is_not_reported_as_drawn()
    {
        var show = new TvShow { Title = "Show" };
        await DrawnAsync(show, "TvShow");
        show.PosterUrl = $"/api/artwork/custom/{show.Id}_overlay_x.jpg";
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);
        _media.ClearReceivedCalls();

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeEmpty();
        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w => w.MediaItemId == show.Id && w.Drawn.PosterUrl == show.PosterUrl));
    }

    [Fact]
    public async Task An_awaiting_poster_that_changed_while_it_was_drawn_is_not_reported_as_drawn()
    {
        var show = new TvShow { Title = "Show" };
        await DrawnAsync(show, "TvShow");
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);
        _media.SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>()).Returns(false);

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeEmpty();
    }

    [Fact]
    public async Task An_awaiting_poster_whose_artwork_cannot_be_read_is_not_reported_as_drawn()
    {
        var show = new TvShow { Title = "Show", PosterUrl = "/nowhere/poster.jpg", OriginalPosterUrl = "/nowhere/poster.jpg" };
        _media.GetForPosterOverlayAsync(show.Id).Returns(show);
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate> { new() { TargetMediaType = "TvShow", ConfigurationJson = Layout } });
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeEmpty();
        await _media.DidNotReceive().SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>());
    }

    [Fact]
    public async Task A_drawn_poster_writes_only_its_overlay_columns_and_only_over_the_row_it_loaded()
    {
        var movie = new Movie { Title = "Film", LastOverlayGeneratedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) };

        await DrawnAsync(movie, "Movie", [Track("eng")]);

        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w =>
            w.MediaItemId == movie.Id
            && w.Loaded.LastOverlayGeneratedAt == new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)
            && w.Loaded.PosterUrl == movie.PosterUrl
            && w.Drawn.PosterUrl == $"/api/artwork/custom/{movie.Id}_overlay_x.jpg"
            && w.Drawn.LastOverlayGeneratedAt != null));
        await _media.DidNotReceive().UpdateMediaItemAsync(Arg.Any<MediaItem>());
    }

    [Fact]
    public async Task A_season_whose_episodes_changed_while_it_was_drawn_is_left_unstamped_for_the_next_redraw()
    {
        var season = new Season { Title = "Season 1", SeasonNumber = 1 };
        var episode = Guid.NewGuid();
        _media.GetSeriesAudioTracksAsync(season.Id).Returns(
            [new SeriesAudioTrack(season.Id, 1, episode, "eng", null)],
            [new SeriesAudioTrack(season.Id, 1, episode, "eng", null), new SeriesAudioTrack(season.Id, 1, episode, "jpn", null)]);

        (await DrawnAsync(season, "Season")).HasMultipleAudio.Should().BeFalse();

        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w =>
            w.MediaItemId == season.Id && w.Loaded.LastOverlayGeneratedAt != null && w.Drawn.LastOverlayGeneratedAt == null));
        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(season.TvShowId);
    }

    [Fact]
    public async Task A_series_redraw_that_draws_a_verdict_gone_stale_queues_its_show_again_and_reports_the_poster()
    {
        var show = new TvShow { Title = "Show" };
        var season = Guid.NewGuid();
        var episode = Guid.NewGuid();
        await DrawnAsync(show, "TvShow");
        _queue.ClearReceivedCalls();
        _media.GetSeriesAudioTracksAsync(show.Id).Returns(
            [new SeriesAudioTrack(season, 1, episode, "eng", null)],
            [new SeriesAudioTrack(season, 1, episode, "eng", null), new SeriesAudioTrack(season, 1, episode, "jpn", null)]);
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeEquivalentTo([show.Id]);
        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(show.Id);
    }

    [Fact]
    public async Task An_unstamp_that_loses_to_another_write_queues_nothing()
    {
        var season = new Season { Title = "Season 1", SeasonNumber = 1 };
        var episode = Guid.NewGuid();
        _media.GetSeriesAudioTracksAsync(season.Id).Returns(
            [new SeriesAudioTrack(season.Id, 1, episode, "eng", null)],
            [new SeriesAudioTrack(season.Id, 1, episode, "eng", null), new SeriesAudioTrack(season.Id, 1, episode, "jpn", null)]);
        _media.SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w => w.Drawn.LastOverlayGeneratedAt == null)).Returns(false);

        await DrawnAsync(season, "Season");

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task A_season_whose_episodes_held_still_keeps_its_stamp()
    {
        var season = new Season { Title = "Season 1", SeasonNumber = 1 };
        var episode = Guid.NewGuid();
        _media.GetSeriesAudioTracksAsync(season.Id).Returns([new SeriesAudioTrack(season.Id, 1, episode, "eng", null), new SeriesAudioTrack(season.Id, 1, episode, "jpn", null)]);

        (await DrawnAsync(season, "Season")).HasMultipleAudio.Should().BeTrue();

        await _media.Received(1).SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>());
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);
    }

    [Fact]
    public async Task A_series_redraw_during_its_librarys_overlay_pass_is_queued_again_once_the_pass_ends()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = Guid.NewGuid();
        var show = new TvShow { Title = "Show", LibraryId = library };
        await DrawnAsync(show, "TvShow");
        _media.ClearReceivedCalls();
        var passItem = new TvShow { Title = "Other show", LibraryId = library };
        _media.GetItemsPendingOverlayGenerationAsync(library, Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns([new PendingOverlay(passItem.Id, passItem.Title, PosterOverlayState.Of(passItem))]);
        var passDrawing = new TaskCompletionSource();
        var passMayFinish = new TaskCompletionSource();
        var passManager = Substitute.For<IPosterOverlayManager>();
        passManager.GenerateOverlaysForMediaAsync(passItem.Id, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            passDrawing.SetResult();
            await passMayFinish.Task;
            return true;
        });
        _scoped.GetService(typeof(IPosterOverlayManager)).Returns(passManager);
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, library, IsShow: true)]);

        _queue.ClearReceivedCalls();

        var pass = _manager.RunLibraryOverlaySyncAsync(library, cancellationToken);
        await passDrawing.Task.WaitAsync(cancellationToken);

        (await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, cancellationToken)).Should().BeEmpty();
        await _media.DidNotReceive().GetForPosterOverlayAsync(show.Id);
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateSeriesOverlaysAwaitingMultiAudio(default);

        passMayFinish.SetResult();
        await pass;

        _queue.Received(1).QueueGenerateSeriesOverlaysAwaitingMultiAudio(show.Id);
        (await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, cancellationToken)).Should().BeEquivalentTo([show.Id]);
    }

    [Fact]
    public async Task A_queued_overlay_pass_for_a_library_being_drawn_is_queued_again_once_that_pass_ends()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate> { new() { TargetMediaType = "TvShow", ConfigurationJson = Layout, UpdatedAt = DateTime.UtcNow } });
        var passItem = new TvShow { Title = "Other show", LibraryId = library };
        _media.GetItemsPendingOverlayGenerationAsync(library, Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns([new PendingOverlay(passItem.Id, passItem.Title, PosterOverlayState.Of(passItem))]);
        var passDrawing = new TaskCompletionSource();
        var passMayFinish = new TaskCompletionSource();
        var passManager = Substitute.For<IPosterOverlayManager>();
        passManager.GenerateOverlaysForMediaAsync(passItem.Id, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            passDrawing.TrySetResult();
            await passMayFinish.Task;
            return true;
        });
        _scoped.GetService(typeof(IPosterOverlayManager)).Returns(passManager);

        var pass = _manager.RunLibraryOverlaySyncAsync(library, cancellationToken);
        await passDrawing.Task.WaitAsync(cancellationToken);

        (await _manager.RunQueuedLibraryOverlaySyncAsync(library, cancellationToken)).Should().BeTrue();
        await passManager.Received(1).GenerateOverlaysForMediaAsync(passItem.Id, Arg.Any<CancellationToken>());
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);

        passMayFinish.SetResult();
        await pass;

        _queue.Received(1).QueueGenerateLibraryPosterOverlays(library);
    }

    [Fact]
    public async Task A_series_redraw_of_another_library_does_not_wait_for_an_overlay_pass()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var show = new TvShow { Title = "Show", LibraryId = Guid.NewGuid() };
        await DrawnAsync(show, "TvShow");
        var busyLibrary = Guid.NewGuid();
        var passItem = new TvShow { Title = "Other show", LibraryId = busyLibrary };
        _media.GetItemsPendingOverlayGenerationAsync(busyLibrary, Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns([new PendingOverlay(passItem.Id, passItem.Title, PosterOverlayState.Of(passItem))]);
        var passDrawing = new TaskCompletionSource();
        var passMayFinish = new TaskCompletionSource();
        var passManager = Substitute.For<IPosterOverlayManager>();
        passManager.GenerateOverlaysForMediaAsync(passItem.Id, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            passDrawing.SetResult();
            await passMayFinish.Task;
            return true;
        });
        _scoped.GetService(typeof(IPosterOverlayManager)).Returns(passManager);
        _media.GetSeriesPostersAwaitingOverlayAsync(show.Id).Returns([new SeriesPoster(show.Id, show.LibraryId, IsShow: true)]);

        var pass = _manager.RunLibraryOverlaySyncAsync(busyLibrary, cancellationToken);
        await passDrawing.Task.WaitAsync(cancellationToken);

        (await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(show.Id, cancellationToken).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)).Should().BeEquivalentTo([show.Id]);

        passMayFinish.SetResult();
        await pass;
    }

    [Fact]
    public async Task Awaiting_posters_on_a_canvas_without_the_tag_are_left_for_the_library_pass()
    {
        var showId = Guid.NewGuid();
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "TvShow", ConfigurationJson = Layout },
            new() { TargetMediaType = "Season", ConfigurationJson = """[{"type":"resolution"}]""" },
        });
        _media.GetSeriesPostersAwaitingOverlayAsync(showId).Returns([new SeriesPoster(Guid.NewGuid(), library, IsShow: false)]);

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(showId, TestContext.Current.CancellationToken);

        drawn.Should().BeEmpty();
        await _media.DidNotReceive().GetForPosterOverlayAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_template_kept_for_every_library_as_an_empty_target_draws_the_tag_on_awaiting_posters()
    {
        var library = Guid.NewGuid();
        var season = new Season { Title = "Season 1", SeasonNumber = 1, LibraryId = library };
        var poster = Path.Combine(_root, $"{season.Id:N}.jpg");
        File.WriteAllBytes(poster, [1]);
        season.PosterUrl = poster;
        season.OriginalPosterUrl = poster;
        _media.GetForPosterOverlayAsync(season.Id).Returns(season);
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "Season", TargetLibraryId = Guid.Empty, ConfigurationJson = Layout },
            new() { TargetMediaType = "Season", TargetLibraryId = Guid.NewGuid(), ConfigurationJson = """[{"type":"resolution"}]""" },
        });
        _media.GetSeriesPostersAwaitingOverlayAsync(season.TvShowId).Returns([new SeriesPoster(season.Id, library, IsShow: false)]);

        var drawn = await _manager.GenerateSeriesOverlaysAwaitingMultiAudioAsync(season.TvShowId, TestContext.Current.CancellationToken);

        drawn.Should().BeEquivalentTo([season.Id]);
    }
}
