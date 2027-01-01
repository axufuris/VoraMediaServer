using Vora.Application.Books.Stats;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingStatsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Finished = new(2026, 5, 4, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Finished_reads_of_every_kind_are_counted_for_the_profile_and_only_from_its_libraries()
    {
        var user = new User { DisplayName = "reader" + _tag, Email = _tag + "@example.com" };
        var profile = new UserProfile { Name = "Reader", User = user };
        var other = new UserProfile { Name = "Other", User = user };
        var books = Library(LibraryType.EBook);
        var spoken = Library(LibraryType.Audiobook);
        var comics = Library(LibraryType.Comic);
        var work = new BookWork { MatchKey = _tag, Title = "Salt" };
        var salt = new Book { Title = "Salt", Library = books, Format = BookFormat.EBook, Authors = "Ada Writer", GenreNames = ["Fantasy"], PageCount = 300, Work = work };
        var saltHeard = new Book { Title = "Salt", Library = spoken, Format = BookFormat.Audiobook, LengthSeconds = 3600, Work = work };
        var heard = new Book { Title = "Stone", Library = spoken, Format = BookFormat.Audiobook, LengthSeconds = 3600 };
        var open = new Book { Title = "Open", Library = books, Format = BookFormat.EBook };
        var marked = new Book { Title = "Marked", Library = books, Format = BookFormat.EBook };
        var gone = new Book { Title = "Gone", Library = books, Format = BookFormat.EBook, MissingSince = Finished };
        var series = new ComicSeries { Title = "Night Harbour", Library = comics, SeriesKey = "night" + _tag };
        var run = new ComicRun { ComicSeries = series };
        var issue = new ComicIssue { Title = "Night Harbour 1", Library = comics, ComicSeries = series, ComicRun = run, IssueKey = "1", PageCount = 24 };

        await using (var db = database.NewContext())
        {
            db.AddRange(user, profile, other, books, spoken, comics, salt, saltHeard, heard, open, marked, gone, series, run, issue);
            db.AddRange(Entry(profile, salt, Finished), Entry(profile, heard, Finished), Entry(profile, issue, Finished), Entry(profile, gone, Finished), Entry(profile, open, null), Entry(other, open, Finished));
            db.AddRange(State(profile, salt), State(profile, saltHeard), State(profile, marked), State(other, heard));
            await db.SaveChangesAsync(Token);
        }

        await using var context = database.NewContext();
        var repository = new ReadingStatsRepository(context);
        var all = await repository.GetFinishedAsync(profile.Id, MediaAccessFilter.Everything, Token);
        var limited = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [books.Id] };

        all.Should().HaveCount(3);
        all.Single(read => read.MediaItemId == salt.Id).Should().BeEquivalentTo(new { Kind = ReadingKind.EBook, Authors = "Ada Writer", PageCount = 300, WorkId = work.Id, FinishedAt = Finished });
        all.Single(read => read.MediaItemId == salt.Id).Genres.Should().Equal("Fantasy");
        all.Single(read => read.MediaItemId == heard.Id).Should().BeEquivalentTo(new { Kind = ReadingKind.Audiobook, LengthSeconds = 3600d });
        all.Single(read => read.MediaItemId == issue.Id).Should().BeEquivalentTo(new { Kind = ReadingKind.Comic, ComicSeries = "Night Harbour", PageCount = 24 });
        (await repository.GetFinishedAsync(profile.Id, limited, Token)).Should().ContainSingle().Which.MediaItemId.Should().Be(salt.Id);
        (await repository.CountFinishedWithoutDateAsync(profile.Id, MediaAccessFilter.Everything, Token)).Should().Be(1);
    }

    private MediaLibrary Library(LibraryType type) => new() { Name = $"{type} {_tag}", Type = type };

    private static ReadingHistoryEntry Entry(UserProfile profile, MediaItem item, DateTime? finishedAt) =>
        new() { Profile = profile, MediaItem = item, StartedAt = Finished.AddDays(-3), LastReadAt = Finished, FinishedAt = finishedAt, IsClosed = finishedAt != null, Progress = finishedAt == null ? 0.5 : 1 };

    private static UserReadingState State(UserProfile profile, MediaItem item) =>
        new() { Profile = profile, MediaItem = item, IsFinished = true, FinishedAt = Finished, Progress = 1 };
}
