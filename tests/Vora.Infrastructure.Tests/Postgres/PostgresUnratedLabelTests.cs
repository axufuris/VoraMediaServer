using Microsoft.EntityFrameworkCore;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresUnratedLabelTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Blocking_unrated_hides_titles_labelled_not_rated_in_the_database()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var movies = new MediaLibrary { Name = "Movies " + tag, Type = LibraryType.Movie, FolderPaths = ["/m/" + tag] };
        var shows = new MediaLibrary { Name = "Shows " + tag, Type = LibraryType.TvShow, FolderPaths = ["/t/" + tag] };
        Movie Film(string title, string? rating) => new() { Title = title + " " + tag, LibraryId = movies.Id, TmdbId = title + tag, ContentRating = rating };
        var rated = Film("Gulliver", "G");
        var nr = Film("Living Dead", "NR");
        var notRated = Film("His Girl Friday", "Not Rated");
        var untagged = Film("Untagged", null);
        var unratedShow = new TvShow { Title = "Pioneer One " + tag, LibraryId = shows.Id, ContentRating = "NR" };
        var unratedSeason = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = unratedShow.Id, LibraryId = shows.Id };
        var unratedEpisode = new Episode { Title = "Earthfall", EpisodeNumber = 1, SeasonId = unratedSeason.Id, LibraryId = shows.Id };
        var ratedShow = new TvShow { Title = "ComiColor " + tag, LibraryId = shows.Id, ContentRating = "TV-G" };
        var ratedSeason = new Season { Title = "Season 1933", SeasonNumber = 1933, TvShowId = ratedShow.Id, LibraryId = shows.Id };
        var ratedEpisode = new Episode { Title = "Jack and the Beanstalk", EpisodeNumber = 1, SeasonId = ratedSeason.Id, LibraryId = shows.Id };
        db.AddRange(movies, shows, rated, nr, notRated, untagged, unratedShow, unratedSeason, unratedEpisode, ratedShow, ratedSeason, ratedEpisode);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var ids = new[] { rated.Id, nr.Id, notRated.Id, untagged.Id, unratedShow.Id, unratedSeason.Id, unratedEpisode.Id, ratedShow.Id, ratedSeason.Id, ratedEpisode.Id };

        var kids = new MediaAccessFilter { BlockUnratedContent = true };
        var seen = await db.MediaItems.Where(m => ids.Contains(m.Id)).Where(MediaAccessRules.Visible(kids))
            .Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);

        seen.Should().BeEquivalentTo([rated.Id, ratedShow.Id, ratedSeason.Id, ratedEpisode.Id]);

        var family = new MediaAccessFilter { AllowedMovieRatings = ["G"], AllowedTvRatings = ["TV-G"] };
        var familySeen = await db.MediaItems.Where(m => ids.Contains(m.Id)).Where(MediaAccessRules.Visible(family))
            .Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);

        familySeen.Should().BeEquivalentTo([rated.Id, untagged.Id, ratedShow.Id, ratedSeason.Id, ratedEpisode.Id]);
    }
}
