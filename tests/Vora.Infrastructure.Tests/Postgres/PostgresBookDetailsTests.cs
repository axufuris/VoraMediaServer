using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresBookDetailsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _libraryId = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string Author => "Ada Example " + _tag;
    private static BookDetailsRepository Details(VoraDbContext db) => new(db, new ReferenceWriteGate());

    private async Task<Guid> AddBookAsync(Action<Book>? set = null)
    {
        await using var db = database.NewContext();
        if (!await db.MediaLibraries.AnyAsync(l => l.Id == _libraryId, Token)) db.MediaLibraries.Add(new MediaLibrary { Id = _libraryId, Name = "Books " + _tag, Type = LibraryType.Audiobook, FolderPaths = ["/books"] });
        var book = new Book { Title = "First Light", LibraryId = _libraryId, Format = BookFormat.Audiobook, LengthSeconds = 3600 };
        set?.Invoke(book);
        db.Books.Add(book);
        await db.SaveChangesAsync(Token);
        return book.Id;
    }

    private async Task SaveAsync(Guid bookId, string provider, BookMetadata match, bool isChosen = false, string? cover = null, BookChapterList? chapters = null)
    {
        await using var db = database.NewContext();
        await Details(db).SaveFoundAsync(bookId, provider, new FoundBook(match, cover, BookLanguages.CodeFor(match.Language), chapters, provider), isChosen, Token);
    }

    private BookMetadata Match(string? id = null) => new()
    {
        ProviderId = id ?? "B" + _tag,
        Title = "First Light: The Long Night",
        Subtitle = "The Long Night",
        Authors = [new BookPerson(Author)],
        Narrators = [new BookPerson("Nat Example " + _tag)],
        Series = [new BookSeriesPlace("The Lights " + _tag, "2.5")],
        Description = "From the catalog.",
        Publisher = "Catalog House",
        PublishedOn = new DateOnly(2019, 4, 2),
        Language = "english",
        Genres = ["Fantasy"],
        Rating = 4.4
    };

    private async Task<Book> ReadAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Books.AsNoTracking().Include(b => b.Series).Include(b => b.Cast).ThenInclude(c => c.Actor).FirstAsync(b => b.Id == id, Token);
    }

    private async Task<List<string>> SuppliedAsync(Guid id, string provider)
    {
        await using var db = database.NewContext();
        return await db.CatalogLinks.Where(l => l.MediaItemId == id && l.ProviderId == provider).Select(l => l.Supplied).FirstAsync(Token);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Two_books_matched_to_the_same_entry_become_editions_of_one_work_and_share_the_series()
    {
        var listened = await AddBookAsync(b => b.Work = new BookWork { Title = "First Light", MatchKey = "one|" + _tag });
        var read = await AddBookAsync(b =>
        {
            b.Title = "First Light and Other Lamps";
            b.Format = BookFormat.EBook;
            b.Work = new BookWork { Title = b.Title, MatchKey = "two|" + _tag };
        });
        var byHand = await AddBookAsync(b =>
        {
            b.Work = new BookWork { Title = "First Light", MatchKey = "three|" + _tag };
            b.WorkLinkSource = BookWorkLinkSource.Manual;
        });

        await SaveAsync(listened, "library", Match(_tag));
        await SaveAsync(read, "library", Match(_tag) with { Series = [] });
        await SaveAsync(byHand, "library", Match(_tag));

        var (first, second, third) = (await ReadAsync(listened), await ReadAsync(read), await ReadAsync(byHand));
        second.WorkId.Should().Be(first.WorkId);
        second.WorkLinkSource.Should().Be(BookWorkLinkSource.Provider);
        second.SeriesId.Should().Be(first.SeriesId);
        second.SeriesPosition.Should().Be(2.5m);
        Assert.NotEqual(first.WorkId, third.WorkId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_corrected_match_takes_the_book_out_of_the_work_the_wrong_one_put_it_in()
    {
        var (light, lamp) = ("First Light " + _tag, "Second Lamp " + _tag);
        Action<Book> Named(string title, BookFormat format) => b =>
        {
            (b.Title, b.Authors, b.Format) = (title, Author, format);
            b.Work = new BookWork { Title = title, MatchKey = $"{title}|{format}" };
        };
        var wrong = await AddBookAsync(Named(light, BookFormat.Audiobook));
        var right = await AddBookAsync(Named(lamp, BookFormat.Audiobook));
        var read = await AddBookAsync(Named(lamp, BookFormat.EBook));
        await SaveAsync(wrong, "library", Match("one" + _tag));
        await SaveAsync(read, "library", Match("one" + _tag));
        Assert.Equal((await ReadAsync(wrong)).WorkId, (await ReadAsync(read)).WorkId);

        await SaveAsync(read, "library", Match("two" + _tag));

        Assert.Equal((await ReadAsync(right)).WorkId, (await ReadAsync(read)).WorkId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Online_genres_replace_the_files_and_a_later_scan_keeps_them_unless_an_admin_locked_the_field()
    {
        var id = await AddBookAsync(b => b.MediaParts.Add(new MediaPart { FilePath = $"/books/{_tag}/a.m4b", PartNumber = 1 }));
        var locked = await AddBookAsync(b =>
        {
            b.GenreNames = ["Typed"];
            b.LockField(nameof(Book.GenreNames));
            b.MediaParts.Add(new MediaPart { FilePath = $"/books/{_tag}/b.m4b", PartNumber = 1 });
        });
        async Task ScanAsync(string file)
        {
            await using var db = database.NewContext();
            await new BookScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate()).SaveAsync(new AudiobookScanRecord
            {
                LibraryId = _libraryId,
                FolderPath = $"/books/{_tag}",
                Identity = new BookIdentity("First Light", null, [], [], null, null, null, null, null, false),
                Genres = ["Sea Stories"],
                Files = [new AudiobookFile($"/books/{_tag}/{file}", 10, new AudiobookFileFacts(3600, "aac", 2, 64000, []), AudiobookTags.None)],
                Chapters = []
            }, Token);
        }

        await ScanAsync("a.m4b");
        Assert.Equal(["Sea Stories"], (await ReadAsync(id)).GenreNames);
        await SaveAsync(id, "one", Match());
        Assert.Equal(["Fantasy"], (await ReadAsync(id)).GenreNames);
        await SaveAsync(id, "two", Match("OL1W") with { Genres = ["Second"] });
        Assert.Equal(["Fantasy"], (await ReadAsync(id)).GenreNames);
        await ScanAsync("a.m4b");
        Assert.Equal(["Fantasy"], (await ReadAsync(id)).GenreNames);

        await ScanAsync("b.m4b");
        await SaveAsync(locked, "one", Match());
        Assert.Equal(["Typed"], (await ReadAsync(locked)).GenreNames);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_rating_from_a_handful_of_people_is_left_out()
    {
        var few = await AddBookAsync();
        var many = await AddBookAsync();

        await SaveAsync(few, "one", Match() with { RatingCount = 1 });
        await SaveAsync(many, "one", Match() with { RatingCount = 238 });

        Assert.Null((await ReadAsync(few)).ThirdPartyRating1);
        Assert.Equal(8.8m, (await ReadAsync(many)).ThirdPartyRating1);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task What_the_files_lack_is_filled_in_and_what_they_say_is_kept()
    {
        var id = await AddBookAsync(b => b.Overview = "From the file.");

        await SaveAsync(id, "one", Match(), cover: "/api/artwork/custom/book_cover_a.jpg");

        var book = await ReadAsync(id);
        Assert.Equal(("First Light", "From the file.", "Catalog House", "en"), (book.Title, book.Overview, book.Publisher, book.Language));
        Assert.Equal((Author, 2.5m, "The Lights " + _tag), (book.Authors, book.SeriesPosition, book.Series?.Name));
        Assert.Equal((8.8m, "one", "/api/artwork/custom/book_cover_a.jpg"), (book.ThirdPartyRating1, book.ThirdPartyRating1Name, book.PosterUrl));
        Assert.Equal(["Fantasy"], book.GenreNames);
        Assert.Equal(2, book.Cast.Count);
        Assert.DoesNotContain(BookDetail.Overview, await SuppliedAsync(id, "one"));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_second_source_fills_only_the_gaps_and_a_refresh_updates_its_own()
    {
        var id = await AddBookAsync();
        await SaveAsync(id, "one", Match() with { Description = null });
        await SaveAsync(id, "two", Match("OL1W") with { Publisher = "Other House", Description = "From two." });
        await SaveAsync(id, "one", Match() with { Publisher = "New House", Description = "From one." });

        var book = await ReadAsync(id);
        Assert.Equal(("New House", "From two."), (book.Publisher, book.Overview));
        Assert.Equal([BookDetail.Overview], await SuppliedAsync(id, "two"));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_locked_field_is_left_alone_but_a_match_picked_by_hand_replaces_it_and_stays()
    {
        var id = await AddBookAsync(b =>
        {
            b.Publisher = null;
            b.LockField(nameof(Book.Publisher));
        });
        await SaveAsync(id, "one", Match() with { Subtitle = "Wrong", Title = "Wrong" });
        Assert.Null((await ReadAsync(id)).Publisher);

        await SaveAsync(id, "two", new BookMetadata { ProviderId = "OL2W" + _tag, Title = "Second Light", Authors = [new BookPerson("Bea Example " + _tag)], Publisher = "Right House" }, isChosen: true);

        var book = await ReadAsync(id);
        Assert.Equal(("Second Light", "Right House", "Bea Example " + _tag), (book.Title, book.Publisher, book.Authors));
        Assert.Equal((null, null, null), (book.Subtitle, book.Overview, book.Narrators));
        Assert.Null(book.SeriesId);
        Assert.True(book.IsLocked(nameof(Book.Title)));
        Assert.True(book.IsLocked(nameof(Book.Cast)));
        await using var db = database.NewContext();
        Assert.Equal(["two"], await db.CatalogLinks.Where(l => l.MediaItemId == id).Select(l => l.ProviderId).ToListAsync(Token));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_is_due_until_every_source_has_answered_and_again_after_a_while_without_a_match()
    {
        var id = await AddBookAsync();
        await using var db = database.NewContext();
        var details = Details(db);
        var monthAgo = DateTime.UtcNow.AddDays(-30);
        Task<List<Guid>> DueAsync(DateTime askAgainBefore, DateTime? refreshedBefore = null) => details.GetDueAsync(_libraryId, ["one", "two"], askAgainBefore, refreshedBefore, Token);

        Assert.Equal([id], await DueAsync(monthAgo));
        await details.SaveNotFoundAsync(id, "one", Token);
        Assert.Equal([id], await DueAsync(monthAgo));
        await SaveAsync(id, "two", Match());
        Assert.Empty(await DueAsync(monthAgo));
        Assert.Equal([id], await DueAsync(DateTime.UtcNow.AddMinutes(1)));
        Assert.Equal([id], await DueAsync(monthAgo, DateTime.UtcNow.AddMinutes(1)));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_changed_file_takes_back_its_own_details_keeps_the_rest_and_asks_again_where_nothing_matched()
    {
        var id = await AddBookAsync(b => b.MediaParts.Add(new MediaPart { FilePath = $"/books/{_tag}/a.m4b", PartNumber = 1 }));
        var chapters = new BookChapterList { Asin = "B000000001", Duration = TimeSpan.FromHours(1), IsAccurate = true, Chapters = [new BookChapter("One", TimeSpan.Zero, TimeSpan.FromMinutes(20)), new BookChapter("Two", TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(40))] };
        await SaveAsync(id, "one", Match(), chapters: chapters);
        await using (var db = database.NewContext()) await Details(db).SaveNotFoundAsync(id, "two", Token);

        await using (var db = database.NewContext())
        {
            var scans = new BookScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());
            await scans.SaveAsync(new AudiobookScanRecord
            {
                LibraryId = _libraryId,
                FolderPath = $"/books/{_tag}",
                Identity = new BookIdentity("First Light", null, [], [], null, null, null, null, null, false),
                Publisher = "File House",
                Files = [new AudiobookFile($"/books/{_tag}/a.m4b", 10, new AudiobookFileFacts(3600, "aac", 2, 64000, []), AudiobookTags.None)],
                Chapters = []
            }, Token);
        }

        var book = await ReadAsync(id);
        Assert.Equal(("File House", "From the catalog.", Author), (book.Publisher, book.Overview, book.Authors));
        var supplied = await SuppliedAsync(id, "one");
        Assert.DoesNotContain(BookDetail.Publisher, supplied);
        Assert.Contains(BookDetail.Authors, supplied);
        await using var after = database.NewContext();
        Assert.Equal(["One", "Two"], await after.MediaChapters.Where(c => c.MediaItemId == id).OrderBy(c => c.Position).Select(c => c.Title).ToListAsync(Token));
        Assert.False(await after.CatalogLinks.AnyAsync(l => l.MediaItemId == id && l.ProviderId == "two", Token));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_that_cannot_be_saved_leaves_nothing_behind()
    {
        await AddBookAsync();
        EbookScanRecord Scanned(string container) => new()
        {
            LibraryId = _libraryId,
            FolderPath = $"/books/{_tag}",
            Identity = new BookIdentity($"Half Saved {_tag}", null, [$"Nell {_tag}"], [], $"Halves {_tag}", 1, null, null, null, false),
            FilePath = $"/books/{_tag}/half.epub",
            SizeBytes = 10,
            Container = container
        };
        async Task<int[]> StoredAsync()
        {
            await using var read = database.NewContext();
            return
            [
                await read.BookWorks.CountAsync(w => w.Title == $"Half Saved {_tag}", Token),
                await read.BookSeries.CountAsync(s => s.Name == $"Halves {_tag}", Token),
                await read.Actors.CountAsync(a => a.Name == $"Nell {_tag}", Token),
                await read.Books.CountAsync(b => b.Title == $"Half Saved {_tag}", Token)
            ];
        }

        await using var db = database.NewContext();
        var scans = new BookScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());

        await Assert.ThrowsAsync<DbUpdateException>(() => scans.SaveAsync(Scanned(new string('x', 40)), Token));
        var afterFailure = await StoredAsync();
        Assert.Equal([0, 0, 0, 0], afterFailure);

        await scans.SaveAsync(Scanned("epub"), Token);
        var afterSuccess = await StoredAsync();
        Assert.Equal([1, 1, 1, 1], afterSuccess);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_author_gets_a_picture_and_a_biography_with_credit()
    {
        var id = await AddBookAsync();
        await SaveAsync(id, "one", Match());
        await using var db = database.NewContext();
        var details = Details(db);
        var author = Assert.Single((await details.GetAsync(id, Token))?.Authors ?? []);

        await details.SaveAuthorAsync(author.Id, "one", new FoundAuthor(new BookAuthorMetadata { ProviderId = "A1", Name = Author, Biography = "Wrote books." }, "/api/artwork/custom/book_cover_b.jpg"), Token);

        var credits = Substitute.For<ICatalogCredits>();
        var person = await new BookRepository(db, credits).GetPersonAsync(author.Id, MediaAccessFilter.Everything, Token);
        Assert.Equal(("Wrote books.", "/api/artwork/custom/book_cover_b.jpg", 1), (person?.Biography, person?.ImageUrl, person?.Books));
        credits.Received(1).For(Arg.Is<IEnumerable<CreditedSource>>(s => s.Single().ProviderId == "one"));
        Assert.True(Assert.Single((await details.GetAsync(id, Token))?.Authors ?? []).IsComplete);
    }
}
