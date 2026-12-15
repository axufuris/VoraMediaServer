using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Vora.Application.Posters;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresLinkedVideosPruneTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MediaLibrary Library(string name, bool findExtras = true, bool onlyTrailers = false) =>
        new() { Name = name, Type = LibraryType.TvShow, FolderPaths = [$"/{name}"], FindExtras = findExtras, OnlyShowTrailers = onlyTrailers };

    private static MediaVideo Video(Guid ownerId, string type) =>
        new() { MediaItemId = ownerId, VideoKey = $"{type}-{Guid.NewGuid():N}", Name = type, Site = "YouTube", Type = type };

    private sealed record Seeded(MediaLibrary Library, TvShow Show, Season Season, Guid ExtraId);

    private async Task<Seeded> SeedAsync(MediaLibrary library)
    {
        var show = new TvShow { Title = $"Show in {library.Name}", LibraryId = library.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, LibraryId = library.Id, TvShowId = show.Id };
        var extra = new MediaExtra { MediaItemId = show.Id, Title = "On Set", ExtraType = MediaExtraType.BehindTheScenes };
        await using var db = database.NewContext();
        db.AddRange(library, show, season, extra);
        db.AddRange(
            Video(show.Id, "Trailer"), Video(show.Id, "Teaser"), Video(show.Id, "Behind the Scenes"),
            Video(season.Id, "trailer"), Video(season.Id, "Featurette"));
        await db.SaveChangesAsync(Ct);
        return new Seeded(library, show, season, extra.Id);
    }

    private static LibraryRepository Repository(VoraDbContext db) => new(db, Substitute.For<IOverlaySweepService>());

    private async Task<List<string>> TypesOfAsync(Guid ownerId)
    {
        await using var db = database.NewContext();
        return await db.MediaVideos.Where(v => v.MediaItemId == ownerId).OrderBy(v => v.Type).Select(v => v.Type).ToListAsync(Ct);
    }

    [Fact]
    public async Task Only_show_trailers_clears_that_librarys_other_linked_videos_and_nothing_else()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var trailersOnly = await SeedAsync(Library("trailers-only", onlyTrailers: true));
        var neighbour = await SeedAsync(Library("neighbour", onlyTrailers: true));

        int removed;
        await using (var db = database.NewContext())
        {
            removed = await Repository(db).RemoveUnwantedLinkedVideosAsync(trailersOnly.Library.Id);
        }

        removed.Should().Be(3);
        (await TypesOfAsync(trailersOnly.Show.Id)).Should().Equal("Trailer");
        (await TypesOfAsync(trailersOnly.Season.Id)).Should().Equal("trailer");
        (await TypesOfAsync(neighbour.Show.Id)).Should().HaveCount(3, "another library is cleared when it is saved, or at startup");
        await using var after = database.NewContext();
        (await after.MediaExtras.AnyAsync(e => e.Id == trailersOnly.ExtraId, Ct)).Should().BeTrue("a local extra is a file on disk, never a linked video");
    }

    [Fact]
    public async Task At_startup_every_library_keeps_only_the_linked_videos_its_settings_want()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var everything = await SeedAsync(Library("everything"));
        var trailersOnly = await SeedAsync(Library("only-trailers", onlyTrailers: true));
        var noExtras = await SeedAsync(Library("no-extras", findExtras: false));

        await using (var db = database.NewContext())
        {
            await Repository(db).RemoveUnwantedLinkedVideosAsync();
        }

        (await TypesOfAsync(everything.Show.Id)).Should().Equal("Behind the Scenes", "Teaser", "Trailer");
        (await TypesOfAsync(everything.Season.Id)).Should().Equal("Featurette", "trailer");
        (await TypesOfAsync(trailersOnly.Show.Id)).Should().Equal("Trailer");
        (await TypesOfAsync(noExtras.Show.Id)).Should().BeEmpty();
        (await TypesOfAsync(noExtras.Season.Id)).Should().BeEmpty();
        await using var after = database.NewContext();
        (await after.MediaExtras.CountAsync(e => e.Id == everything.ExtraId || e.Id == trailersOnly.ExtraId || e.Id == noExtras.ExtraId, Ct)).Should().Be(3);

        await using var again = database.NewContext();
        (await Repository(again).RemoveUnwantedLinkedVideosAsync()).Should().Be(0, "a second start finds nothing left to clear");
    }

    [Fact]
    public async Task The_library_pass_asks_about_its_present_movies_shows_and_seasons_only()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var seeded = await SeedAsync(Library("owners"));
        var episode = new Episode { Title = "Pilot", LibraryId = seeded.Library.Id, SeasonId = seeded.Season.Id, EpisodeNumber = 1 };
        var trashed = new Season { Title = "Season 2", SeasonNumber = 2, LibraryId = seeded.Library.Id, TvShowId = seeded.Show.Id, MissingSince = DateTime.UtcNow };
        await using (var db = database.NewContext())
        {
            db.AddRange(episode, trashed);
            await db.SaveChangesAsync(Ct);
        }

        await using var read = database.NewContext();
        var media = new MediaRepository(Microsoft.Extensions.Logging.Abstractions.NullLogger<MediaRepository>.Instance, read);
        var owners = await media.GetLinkedVideoOwnerIdsAsync(seeded.Library.Id);
        var season = await media.GetForVideosSyncAsync(seeded.Season.Id);

        owners.Should().BeEquivalentTo([seeded.Show.Id, seeded.Season.Id]);
        season.Should().BeOfType<Season>().Which.TvShow.Should().NotBeNull();
        season!.Library.Should().NotBeNull();
        season.Videos.Should().HaveCount(2);
    }
}
