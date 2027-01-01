using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresReadingDiscoveryTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_servers_own_rows_come_from_what_was_read()
    {
        await using var db = database.NewContext();
        var account = new User { Email = "sam@example.com", DisplayName = "Sam" };
        var (sam, kim) = (new UserProfile { Name = "Sam", UserId = account.Id }, new UserProfile { Name = "Kim", UserId = account.Id });
        var library = new MediaLibrary { Name = "Books", Type = LibraryType.EBook, FolderPaths = ["/books"] };
        var comics = new MediaLibrary { Name = "Comics", Type = LibraryType.Comic, FolderPaths = ["/comics"] };
        var series = new BookSeries { Name = "Harbour Tales", MatchKey = "harbourtales" };
        Book Tale(int number, DateTime? missing = null) => new()
        {
            LibraryId = library.Id, Title = $"Tale {number}", SortTitle = $"Tale {number}", Authors = "Ada Example", Format = BookFormat.EBook,
            SeriesId = series.Id, SeriesPosition = number, MissingSince = missing
        };
        var (one, two, three, four) = (Tale(1), Tale(2), Tale(3, DateTime.UtcNow), Tale(4));
        var watch = new ComicSeries { LibraryId = comics.Id, Title = "Harbor Watch", SortTitle = "Harbor Watch", SeriesKey = "harborwatch", StartYear = 2016 };
        var run = new ComicRun { ComicSeriesId = watch.Id };
        var issue = new ComicIssue { LibraryId = comics.Id, Title = "Harbor Watch #1", SortTitle = "Harbor Watch #1", ComicSeriesId = watch.Id, ComicRunId = run.Id, IssueKey = "1" };
        UserReadingState Read(UserProfile profile, Guid id, int minutesAgo, bool finished = true) => new()
        {
            ProfileId = profile.Id, MediaItemId = id, Progress = finished ? 1 : 0.3, IsFinished = finished, TimesFinished = finished ? 1 : 0, UpdatedAt = DateTime.UtcNow.AddMinutes(-minutesAgo)
        };
        db.AddRange(account, sam, kim, library, comics, series, one, two, three, four, watch, run, issue,
            Read(sam, one.Id, 5), Read(sam, two.Id, 9), Read(kim, two.Id, 20, finished: false), Read(kim, issue.Id, 3));
        await db.SaveChangesAsync(Token);
        var rows = new ReadingDiscoveryRepository(db);
        var everything = MediaAccessFilter.Everything;

        (await rows.GetPopularBooksAsync(BookFormat.EBook, everything, 10, Token)).Select(book => book.Title).Should().Equal("Tale 2", "Tale 1");
        (await rows.GetPopularBooksAsync(BookFormat.Audiobook, everything, 10, Token)).Should().BeEmpty();
        (await rows.GetPopularComicsAsync(everything, 10, Token)).Should().ContainSingle().Which.Id.Should().Be(watch.Id);
        (await rows.GetNextInSeriesAsync(sam.Id, BookFormat.EBook, everything, 10, Token)).Should().ContainSingle().Which.Id.Should().Be(four.Id);
        (await rows.GetNextInSeriesAsync(kim.Id, BookFormat.EBook, everything, 10, Token)).Should().BeEmpty();
        (await rows.GetAuthorsReadAsync(sam.Id, 10, Token)).Should().Equal("Ada Example", "Ada Example");
        (await rows.GetComicSeriesAsync(everything, Token)).Should().ContainSingle().Which.Name.Should().Be("Harbor Watch");

        var none = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [] };
        (await rows.GetPopularBooksAsync(BookFormat.EBook, none, 10, Token)).Should().BeEmpty();
        (await rows.GetPopularComicsAsync(none, 10, Token)).Should().BeEmpty();
        (await rows.GetNextInSeriesAsync(sam.Id, BookFormat.EBook, none, 10, Token)).Should().BeEmpty();
    }
}
