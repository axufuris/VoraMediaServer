using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Application.Requests.Approval;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresReadingApprovalTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_weekly_count_takes_every_profile_of_the_account_and_each_title_once()
    {
        await using var db = database.NewContext();
        var (account, other) = (new User { Email = "week@example.com", DisplayName = "Week" }, new User { Email = "week2@example.com", DisplayName = "Other" });
        var (first, second, stranger) = (new UserProfile { Name = "A", UserId = account.Id }, new UserProfile { Name = "B", UserId = account.Id }, new UserProfile { Name = "C", UserId = other.Id });
        db.AddRange(account, other, first, second, stranger);
        void Asked(string id, string type, UserProfile profile, int daysAgo = 0, RequestStatus status = RequestStatus.Processing) => db.Add(new MediaRequest
        {
            ExternalId = id, Type = type, Title = id, ProviderId = "p", Status = status,
            Requesters = [new MediaRequestUser { ProfileId = profile.Id, RequestedAt = DateTime.UtcNow.AddDays(-daysAgo) }]
        });
        Asked("both", "EBook", first);
        Asked("both", "Audiobook", first);
        Asked("second", "Comic", second);
        Asked("now", "EBook", first);
        Asked("old", "EBook", first, daysAgo: 8);
        Asked("denied", "EBook", first, status: RequestStatus.Denied);
        Asked("film", "Movie", first);
        Asked("theirs", "EBook", stranger);
        await db.SaveChangesAsync(Token);

        (await new ReadingApprovalRepository(db).CountTitlesRequestedAsync(account.Id, DateTime.UtcNow.AddDays(-7), "now", Token)).Should().Be(2);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Finds_the_series_a_profile_reads_and_the_authors_on_the_shelf()
    {
        await using var db = database.NewContext();
        var account = new User { Email = "series@example.com", DisplayName = "Series" };
        var profile = new UserProfile { Name = "A", UserId = account.Id };
        var library = new MediaLibrary { Name = "Books", Type = LibraryType.EBook, FolderPaths = ["/books"] };
        var (reading, untouched) = (new BookSeries { Name = "Harbour Tales", MatchKey = "a" }, new BookSeries { Name = "Lamps", MatchKey = "b" });
        Book Shelved(BookSeries series, decimal position, DateTime? missing = null) => new()
        {
            LibraryId = library.Id, Title = $"{series.Name} {position}", SortTitle = "x", Authors = "Ada Example", Format = BookFormat.EBook,
            SeriesId = series.Id, SeriesPosition = position, MissingSince = missing
        };
        var started = Shelved(reading, 1);
        db.AddRange(account, profile, library, reading, untouched, started, Shelved(reading, 2), Shelved(reading, 3, DateTime.UtcNow), Shelved(untouched, 1));
        db.Add(new UserReadingState { ProfileId = profile.Id, MediaItemId = started.Id, StartedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(Token);
        var shelf = new ReadingApprovalRepository(db);

        (await shelf.GetSeriesBeingReadAsync(profile.Id, Token)).Should().Equal(new SeriesOnShelf("Harbour Tales", "Ada Example", 2));
        (await shelf.GetAuthorsAsync("EXAMPLE", Token)).Should().Equal("Ada Example");
        (await shelf.GetAuthorsAsync("nobody", Token)).Should().BeEmpty();
    }
}
