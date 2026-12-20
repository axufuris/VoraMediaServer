using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresTvExtraShowFolderTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task A_show_is_found_from_the_episodes_in_its_folder()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        await using var db = database.NewContext();
        var root = "/tv/" + Guid.NewGuid().ToString("N");
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Shows", Type = LibraryType.TvShow, FolderPaths = new List<string> { root } };
        db.Set<MediaLibrary>().Add(library);
        var original = AddShowWithEpisode(db, library.Id, "Scrubs", root + "/Scrubs_100%/Season 01/S01E01 - My First Day.mkv");
        var revival = AddShowWithEpisode(db, library.Id, "Scrubs", root + "/Scrubs_100% (2026)/Season 01/S01E01 - My Return.mkv");
        await db.SaveChangesAsync(ct);

        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, database.NewContext());

        (await repo.GetTvShowIdByFolderAsync(library.Id, root + "/Scrubs_100%")).Should().Be(original);
        (await repo.GetTvShowIdByFolderAsync(library.Id, root + "/Scrubs_100% (2026)")).Should().Be(revival);
        (await repo.GetTvShowIdByFolderAsync(library.Id, root)).Should().BeNull();
    }

    private static Guid AddShowWithEpisode(VoraDbContext db, Guid libraryId, string title, string filePath)
    {
        var show = new TvShow { Id = Guid.NewGuid(), Title = title, LibraryId = libraryId };
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = libraryId };
        var episode = new Episode { Id = Guid.NewGuid(), Title = "Pilot", LibraryId = libraryId, SeasonId = season.Id, EpisodeNumber = 1 };
        episode.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = filePath });
        db.Set<TvShow>().Add(show);
        db.Set<Season>().Add(season);
        db.Set<Episode>().Add(episode);
        return show.Id;
    }
}
