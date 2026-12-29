using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Posters.Providers;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresOverlayAddressTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Drawn = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
    private const string Original = "https://image.tmdb.org/t/p/w500/heat.jpg";
    private const int OlderLayout = 7;
    private const int OlderTagRules = 1200;
    private const int Current = 1201;

    private async Task<MediaLibrary> FreshLibraryAsync(CancellationToken cancellationToken, params OverlayTemplate[] templates)
    {
        await using var db = database.NewContext();
        await db.MediaItems.ExecuteDeleteAsync(cancellationToken);
        await db.OverlayTemplates.ExecuteDeleteAsync(cancellationToken);
        var library = new MediaLibrary { Name = "Movies " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        db.Add(library);
        foreach (var template in templates)
        {
            template.TargetLibraryId = library.Id;
            db.Add(template);
        }
        await db.SaveChangesAsync(cancellationToken);
        return library;
    }

    private async Task<Movie> MovieAsync(MediaLibrary library, string? posterUrl, DateTime? stamp, int? layout, CancellationToken cancellationToken, string original = Original)
    {
        var movie = new Movie { Title = "Heat", LibraryId = library.Id, PosterUrl = posterUrl, OriginalPosterUrl = original, LastOverlayGeneratedAt = stamp, OverlayLayoutVersion = layout };
        await using var db = database.NewContext();
        db.Add(movie);
        await db.SaveChangesAsync(cancellationToken);
        return movie;
    }

    private async Task<T> UseAsync<T>(Func<MediaRepository, Task<T>> use)
    {
        await using var db = database.NewContext();
        return await use(new MediaRepository(NullLogger<MediaRepository>.Instance, db));
    }

    private async Task LayoutAsync(Guid id, int layout, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        await db.MediaItems.Where(m => m.Id == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, (int?)layout), cancellationToken);
    }

    private async Task<(DateTime? Stamp, int? Layout, string? PosterUrl)> RowAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        var row = await db.MediaItems.AsNoTracking().Where(m => m.Id == id)
            .Select(m => new { m.LastOverlayGeneratedAt, m.OverlayLayoutVersion, m.PosterUrl }).SingleAsync(cancellationToken);
        return (row.LastOverlayGeneratedAt, row.OverlayLayoutVersion, row.PosterUrl);
    }

    public static TheoryData<string, bool> CustomArtworkAddresses => new()
    {
        { "media_1_poster.jpg", false },
        { "1-overlay-x.jpg", false },
        { "1_overlayx.jpg", false },
        { "1%overlay%.jpg", false },
        { "1_overlay_x.jpg", true },
    };

    [Theory]
    [MemberData(nameof(CustomArtworkAddresses))]
    public async Task Only_an_overlay_file_name_under_the_custom_prefix_counts_as_an_overlay_in_every_query(string fileName, bool isOverlay)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken);
        var address = OverlayAddress.Prefix + fileName;
        var stamped = await MovieAsync(library, address, Drawn, OlderTagRules, cancellationToken);
        var unstamped = await MovieAsync(library, address, null, OlderLayout, cancellationToken);

        (await UseAsync(r => r.AnyItemHasOverlayAppliedAsync(library.Id))).Should().Be(isOverlay);
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();
        await LayoutAsync(stamped.Id, Current, cancellationToken);
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
        (await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(library.Id, new Dictionary<string, DateTime>(), Current)))
            .Select(m => m.Id).Should().BeEquivalentTo(isOverlay ? new[] { stamped.Id, unstamped.Id } : Array.Empty<Guid>());

        await UseAsync(async r => { await r.MarkOverlaysStaleAsync(library.Id, ["Movie"]); return true; });
        (await RowAsync(unstamped.Id, cancellationToken)).Layout.Should().Be(isOverlay ? PosterOverlayState.MarkedStaleLayoutVersion : OlderLayout);

        await UseAsync(async r => { await r.ClearPlainOverlayStampsAsync(library.Id, []); return true; });
        (await RowAsync(stamped.Id, cancellationToken)).Stamp.Should().Be(isOverlay ? Drawn : (DateTime?)null);
    }

    [Fact]
    public async Task A_stamped_plain_poster_from_an_older_drawing_asks_for_one_pass_and_the_pass_clears_its_stamp()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken,
            new OverlayTemplate { Name = "Shows", TargetMediaType = "TvShow", ConfigurationJson = """[{"type":"resolution"}]""" });
        var plain = await MovieAsync(library, Original, Drawn, OlderLayout, cancellationToken);
        var beforeLayouts = await MovieAsync(library, Original, Drawn, null, cancellationToken);

        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();

        await RunPassAsync(library, cancellationToken);

        (await RowAsync(plain.Id, cancellationToken)).Stamp.Should().BeNull();
        (await RowAsync(beforeLayouts.Id, cancellationToken)).Stamp.Should().BeNull();
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
    }

    public static TheoryData<string> MovieLayouts => new() { "", """[{"type":"resolution"}]""", """[{"type":"multi_audio"}]""" };

    [Theory]
    [MemberData(nameof(MovieLayouts))]
    public async Task A_stamped_plain_poster_from_older_tag_rules_of_the_same_drawing_asks_for_one_pass_and_not_after_it(string movieLayout)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = movieLayout.Length == 0
            ? await FreshLibraryAsync(cancellationToken)
            : await FreshLibraryAsync(cancellationToken, new OverlayTemplate { Name = "Movies", TargetMediaType = "Movie", ConfigurationJson = movieLayout });
        var folder = Directory.CreateTempSubdirectory("vora-plain-poster-").FullName;
        try
        {
            var poster = Path.Combine(folder, "heat.jpg");
            using (var image = new Image<Rgba32>(200, 300))
            {
                await image.SaveAsJpegAsync(poster, cancellationToken);
            }
            await MovieAsync(library, poster, Drawn, OlderTagRules, cancellationToken, original: poster);
            await MovieAsync(library, poster, Drawn, 12, cancellationToken, original: poster);

            (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();

            await RunPassAsync(library, cancellationToken);

            (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Stored_artwork_addresses_are_read_for_the_titles_named()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken);
        var overlay = $"{OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg";
        var named = await MovieAsync(library, overlay, Drawn, Current, cancellationToken);
        var withoutPoster = await MovieAsync(library, null, null, null, cancellationToken);
        await MovieAsync(library, Original, null, null, cancellationToken);

        (await UseAsync(r => r.GetArtworkAddressesAsync([named.Id, withoutPoster.Id]))).Should().BeEquivalentTo([overlay]);
    }

    [Fact]
    public async Task Stored_provider_posters_are_read_without_uploads_backdrops_or_other_titles()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken);
        var named = await MovieAsync(library, Original, null, null, cancellationToken);
        var other = await MovieAsync(library, Original, null, null, cancellationToken);
        await using (var db = database.NewContext())
        {
            db.AddRange(
                new MediaArtwork { MediaItemId = named.Id, Url = "https://artworks.thetvdb.com/poster.jpg", Kind = ArtworkKind.Poster, ProviderId = "tvdb_artwork" },
                new MediaArtwork { MediaItemId = named.Id, Url = "https://artworks.thetvdb.com/backdrop.jpg", Kind = ArtworkKind.Backdrop, ProviderId = "tvdb_artwork" },
                new MediaArtwork { MediaItemId = named.Id, Url = "/api/artwork/custom/upload.jpg", Kind = ArtworkKind.Poster, ProviderId = "upload", IsUserUploaded = true },
                new MediaArtwork { MediaItemId = other.Id, Url = "https://artworks.thetvdb.com/other.jpg", Kind = ArtworkKind.Poster, ProviderId = "tvdb_artwork" });
            await db.SaveChangesAsync(cancellationToken);
        }

        await using var read = database.NewContext();
        (await new MediaArtworkRepository(read).GetProviderPosterUrlsAsync([named.Id]))
            .Should().Equal((named.Id, "https://artworks.thetvdb.com/poster.jpg"));
    }

    [Fact]
    public async Task An_overlay_from_an_older_layout_left_without_a_template_asks_for_one_pass_and_not_after_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken,
            new OverlayTemplate { Name = "Shows", TargetMediaType = "TvShow", ConfigurationJson = """[{"type":"resolution"}]""" });
        var overlaid = await MovieAsync(library, $"{OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg", Drawn, OlderLayout, cancellationToken);

        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();

        await RunPassAsync(library, cancellationToken);

        var row = await RowAsync(overlaid.Id, cancellationToken);
        row.PosterUrl.Should().Be(Original);
        row.Stamp.Should().BeNull();
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
    }

    public static TheoryData<string> LayoutsThatDrawNothing => new() { "[]", " ", "{not json", """{"type":"resolution"}""" };

    [Theory]
    [MemberData(nameof(LayoutsThatDrawNothing))]
    public async Task Posters_of_a_template_that_draws_nothing_ask_for_one_pass_and_not_after_it(string layout)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken, new OverlayTemplate { Name = "Movies", TargetMediaType = "Movie", ConfigurationJson = layout });
        var plain = await MovieAsync(library, Original, Drawn, OlderLayout, cancellationToken);
        var overlaid = await MovieAsync(library, $"{OverlayAddress.Prefix}{Guid.NewGuid()}_overlay_1.jpg", Drawn, OlderLayout, cancellationToken);

        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();

        await RunPassAsync(library, cancellationToken);

        (await RowAsync(plain.Id, cancellationToken)).Stamp.Should().BeNull();
        (await RowAsync(overlaid.Id, cancellationToken)).PosterUrl.Should().Be(Original);
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
    }

    [Fact]
    public async Task Posters_whose_source_cannot_be_read_ask_for_one_pass_and_not_after_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken,
            new OverlayTemplate { Name = "Movies", TargetMediaType = "Movie", ConfigurationJson = """[{"type":"resolution"}]""" });
        var localPoster = Vora.Application.Artwork.LocalArtworkAddress.Build(Guid.NewGuid(), "/movies/Heat (1995)/poster.jpg");
        var missingLocal = await MovieAsync(library, localPoster, Drawn, OlderLayout, cancellationToken, original: localPoster);
        var deletedFile = Path.Combine(Path.GetTempPath(), $"vora-deleted-{Guid.NewGuid():N}.jpg");
        var missingFile = await MovieAsync(library, deletedFile, Drawn, OlderLayout, cancellationToken, original: deletedFile);
        var deletedOverlay = $"{OverlayAddress.Prefix}{Guid.NewGuid()}_overlay_gone.jpg";
        var overlaidOverAGoneOverlay = await MovieAsync(library, $"{OverlayAddress.Prefix}{Guid.NewGuid()}_overlay_1.jpg", Drawn, OlderLayout, cancellationToken, original: deletedOverlay);

        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();

        await RunPassAsync(library, cancellationToken);

        (await RowAsync(missingLocal.Id, cancellationToken)).Stamp.Should().BeNull();
        (await RowAsync(missingFile.Id, cancellationToken)).Stamp.Should().BeNull();
        (await RowAsync(overlaidOverAGoneOverlay.Id, cancellationToken)).Stamp.Should().BeNull();
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
    }

    [Fact]
    public async Task Seasons_and_episodes_holding_another_titles_overlay_are_put_back_on_their_own_poster_once_and_left_for_the_startup_check_to_redraw()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        await FreshLibraryAsync(cancellationToken);
        var library = new MediaLibrary { Name = "Shows " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Dark", LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var showOverlay = $"{OverlayAddress.Prefix}{show.Id}_overlay_1.jpg";
        show.PosterUrl = showOverlay;
        show.OriginalPosterUrl = Original;
        var onTheShowsOverlay = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, PosterUrl = showOverlay, OriginalPosterUrl = showOverlay, LastOverlayGeneratedAt = Drawn };
        var drawnOverItsOwn = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = library.Id, PosterUrl = showOverlay, OriginalPosterUrl = "https://image.tmdb.org/t/p/w500/s2.jpg" };
        var ownOverlay = new Season { Title = "Season 3", SeasonNumber = 3, TvShowId = show.Id, LibraryId = library.Id, OriginalPosterUrl = "https://image.tmdb.org/t/p/w500/s3.jpg", LastOverlayGeneratedAt = Drawn };
        ownOverlay.PosterUrl = $"{OverlayAddress.Prefix}{ownOverlay.Id}_overlay_1.jpg";
        var episode = new Episode { Title = "Secrets", EpisodeNumber = 1, SeasonId = ownOverlay.Id, LibraryId = library.Id, PosterUrl = showOverlay, OriginalPosterUrl = "https://image.tmdb.org/t/p/w500/still.jpg", LastOverlayGeneratedAt = Drawn };
        var movie = new Movie { Title = "Heat", LibraryId = library.Id, PosterUrl = showOverlay, OriginalPosterUrl = Original, LastOverlayGeneratedAt = Drawn };
        foreach (var item in new MediaItem[] { show, onTheShowsOverlay, drawnOverItsOwn, ownOverlay, episode, movie }) item.OverlayLayoutVersion = Current;
        await using (var db = database.NewContext())
        {
            db.AddRange(library, show, onTheShowsOverlay, drawnOverItsOwn, ownOverlay, episode, movie);
            await db.SaveChangesAsync(cancellationToken);
        }
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();

        (await UseAsync(r => r.ForgetOverlaysOfOtherTitlesAsync())).Should().Be(3);
        (await UseAsync(r => r.ForgetOverlaysOfOtherTitlesAsync())).Should().Be(0);

        await using var read = database.NewContext();
        var rows = await read.MediaItems.AsNoTracking()
            .Select(m => new { m.Id, m.PosterUrl, m.OriginalPosterUrl, m.LastOverlayGeneratedAt, m.OverlayLayoutVersion })
            .ToDictionaryAsync(m => m.Id, cancellationToken);
        rows[onTheShowsOverlay.Id].Should().BeEquivalentTo(new { PosterUrl = (string?)null, OriginalPosterUrl = (string?)null, LastOverlayGeneratedAt = (DateTime?)Drawn, OverlayLayoutVersion = (int?)null });
        rows[drawnOverItsOwn.Id].Should().BeEquivalentTo(new { PosterUrl = "https://image.tmdb.org/t/p/w500/s2.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/w500/s2.jpg", OverlayLayoutVersion = (int?)null });
        rows[drawnOverItsOwn.Id].LastOverlayGeneratedAt.Should().NotBeNull();
        rows[episode.Id].Should().BeEquivalentTo(new { PosterUrl = "https://image.tmdb.org/t/p/w500/still.jpg", LastOverlayGeneratedAt = (DateTime?)Drawn, OverlayLayoutVersion = (int?)null });
        rows[ownOverlay.Id].Should().BeEquivalentTo(new { ownOverlay.PosterUrl, LastOverlayGeneratedAt = (DateTime?)Drawn, OverlayLayoutVersion = (int?)Current });
        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeTrue();
        rows[show.Id].PosterUrl.Should().Be(showOverlay);
        rows[movie.Id].PosterUrl.Should().Be(showOverlay);
    }

    [Fact]
    public async Task A_trashed_overlay_from_an_older_layout_does_not_ask_for_a_redraw()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken);
        var trashed = await MovieAsync(library, $"{OverlayAddress.Prefix}{Guid.NewGuid():N}_overlay_1.jpg", Drawn, OlderLayout, cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == trashed.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.MissingSince, Drawn), cancellationToken);
        }

        (await UseAsync(r => r.AnyOverlayFromAnotherLayoutAsync(Current))).Should().BeFalse();
    }

    [Fact]
    public async Task New_tag_rules_are_adopted_only_by_posters_of_the_same_drawing_and_the_types_named()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var library = await FreshLibraryAsync(cancellationToken);
        var beforeTagRules = await MovieAsync(library, Original, Drawn, 12, cancellationToken);
        var olderRules = await MovieAsync(library, Original, Drawn, 1200, cancellationToken);
        var olderDrawing = await MovieAsync(library, Original, Drawn, 1101, cancellationToken);
        var legacyOlderDrawing = await MovieAsync(library, Original, Drawn, 11, cancellationToken);
        var markedStale = await MovieAsync(library, Original, Drawn, PosterOverlayState.MarkedStaleLayoutVersion, cancellationToken);
        var neverRecorded = await MovieAsync(library, Original, Drawn, null, cancellationToken);
        var otherLibrary = await MovieAsync(await OtherLibraryAsync(cancellationToken), Original, Drawn, 12, cancellationToken);

        await UseAsync(async r => { await r.AdoptLayoutVersionAsync(library.Id, Current, ["TvShow"]); return true; });
        (await RowAsync(beforeTagRules.Id, cancellationToken)).Layout.Should().Be(12);

        await UseAsync(async r => { await r.AdoptLayoutVersionAsync(library.Id, Current, ["Movie"]); return true; });

        (await RowAsync(beforeTagRules.Id, cancellationToken)).Layout.Should().Be(Current);
        (await RowAsync(olderRules.Id, cancellationToken)).Layout.Should().Be(Current);
        (await RowAsync(olderDrawing.Id, cancellationToken)).Layout.Should().Be(1101);
        (await RowAsync(legacyOlderDrawing.Id, cancellationToken)).Layout.Should().Be(11);
        (await RowAsync(markedStale.Id, cancellationToken)).Layout.Should().Be(PosterOverlayState.MarkedStaleLayoutVersion);
        (await RowAsync(neverRecorded.Id, cancellationToken)).Layout.Should().BeNull();
        (await RowAsync(otherLibrary.Id, cancellationToken)).Layout.Should().Be(12);
        (await RowAsync(beforeTagRules.Id, cancellationToken)).Stamp.Should().Be(Drawn);
    }

    private async Task<MediaLibrary> OtherLibraryAsync(CancellationToken cancellationToken)
    {
        var library = new MediaLibrary { Name = "Other " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Movie, FolderPaths = ["/other"] };
        await using var db = database.NewContext();
        db.Add(library);
        await db.SaveChangesAsync(cancellationToken);
        return library;
    }

    private async Task RunPassAsync(MediaLibrary library, CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory("vora-overlay-address-").FullName;
        try
        {
            var services = new ServiceCollection();
            services.AddScoped(_ => database.NewContext());
            services.AddScoped<IMediaRepository>(sp => new MediaRepository(NullLogger<MediaRepository>.Instance, sp.GetRequiredService<Vora.Infrastructure.Persistence.VoraDbContext>()));
            services.AddScoped<IOverlayTemplateRepository>(sp => new OverlayTemplateRepository(sp.GetRequiredService<Vora.Infrastructure.Persistence.VoraDbContext>()));
            services.AddSingleton<Vora.Plugins.Interfaces.IOverlayProvider>(new LocalImageSharpOverlayProvider(NullLogger<LocalImageSharpOverlayProvider>.Instance));
            services.AddSingleton(Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(root, "custom"), OriginalArtworkCache = Path.Combine(root, "original") }));
            services.AddSingleton(Substitute.For<IHttpClientFactory>());
            services.AddSingleton<Vora.Plugins.Interfaces.ITaskProgressReporter>(new Vora.Plugins.Interfaces.NullTaskProgressReporter());
            services.AddSingleton(Substitute.For<Vora.Application.Artwork.IArtworkThumbnailService>());
            services.AddSingleton(Substitute.For<Vora.Application.Artwork.ILocalArtworkLocator>());
            services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<PosterOverlayGate>();
            services.AddSingleton(Substitute.For<Vora.Application.Tasks.ITaskQueueManager>());
            services.AddSingleton<Microsoft.Extensions.Logging.ILogger<PosterOverlayManager>>(NullLogger<PosterOverlayManager>.Instance);
            services.AddSingleton<Microsoft.Extensions.Logging.ILogger<PosterOverlayGate>>(NullLogger<PosterOverlayGate>.Instance);
            services.AddScoped<IPosterOverlayManager, PosterOverlayManager>();
            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>().RunLibraryOverlaySyncAsync(library.Id, cancellationToken);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
