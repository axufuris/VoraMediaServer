using Vora.Application.Calendar;
using Vora.Application.Media;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresCalendarFollowsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Finds_what_one_profile_watches_and_reads()
    {
        await using var db = database.NewContext();
        var account = new User { Email = "follows@example.com", DisplayName = "Follows" };
        var (mine, theirs) = (new UserProfile { Name = "A", UserId = account.Id }, new UserProfile { Name = "B", UserId = account.Id });
        var tv = new MediaLibrary { Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/tv"] };
        var comics = new MediaLibrary { Name = "Comics", Type = LibraryType.Comic, FolderPaths = ["/comics"] };
        db.AddRange(account, mine, theirs, tv, comics);

        (TvShow Show, Episode Episode) Shown(string title)
        {
            var show = new TvShow { Title = title, SortTitle = title, LibraryId = tv.Id };
            var season = new Season { Title = "Season 1", SortTitle = "1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = tv.Id };
            var episode = new Episode { Title = "One", SortTitle = "1", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = tv.Id };
            db.AddRange(show, season, episode);
            return (show, episode);
        }
        (ComicSeries Series, ComicIssue Issue) Shelved(string title, string comicVineId)
        {
            var series = new ComicSeries { Title = title, SortTitle = title, SeriesKey = title, LibraryId = comics.Id };
            var run = new ComicRun { ComicSeriesId = series.Id, ComicVineId = comicVineId };
            var issue = new ComicIssue { ComicRunId = run.Id, Title = "1", SortTitle = "1", IssueKey = "1", ComicSeriesId = series.Id, LibraryId = comics.Id };
            db.AddRange(series, run, issue);
            return (series, issue);
        }

        var (started, other) = (Shown("Started"), Shown("Other"));
        var (read, unread) = (Shelved("Read", "9001"), Shelved("Unread", "9002"));
        db.AddRange(
            new UserMediaState { ProfileId = mine.Id, MediaItemId = started.Episode.Id, ResumePositionSeconds = 90 },
            new UserMediaState { ProfileId = theirs.Id, MediaItemId = other.Episode.Id, IsPlayed = true },
            new UserReadingState { ProfileId = mine.Id, MediaItemId = read.Issue.Id, StartedAt = DateTime.UtcNow },
            new UserWatchlistItem { ProfileId = mine.Id, Title = "Mine", ExternalId = "1", ProviderId = "p", Type = "Movie" },
            new UserWatchlistItem { ProfileId = theirs.Id, Title = "Theirs", ExternalId = "2", ProviderId = "p", Type = "Movie" });
        var books = new MediaLibrary { Name = "Books", Type = LibraryType.EBook, FolderPaths = ["/books"] };
        var (loved, plain) = (new BookSeries { Name = "Loved", MatchKey = "loved" }, new BookSeries { Name = "Plain", MatchKey = "plain" });
        var author = new Actor { Name = "Ada Example" };
        db.AddRange(books, loved, plain, author,
            new Book { Title = "Loved 1", LibraryId = books.Id, Format = BookFormat.EBook, SeriesId = loved.Id, Authors = "Ada Example" },
            new Book { Title = "Plain 1", LibraryId = books.Id, Format = BookFormat.EBook, SeriesId = plain.Id },
            new ProfileFavorite { ProfileId = mine.Id, BookSeriesId = loved.Id },
            new ProfileFavorite { ProfileId = mine.Id, ActorId = author.Id },
            new ProfileFavorite { ProfileId = mine.Id, MediaItemId = unread.Series.Id },
            new ProfileFavorite { ProfileId = theirs.Id, BookSeriesId = plain.Id });
        await db.SaveChangesAsync(Token);
        var follows = new CalendarFollowsRepository(db);

        (await follows.GetWatchlistAsync(mine.Id, Token)).Select(entry => entry.Title).Should().Equal("Mine");
        (await follows.GetShowsBeingWatchedAsync(mine.Id, [started.Show.Id, other.Show.Id], Token)).Should().Equal(started.Show.Id);
        (await follows.GetComicSeriesAsync(mine.Id, ["9001", "9002", "9003"], MediaAccessFilter.Everything, Token)).Should().BeEquivalentTo(
            [new ComicSeriesOnShelf(read.Series.Id, "9001", true, false), new ComicSeriesOnShelf(unread.Series.Id, "9002", false, true)]);
        (await follows.GetComicSeriesAsync(mine.Id, ["9001"], new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [tv.Id] }, Token)).Should().BeEmpty();
        (await follows.GetBookSeriesAsync(mine.Id, MediaAccessFilter.Everything, Token)).Should().Equal(
            new BookSeriesOnShelf(loved.Id, "Loved", "Ada Example", true), new BookSeriesOnShelf(plain.Id, "Plain", null, false));
        (await follows.GetBookSeriesAsync(mine.Id, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [tv.Id] }, Token)).Should().BeEmpty();
        (await follows.GetFavoritePeopleAsync(mine.Id, Token)).Should().Equal("Ada Example");
        (await follows.GetFavoritePeopleAsync(theirs.Id, Token)).Should().BeEmpty();
    }
}
