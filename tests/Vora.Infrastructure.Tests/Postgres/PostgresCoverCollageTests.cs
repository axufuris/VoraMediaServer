using Vora.Application.Artwork.Collages;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books.Details;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresCoverCollageTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly MediaAccessFilter _everything = MediaAccessFilter.Everything;

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static CatalogCredits Credits => new([], []);

    private MediaLibrary Library(LibraryType type) => new() { Id = Guid.NewGuid(), Name = $"{type} {_tag}", Type = type, FolderPaths = ["/" + type] };

    private UserProfile Reader(bool spoilerGuard) => new()
    {
        Id = _reader, Name = "R", SpoilerGuard = spoilerGuard, User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" }
    };

    private async Task<List<Book>> AddSeriesAsync(MediaLibrary library, BookFormat format, int books, bool spoilerGuard = false)
    {
        await using var db = database.NewContext();
        var series = new BookSeries { Name = "Tideline " + _tag, MatchKey = "tideline " + _tag };
        var shelf = Enumerable.Range(1, books).Select(number => new Book
        {
            Id = Guid.NewGuid(), Title = $"Tide {number}", Format = format, Library = library, Series = series, SeriesPosition = number, PosterUrl = $"/api/artwork/custom/{_tag}-{number}.jpg"
        }).ToList();
        db.AddRange(shelf);
        db.Add(Reader(spoilerGuard));
        await db.SaveChangesAsync(Token);
        return shelf;
    }

    private async Task<string?> SeriesCoverAsync(MediaLibrary library)
    {
        await using var db = database.NewContext();
        return (await new BookRepository(db, Credits).ListSeriesAsync(library.Id, null, _reader, _everything, null, Token)).Single().CoverUrl;
    }

    private static IReadOnlyList<Guid> Shown(string? address) => CoverCollageAddress.TryParse(address, out var ids) ? ids : [];

    [Fact]
    public async Task A_series_shows_its_first_four_covers_in_order()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var library = Library(LibraryType.Audiobook);
        var books = await AddSeriesAsync(library, BookFormat.Audiobook, 5);

        var address = await SeriesCoverAsync(library);

        Shown(address).Should().Equal(books.Take(4).Select(book => book.Id));
        await using var db = database.NewContext();
        var collage = await new CoverCollageRepository(db).GetAsync(Shown(address), Token);
        collage.Should().BeEquivalentTo(new CoverCollage(true, [.. books.Take(4).Select(book => book.PosterUrl ?? string.Empty)]), options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task A_series_of_one_shows_that_book()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var library = Library(LibraryType.EBook);
        var books = await AddSeriesAsync(library, BookFormat.EBook, 1);

        (await SeriesCoverAsync(library)).Should().Be(books[0].PosterUrl);
    }

    [Fact]
    public async Task A_cover_the_spoiler_guard_hides_is_not_in_the_collage()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var library = Library(LibraryType.EBook);
        var books = await AddSeriesAsync(library, BookFormat.EBook, 4, spoilerGuard: true);
        await using (var db = database.NewContext())
        {
            db.Add(new UserReadingState { ProfileId = _reader, MediaItemId = books[0].Id, IsFinished = true, Progress = 1, LastReadAt = DateTime.UtcNow });
            await db.SaveChangesAsync(Token);
        }

        Shown(await SeriesCoverAsync(library)).Should().Equal(books[0].Id, books[1].Id);
    }

    [Fact]
    public async Task Arcs_characters_and_creators_show_covers_of_their_own_issues()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var (library, hidden) = (Library(LibraryType.Comic), Library(LibraryType.Comic));
        var arc = Topic(ComicTopicKind.StoryArc, "Storm");
        var heroes = Enumerable.Range(0, 6).Select(number => Topic(ComicTopicKind.Character, $"Hero {number}")).ToList();
        var pictured = Topic(ComicTopicKind.Character, "Known");
        pictured.ImageUrl = "/api/artwork/custom/known.jpg";
        var (artist, writer) = (new Actor { Name = "Ana " + _tag }, new Actor { Name = "Bo " + _tag });
        var issues = Issues(library, 8);
        var secret = Issues(hidden, 1)[0];
        issues[7].PosterUrl = null;
        foreach (var (issue, number) in issues.Select((issue, number) => (issue, number)))
        {
            issue.Topics.Add(new ComicIssueTopic { ComicTopic = arc, Position = number == 7 ? 0 : 7 - number });
            foreach (var hero in heroes.Append(pictured)) issue.Topics.Add(new ComicIssueTopic { ComicTopic = hero });
            issue.Cast.Add(new MediaCastMember { Actor = artist, Roles = number == 3 ? MediaCastRole.CoverArtist | MediaCastRole.Penciller : MediaCastRole.Penciller });
        }
        secret.Topics.Add(new ComicIssueTopic { ComicTopic = arc, Position = -1 });
        secret.Cast.Add(new MediaCastMember { Actor = writer, Roles = MediaCastRole.Writer });
        await using (var db = database.NewContext())
        {
            db.AddRange(issues);
            db.Add(secret);
            await db.SaveChangesAsync(Token);
        }
        var access = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [library.Id] };

        await using var context = database.NewContext();
        var comics = new ComicRepository(context, Credits);
        var arcs = await comics.ListTopicsAsync(ComicTopicKind.StoryArc, library.Id, null, access, Token);
        var characters = await comics.ListTopicsAsync(ComicTopicKind.Character, library.Id, null, access, Token);
        var people = await comics.ListPeopleAsync(library.Id, null, access, null, Token);
        var page = await comics.GetIssueAsync(issues[0].Id, null, access, Token);

        Shown(arcs.Single().ImageUrl).Should().Equal(issues[6].Id, issues[5].Id, issues[4].Id, issues[3].Id);
        characters.Single(topic => topic.Id == pictured.Id).ImageUrl.Should().Be(pictured.ImageUrl);
        var others = characters.Where(topic => topic.Id != pictured.Id).Select(topic => topic.ImageUrl).ToList();
        others.Should().AllSatisfy(address => Shown(address).Should().HaveCount(4).And.BeSubsetOf(issues.Take(7).Select(issue => issue.Id)));
        others.Distinct().Count().Should().BeGreaterThan(1, "characters of one series should not all look the same");
        people.Single().ImageUrl.Should().Be(issues[3].PosterUrl);
        page?.Topics.Should().AllSatisfy(topic => topic.ImageUrl.Should().Be(arcs.Concat(characters).Single(listed => listed.Id == topic.Id).ImageUrl));
        page?.People.Single().ImageUrl.Should().Be(issues[3].PosterUrl);
        DrawnCoverAddress.Is(people.Single().ImageUrl).Should().BeFalse();
    }

    private ComicTopic Topic(ComicTopicKind kind, string name) => new() { Kind = kind, Name = $"{name} {_tag}", MatchKey = $"{name} {_tag}" };

    private List<ComicIssue> Issues(MediaLibrary library, int count)
    {
        var series = new ComicSeries { Id = Guid.NewGuid(), Title = "Comet " + library.Id, SeriesKey = "comet" + library.Id, Library = library };
        var run = new ComicRun { ComicSeries = series };
        return Enumerable.Range(1, count).Select(number => new ComicIssue
        {
            Id = Guid.NewGuid(), Title = $"Comet #{number}", IssueKey = number.ToString(), Number = number.ToString(), SortNumber = number, ReadingOrder = number,
            Library = library, ComicSeries = series, ComicRun = run, PosterUrl = $"/api/artwork/custom/{library.Id:N}-{number}.jpg"
        }).ToList();
    }
}
