using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSeasonFolderExtraTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Show = "/media/tv/Breaking Bad (2008)";
    private const string SeasonTrailer = Show + "/Season 02/Trailers/Season Two.mkv";
    private const string ShowExtra = Show + "/Extras/Making Of.mkv";
    private const string NoSuchSeason = Show + "/Season 09/Teaser-trailer.mkv";

    [Fact]
    public async Task Show_extras_in_a_season_folder_move_to_that_season_and_the_rest_stay()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var libraryId = Guid.NewGuid();
        var show = new TvShow { Title = "Breaking Bad", LibraryId = libraryId };
        var gone = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = libraryId, MissingSince = DateTime.UtcNow };
        var second = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = libraryId };
        var movie = new Movie { Title = "El Camino", LibraryId = libraryId };
        var trailer = Extra(show.Id, SeasonTrailer);
        var making = Extra(show.Id, ShowExtra);
        var teaser = Extra(show.Id, NoSuchSeason);
        var movieExtra = Extra(movie.Id, Show + "/Season 02/Featurettes/Not a show extra.mkv");

        await using (var db = database.NewContext())
        {
            db.Set<MediaLibrary>().Add(new MediaLibrary { Id = libraryId, Name = "Shows", Type = LibraryType.TvShow, FolderPaths = new List<string> { "/media/tv" } });
            db.AddRange(show, gone, second, movie, trailer, making, teaser, movieExtra);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = database.NewContext())
        {
            var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

            (await repository.GetTvShowExtraFilePathsAsync(libraryId)).Should().BeEquivalentTo(SeasonTrailer, ShowExtra, NoSuchSeason);
            (await repository.GetTvShowExtraFilePathsAsync(Guid.NewGuid())).Should().BeEmpty();

            var moves = new Dictionary<string, int> { [SeasonTrailer] = 2, [NoSuchSeason] = 9, [movieExtra.Parts.Single().FilePath] = 2 };
            (await repository.MoveTvShowExtrasToSeasonsAsync(libraryId, moves)).Should().Be(1);
            (await repository.MoveTvShowExtrasToSeasonsAsync(libraryId, moves)).Should().Be(0);
        }

        await using (var db = database.NewContext())
        {
            var parents = await db.Set<MediaExtra>().AsNoTracking()
                .Where(extra => extra.MediaItemId == show.Id || extra.MediaItemId == second.Id || extra.MediaItemId == movie.Id)
                .ToDictionaryAsync(extra => extra.Id, extra => extra.MediaItemId, TestContext.Current.CancellationToken);
            parents[trailer.Id].Should().Be(second.Id);
            parents[making.Id].Should().Be(show.Id);
            parents[teaser.Id].Should().Be(show.Id);
            parents[movieExtra.Id].Should().Be(movie.Id);
        }
    }

    private static MediaExtra Extra(Guid parentId, string filePath)
    {
        var extra = new MediaExtra { MediaItemId = parentId, Title = Path.GetFileNameWithoutExtension(filePath), ExtraType = MediaExtraType.Trailer };
        extra.Parts.Add(new MediaPart { FilePath = filePath, MediaExtraId = extra.Id });
        return extra;
    }
}
