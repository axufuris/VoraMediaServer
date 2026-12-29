using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public class OverlayLayoutVersionQueryTests
{
    private const int Current = 11;
    private const string Plain = "https://image.tmdb.org/t/p/w500/tiny.jpg";

    private static VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseInMemoryDatabase("overlay-layout-version-" + Guid.NewGuid().ToString("N"))
            .Options);

    private static async Task<VoraDbContext> SeedAsync(params (DateTime? Overlaid, int? Layout)[] movies)
    {
        var db = NewContext();
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Movies", Type = LibraryType.Movie, FolderPaths = new List<string> { "/movies" } };
        db.Add(library);
        foreach (var (overlaid, layout) in movies)
        {
            var id = Guid.NewGuid();
            db.Add(new Movie
            {
                Id = id, Title = "Tiny Fugitives", LibraryId = library.Id, LastOverlayGeneratedAt = overlaid, OverlayLayoutVersion = layout,
                OriginalPosterUrl = Plain, PosterUrl = $"{Vora.Application.Posters.OverlayAddress.Prefix}{id:N}_overlay_1.jpg"
            });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return db;
    }

    [Fact]
    public async Task A_poster_drawn_with_an_older_layout_needs_redrawing()
    {
        await using var db = await SeedAsync((DateTime.UtcNow, Current), (DateTime.UtcNow, 10));

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeTrue();
    }

    [Fact]
    public async Task A_poster_overlaid_before_layouts_were_recorded_needs_redrawing()
    {
        await using var db = await SeedAsync((DateTime.UtcNow, null));

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeTrue();
    }

    [Fact]
    public async Task A_poster_a_template_change_marked_stale_is_not_from_an_older_layout()
    {
        await using var db = await SeedAsync((DateTime.UtcNow, Vora.Application.Posters.PosterOverlayState.MarkedStaleLayoutVersion), (DateTime.UtcNow, Current));

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeFalse();
    }

    [Fact]
    public async Task Posters_never_overlaid_or_already_current_need_nothing()
    {
        await using var db = await SeedAsync((null, null), (null, 10), (DateTime.UtcNow, Current));

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeFalse();
    }

    private static async Task<VoraDbContext> SeedPlainAsync(params int?[] layouts)
    {
        var db = await SeedAsync(layouts.Select(layout => ((DateTime?)DateTime.UtcNow, layout)).ToArray());
        await db.MediaItems.ForEachAsync(m => m.PosterUrl = Plain, TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return db;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(null)]
    public async Task A_stamped_plain_poster_from_an_older_drawing_needs_redrawing(int? layout)
    {
        await using var db = await SeedPlainAsync(layout);

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeTrue();
    }

    [Theory]
    [InlineData(Current)]
    [InlineData(Current * Vora.Application.Posters.OverlayLayoutVersions.TagRulesPerDrawing + 1)]
    public async Task A_stamped_plain_poster_from_older_tag_rules_of_the_same_drawing_needs_redrawing(int layout)
    {
        await using var db = await SeedPlainAsync(layout);

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Vora.Application.Posters.OverlayLayoutVersions.Of(Current, 2))).Should().BeTrue();
    }

    [Fact]
    public async Task A_stamped_plain_poster_on_the_current_tag_rules_or_marked_stale_needs_no_redraw()
    {
        var current = Vora.Application.Posters.OverlayLayoutVersions.Of(Current, 2);
        await using var db = await SeedPlainAsync(current, Vora.Application.Posters.PosterOverlayState.MarkedStaleLayoutVersion);

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(current)).Should().BeFalse();
    }

    [Fact]
    public async Task An_overlay_from_an_older_layout_in_media_trash_needs_no_redraw()
    {
        await using var db = await SeedAsync((DateTime.UtcNow, 10));
        await db.MediaItems.ForEachAsync(m => m.MissingSince = DateTime.UtcNow, TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).AnyOverlayFromAnotherLayoutAsync(Current)).Should().BeFalse();
    }
}
