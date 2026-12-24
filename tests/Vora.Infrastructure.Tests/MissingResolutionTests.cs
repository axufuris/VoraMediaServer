using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Media;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public class MissingResolutionTests
{
    private static readonly DateTime Earlier = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseInMemoryDatabase("missing-resolution-" + Guid.NewGuid().ToString("N"))
            .Options);

    private static MediaPart Part(string path, int? width, int? height, string? resolution = null, string? edition = null) => new()
    {
        FilePath = path,
        Resolution = resolution,
        Edition = edition,
        LastAnalyzedAt = Earlier,
        VideoTracks = [new MediaVideoTrack { Codec = "hevc", Width = width, Height = height, IsDefault = true }]
    };

    private static async Task<Movie> AddAsync(VoraDbContext db, DateTime? drawnAt, params MediaPart[] parts)
    {
        var movie = new Movie { Title = "Soulm8te", LibraryId = Guid.NewGuid(), LastOverlayGeneratedAt = drawnAt, MediaParts = parts.ToList() };
        db.MediaItems.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return movie;
    }

    private static Task<MediaItem> ReadAsync(VoraDbContext db, Guid id) =>
        db.MediaItems.AsNoTracking().Include(m => m.MediaParts).SingleAsync(m => m.Id == id, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_measured_file_gets_its_resolution_and_its_poster_is_redrawn_once()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", 3840, 2160));
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var first = await repo.FillInMissingResolutionsAsync();
        var second = await repo.FillInMissingResolutionsAsync();

        first.Labelled.Should().Be(1);
        first.LibrariesToRedraw.Should().Equal(movie.LibraryId);
        second.Labelled.Should().Be(0);
        second.LibrariesToRedraw.Should().BeEmpty();
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single().Resolution.Should().Be("2160p");
        stored.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_title_never_overlaid_redraws_nothing()
    {
        await using var db = NewContext();
        await AddAsync(db, null, Part("/m/Soulm8te (2026).mp4", 1920, 1080));

        var filledIn = await new MediaRepository(NullLogger<MediaRepository>.Instance, db).FillInMissingResolutionsAsync();

        filledIn.Labelled.Should().Be(1);
        filledIn.LibrariesToRedraw.Should().BeEmpty();
    }

    [Fact]
    public async Task A_file_analyzed_before_sizes_were_stored_is_sent_back_to_analysis()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", null, null));

        var filledIn = await new MediaRepository(NullLogger<MediaRepository>.Instance, db).FillInMissingResolutionsAsync();

        filledIn.Unmeasured.Should().Be(1);
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single().LastAnalyzedAt.Should().BeNull();
        stored.LastOverlayGeneratedAt.Should().Be(Earlier);
    }

    [Fact]
    public async Task The_edition_follows_the_best_file_once_it_has_a_resolution()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part("/m/Dune 1080p.mkv", 1920, 1080, "1080p"),
            Part("/m/Dune {edition-IMAX}.mkv", 3840, 2160, edition: "IMAX"));

        await new MediaRepository(NullLogger<MediaRepository>.Instance, db).FillInMissingResolutionsAsync();

        (await ReadAsync(db, movie.Id)).Edition.Should().Be("IMAX");
    }
}
