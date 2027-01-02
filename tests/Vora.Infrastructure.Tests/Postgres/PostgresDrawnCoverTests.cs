using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Playlists;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresDrawnCoverTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Real = "/api/artwork/custom/book_cover_abc.jpg";

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly Guid _playlist = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static CatalogCredits Credits => new([], []);

    private async Task<(Book Ebook, Book Audiobook, ComicSeries Series, ComicIssue Issue)> SeedAsync()
    {
        await using var db = database.NewContext();
        MediaLibrary Library(LibraryType type) => new() { Id = Guid.NewGuid(), Name = $"{type} {_tag}", Type = type, FolderPaths = ["/" + type] };
        var (ebooks, audiobooks, comics) = (Library(LibraryType.EBook), Library(LibraryType.Audiobook), Library(LibraryType.Comic));
        var shelf = new BookSeries { Name = "Tideline " + _tag, MatchKey = "tideline " + _tag };
        var ebook = new Book { Id = Guid.NewGuid(), Title = "Salt Road " + _tag, Format = BookFormat.EBook, Library = ebooks, Authors = "Mara Ellison", Series = shelf, SeriesPosition = 1 };
        var audiobook = new Book { Id = Guid.NewGuid(), Title = "Salt Road " + _tag, Format = BookFormat.Audiobook, Library = audiobooks, Authors = "Mara Ellison" };
        var series = new ComicSeries { Id = Guid.NewGuid(), Title = "Comet " + _tag, SeriesKey = "comet" + _tag, Library = comics, Publisher = "Press " + _tag };
        var issue = new ComicIssue { Id = Guid.NewGuid(), Title = $"Comet {_tag} #1", IssueKey = "1", Number = "1", SortNumber = 1, ReadingOrder = 1, Library = comics, ComicSeries = series, ComicRun = new ComicRun { ComicSeries = series } };
        var reader = new UserProfile { Id = _reader, Name = "R", User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" } };
        db.AddRange(ebook, audiobook, series, issue, reader);
        foreach (var title in (MediaItem[])[ebook, audiobook, issue])
        {
            db.Add(new ReadingHistoryEntry { Profile = reader, MediaItem = title, Progress = 1, StartedAt = DateTime.UtcNow, LastReadAt = DateTime.UtcNow, FinishedAt = DateTime.UtcNow });
        }
        db.Add(new Playlist
        {
            Id = _playlist, Name = "P", Profile = reader, MediaType = PlaylistMediaType.Comics,
            Items = [new PlaylistItem { MediaItemId = issue.Id, Order = 1 }]
        });
        await db.SaveChangesAsync(Token);
        return (ebook, audiobook, series, issue);
    }

    private static string Drawn(MediaItem item) => DrawnCoverAddress.For(item.Id, item.Title);

    [Fact]
    public async Task Every_list_gives_a_drawn_cover_to_a_title_without_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var (ebook, audiobook, series, issue) = await SeedAsync();
        await using var db = database.NewContext();
        var books = new BookRepository(db, Credits);
        var comics = new ComicRepository(db, Credits);
        var everything = MediaAccessFilter.Everything;

        (await books.GetItemsAsync([ebook.Id, audiobook.Id], null, everything, Token)).Select(book => book.CoverUrl).Should().BeEquivalentTo([Drawn(ebook), Drawn(audiobook)]);
        (await books.GetDetailsAsync(ebook.Id, _reader, everything, Token))?.CoverUrl.Should().Be(Drawn(ebook));
        (await books.ListSeriesAsync(ebook.LibraryId, null, null, everything, null, Token)).Single().CoverUrl.Should().Be(Drawn(ebook));
        (await books.GetHistoryAsync(_reader, null, everything, 0, 10, Token)).Items.Select(entry => entry.CoverUrl).Should().BeEquivalentTo([Drawn(ebook), Drawn(audiobook)]);
        (await comics.GetSeriesItemsAsync([series.Id], null, everything, Token)).Single().CoverUrl.Should().Be(Drawn(series));
        (await comics.GetIssueItemsAsync([issue.Id], null, everything, Token)).Single().CoverUrl.Should().Be(Drawn(issue));
        (await comics.ListPublishersAsync(series.LibraryId, everything, Token)).Single().CoverUrl.Should().Be(Drawn(series));
        (await comics.SearchAsync(series.Title, null, everything, 10, Token)).Select(found => found.CoverUrl).Should().Contain(Drawn(series));
        (await comics.GetHistoryAsync(_reader, everything, 0, 10, Token)).Items.Single().CoverUrl.Should().Be(Drawn(issue));
        (await new ReadingStatsRepository(db).GetFinishedAsync(_reader, everything, Token)).Select(read => read.CoverUrl).Should().BeEquivalentTo([Drawn(ebook), Drawn(audiobook), Drawn(issue)]);

        var playlists = new PlaylistRepository(db);
        var seen = new PlaylistAccessFilter { ReadingTypes = PlaylistMediaTypes.Reading };
        (await playlists.GetPlaylistDetailsAsync(_playlist, _reader, seen))?.Items.Single().PosterUrl.Should().Be(Drawn(issue));
        var tile = (await playlists.GetPlaylistsAsync(_reader, seen)).Single().PosterUrls.Single();
        DrawnCoverAddress.TryParse(tile, out var onTile).Should().BeTrue();
        onTile.Should().Be(issue.Id);
    }

    [Fact]
    public async Task A_real_cover_takes_over_as_soon_as_there_is_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var (ebook, _, _, _) = await SeedAsync();
        await using var db = database.NewContext();
        var stored = await db.Books.FindAsync([ebook.Id], Token);
        Assert.NotNull(stored);
        stored.PosterUrl.Should().BeNull("a drawn cover is never stored");
        stored.PosterUrl = Real;
        await db.SaveChangesAsync(Token);

        (await new BookRepository(db, Credits).GetItemsAsync([ebook.Id], null, MediaAccessFilter.Everything, Token)).Single().CoverUrl.Should().Be(Real);
    }

    [Fact]
    public async Task A_cover_is_described_from_what_the_library_knows()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var (ebook, audiobook, series, issue) = await SeedAsync();
        await using var db = database.NewContext();
        var covers = new DrawnCoverRepository(db);

        (await covers.GetAsync(ebook.Id, Token)).Should().Be(new DrawnCover(DrawnCoverKind.EBook, ebook.Title, null, "Mara Ellison"));
        (await covers.GetAsync(audiobook.Id, Token)).Should().Be(new DrawnCover(DrawnCoverKind.Audiobook, audiobook.Title, null, "Mara Ellison"));
        (await covers.GetAsync(series.Id, Token)).Should().Be(new DrawnCover(DrawnCoverKind.Comic, series.Title, null, null));
        (await covers.GetAsync(issue.Id, Token)).Should().Be(new DrawnCover(DrawnCoverKind.Comic, series.Title, "#1", null));
        (await covers.GetAsync(Guid.NewGuid(), Token)).Should().BeNull();
    }

    [Fact]
    public async Task The_trash_shows_a_drawn_cover_too()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        var (ebook, _, _, _) = await SeedAsync();
        await using var db = database.NewContext();
        var stored = await db.Books.FindAsync([ebook.Id], Token);
        Assert.NotNull(stored);
        stored.MissingSince = DateTime.UtcNow;
        await db.SaveChangesAsync(Token);

        (await new MediaRepository(NullLogger<MediaRepository>.Instance, db).GetMissingMediaAsync()).Single(item => item.Id == ebook.Id).PosterUrl.Should().Be(Drawn(ebook));
    }

    [Fact]
    public async Task A_cover_the_spoiler_guard_hides_is_not_drawn_instead()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, "PostgreSQL is not configured.");
        await using var db = database.NewContext();
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Guarded " + _tag, Type = LibraryType.EBook, FolderPaths = ["/guarded"] };
        var shelf = new BookSeries { Name = "Guarded " + _tag, MatchKey = "guarded " + _tag };
        var books = Enumerable.Range(1, 3).Select(number => new Book { Id = Guid.NewGuid(), Title = $"Book {number} {_tag}", Format = BookFormat.EBook, Library = library, Series = shelf, SeriesPosition = number }).ToList();
        var reader = new UserProfile { Id = _reader, Name = "R", SpoilerGuard = true, User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" } };
        db.AddRange(books);
        db.Add(new UserReadingState { Profile = reader, MediaItem = books[0], Progress = 0.5 });
        db.Add(new Playlist
        {
            Id = _playlist, Name = "P", Profile = reader, MediaType = PlaylistMediaType.Books,
            Items = [new PlaylistItem { MediaItemId = books[2].Id, Order = 1 }, new PlaylistItem { MediaItemId = books[0].Id, Order = 2 }]
        });
        await db.SaveChangesAsync(Token);

        var shown = await new BookRepository(db, Credits).GetItemsAsync(books.ConvertAll(book => book.Id), _reader, MediaAccessFilter.Everything, Token);
        shown.Where(book => book.HidesSpoilers).Should().NotBeEmpty().And.OnlyContain(book => book.CoverUrl == null);
        shown.Single(book => book.Id == books[0].Id).CoverUrl.Should().Be(Drawn(books[0]));

        var tile = (await new PlaylistRepository(db).GetPlaylistsAsync(_reader, new PlaylistAccessFilter { ReadingTypes = PlaylistMediaTypes.Reading })).Single();
        tile.PosterUrls.Should().Equal(Drawn(books[0]));
    }
}
