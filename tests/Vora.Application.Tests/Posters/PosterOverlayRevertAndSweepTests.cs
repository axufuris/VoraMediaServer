using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Posters;

public sealed class PosterOverlayRevertAndSweepTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-overlay-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _overlays;
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaRepository _scopedMedia = Substitute.For<IMediaRepository>();
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly PosterOverlayManager _manager;

    public PosterOverlayRevertAndSweepTests()
    {
        _overlays = Path.Combine(_root, "custom");

        var scope = Substitute.For<IServiceScope>();
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IMediaRepository)).Returns(_scopedMedia);
        _scopedMedia.RevertPosterOverlayAsync(Arg.Any<PosterOverlayRevert>()).Returns(true);
        scope.ServiceProvider.Returns(provider);
        var scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(scope);

        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>());
        _media.GetReferencedOverlayFileNamesAsync().Returns(new HashSet<string>());

        _manager = new PosterOverlayManager(
            _media,
            _templates,
            Array.Empty<IOverlayProvider>(),
            Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions { CustomArtwork = _overlays, OriginalArtworkCache = Path.Combine(_root, "original") }),
            Substitute.For<IHttpClientFactory>(),
            new NullTaskProgressReporter(),
            Substitute.For<Vora.Application.Artwork.IArtworkThumbnailService>(),
            Substitute.For<Vora.Application.Artwork.ILocalArtworkLocator>(),
            scopes,
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            new PosterOverlayGate(TimeProvider.System, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PosterOverlayGate>.Instance),
            Substitute.For<Vora.Application.Tasks.ITaskQueueManager>(),
            NullLogger<PosterOverlayManager>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string OverlayFile(string name, TimeSpan age)
    {
        var path = Path.Combine(_overlays, name);
        File.WriteAllBytes(path, new byte[] { 1 });
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    private static List<PendingOverlay> Pending(params MediaItem[] items) =>
        items.Select(item => new PendingOverlay(item.Id, item.Title, PosterOverlayState.Of(item))).ToList();

    private static Movie Overlaid(string title, string overlayFile) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        PosterUrl = $"/api/artwork/custom/{overlayFile}",
        OriginalPosterUrl = "https://image.tmdb.org/t/p/original/poster.jpg",
        LastOverlayGeneratedAt = DateTime.UtcNow.AddDays(-1)
    };

    [Fact]
    public async Task One_item_failing_to_revert_does_not_stop_the_rest()
    {
        var deleted = Overlaid("Gone", "gone_overlay_1.png");
        var kept = Overlaid("Dead Snow", "deadsnow_overlay_1.png");
        var keptFile = OverlayFile("deadsnow_overlay_1.png", TimeSpan.FromDays(1));
        var deletedFile = OverlayFile("gone_overlay_1.png", TimeSpan.FromDays(1));
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending(deleted, kept));
        _scopedMedia.RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r => r.MediaItemId == deleted.Id)).Returns(Task.FromException<bool>(new InvalidOperationException("row is gone")));

        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        await _scopedMedia.Received(1).RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r =>
            r.MediaItemId == kept.Id && r.Loaded.PosterUrl == kept.PosterUrl && r.Loaded.OriginalPosterUrl == kept.OriginalPosterUrl && r.Loaded.LastOverlayGeneratedAt == kept.LastOverlayGeneratedAt));
        await _scopedMedia.DidNotReceive().UpdateMediaItemAsync(Arg.Any<MediaItem>());
        File.Exists(keptFile).Should().BeFalse();
        File.Exists(deletedFile).Should().BeTrue();
    }

    [Theory]
    [InlineData(@"..\outside_overlay_1.png")]
    [InlineData(@"x_overlay_\..\..\outside_overlay_1.png")]
    [InlineData("x_overlay_/..")]
    public async Task Reverting_an_overlay_whose_address_climbs_out_deletes_nothing_outside_the_folder(string name)
    {
        var outside = Path.Combine(_root, "outside_overlay_1.png");
        File.WriteAllBytes(outside, [1]);
        var item = Overlaid("Odd", name);
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending(item));

        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        File.Exists(outside).Should().BeTrue();
        await _scopedMedia.Received(1).RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r => r.MediaItemId == item.Id));
    }

    [Fact]
    public async Task A_revert_refused_because_the_poster_changed_keeps_the_overlay_file()
    {
        var item = Overlaid("Heat", "heat_overlay_1.png");
        var file = OverlayFile("heat_overlay_1.png", TimeSpan.FromDays(1));
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending(item));
        _scopedMedia.RevertPosterOverlayAsync(Arg.Any<PosterOverlayRevert>()).Returns(false);

        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public async Task An_all_library_pass_runs_each_library_with_the_templates_in_effect_there()
    {
        var withTemplate = Guid.NewGuid();
        var without = Guid.NewGuid();
        _media.GetVideoLibraryIdsAsync().Returns([withTemplate, without]);
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "Movie", TargetLibraryId = withTemplate, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
        });
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending());

        await ManagerWithProvider().RunLibraryOverlaySyncAsync(Guid.Empty, TestContext.Current.CancellationToken);

        await _media.Received(1).GetItemsPendingOverlayGenerationAsync(withTemplate, Arg.Is<IReadOnlyDictionary<string, DateTime>>(types => types.Keys.SequenceEqual(new[] { "Movie" })), Arg.Any<int>());
        await _media.Received(1).GetItemsPendingOverlayGenerationAsync(without, Arg.Is<IReadOnlyDictionary<string, DateTime>>(types => types.Count == 0), Arg.Any<int>());
        await _media.DidNotReceive().GetItemsPendingOverlayGenerationAsync(Guid.Empty, Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>());
    }

    [Fact]
    public async Task A_librarys_pass_asks_only_for_the_types_its_templates_in_effect_draw()
    {
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "Season", TargetLibraryId = library, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
            new() { TargetMediaType = "Movie", TargetLibraryId = Guid.Empty, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
        });
        var manager = ManagerWithProvider();
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending());

        await manager.RunLibraryOverlaySyncAsync(library, TestContext.Current.CancellationToken);

        await _media.Received(1).GetItemsPendingOverlayGenerationAsync(library, Arg.Is<IReadOnlyDictionary<string, DateTime>>(types => types.Keys.SequenceEqual(new[] { "Season" })), Arg.Any<int>());
    }

    [Fact]
    public async Task A_pass_clears_the_stamps_of_plain_posters_of_types_its_templates_leave_out()
    {
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "Season", TargetLibraryId = library, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
        });
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending());

        await ManagerWithProvider().RunLibraryOverlaySyncAsync(library, TestContext.Current.CancellationToken);
        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        await _media.Received(1).ClearPlainOverlayStampsAsync(library, Arg.Is<IReadOnlyCollection<string>>(types => types.SequenceEqual(new[] { "Season" })));
        await _media.Received(1).ClearPlainOverlayStampsAsync(Arg.Is<Guid>(id => id != library), Arg.Is<IReadOnlyCollection<string>>(types => types.Count == 0));
    }

    [Fact]
    public async Task A_pass_takes_the_new_tag_rules_without_redrawing_the_types_whose_templates_draw_no_multi_audio_tag()
    {
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "Season", TargetLibraryId = library, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
            new() { TargetMediaType = "Movie", TargetLibraryId = library, ConfigurationJson = $"[{{\"type\":\"{OverlayAudioLanguages.ElementType}\"}}]", UpdatedAt = DateTime.UtcNow },
        });
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending());

        await ManagerWithProvider().RunLibraryOverlaySyncAsync(library, TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _media.AdoptLayoutVersionAsync(library, Arg.Any<int>(), Arg.Is<IReadOnlyCollection<string>>(types => types.SequenceEqual(new[] { "Season" })));
            _media.GetItemsPendingOverlayGenerationAsync(library, Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>());
        });
    }

    private PosterOverlayManager ManagerWithProvider() => new(
        _media,
        _templates,
        [Substitute.For<IOverlayProvider>()],
        Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions { CustomArtwork = _overlays, OriginalArtworkCache = Path.Combine(_root, "original") }),
        Substitute.For<IHttpClientFactory>(),
        new NullTaskProgressReporter(),
        Substitute.For<Vora.Application.Artwork.IArtworkThumbnailService>(),
        Substitute.For<Vora.Application.Artwork.ILocalArtworkLocator>(),
        Substitute.For<IServiceScopeFactory>(),
        new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
        new PosterOverlayGate(TimeProvider.System, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PosterOverlayGate>.Instance),
        Substitute.For<Vora.Application.Tasks.ITaskQueueManager>(),
        NullLogger<PosterOverlayManager>.Instance);

    [Fact]
    public async Task A_poster_sent_back_to_be_redrawn_is_still_taken_off_when_its_template_goes()
    {
        var sentBack = Overlaid("Dark", "dark_overlay_1.jpg");
        sentBack.LastOverlayGeneratedAt = null;
        var plain = new Movie { Id = Guid.NewGuid(), Title = "Heat", PosterUrl = "https://image.tmdb.org/t/p/original/heat.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/original/heat.jpg", LastOverlayGeneratedAt = DateTime.UtcNow };
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending(sentBack, plain));

        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        await _scopedMedia.Received(1).RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r => r.MediaItemId == sentBack.Id));
        await _scopedMedia.DidNotReceive().RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r => r.MediaItemId == plain.Id));
    }

    [Fact]
    public async Task A_plain_poster_beside_another_original_is_not_taken_off_to_that_original()
    {
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", PosterUrl = "https://image.tmdb.org/t/p/original/b.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/original/a.jpg", LastOverlayGeneratedAt = DateTime.UtcNow };
        _media.GetItemsPendingOverlayGenerationAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyDictionary<string, DateTime>>(), Arg.Any<int>()).Returns(Pending(season));

        await _manager.RunLibraryOverlaySyncAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        await _scopedMedia.DidNotReceive().RevertPosterOverlayAsync(Arg.Any<PosterOverlayRevert>());
    }

    [Fact]
    public async Task A_season_sent_back_whose_own_template_goes_is_taken_off_while_other_types_keep_theirs()
    {
        var library = Guid.NewGuid();
        _templates.GetAllTemplatesAsync().Returns(new List<OverlayTemplate>
        {
            new() { TargetMediaType = "TvShow", TargetLibraryId = library, ConfigurationJson = "[{\"type\":\"resolution\"}]", UpdatedAt = DateTime.UtcNow },
        });
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", LibraryId = library, PosterUrl = "/api/artwork/custom/s1_overlay_1.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/original/s1.jpg" };
        _media.GetForPosterOverlayAsync(season.Id).Returns(season);
        _media.RevertPosterOverlayAsync(Arg.Any<PosterOverlayRevert>()).Returns(true);

        (await ManagerWithProvider().GenerateOverlaysForMediaAsync(season.Id, TestContext.Current.CancellationToken)).Should().BeTrue();

        await _media.Received(1).RevertPosterOverlayAsync(Arg.Is<PosterOverlayRevert>(r => r.MediaItemId == season.Id && r.Loaded.LastOverlayGeneratedAt == null));
    }

    [Fact]
    public async Task The_sweep_removes_old_orphans_but_not_a_file_just_written()
    {
        var oldOrphan = OverlayFile("old_overlay_1.png", TimeSpan.FromHours(2));
        var fresh = OverlayFile("fresh_overlay_1.png", TimeSpan.FromSeconds(5));
        var inUse = OverlayFile("used_overlay_1.png", TimeSpan.FromDays(3));
        _media.GetReferencedOverlayFileNamesAsync().Returns(new HashSet<string> { "used_overlay_1.png" });

        var deleted = await _manager.SweepOrphanedOverlayFilesAsync(TestContext.Current.CancellationToken);

        deleted.Should().Be(1);
        File.Exists(oldOrphan).Should().BeFalse();
        File.Exists(fresh).Should().BeTrue();
        File.Exists(inUse).Should().BeTrue();
    }
}
