using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.Editing;
using Vora.Application.Books.Joining;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Comics.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups;
using Vora.Infrastructure.Backups.Sections;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Infrastructure.Tests.Backups;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingEditTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _bookLibraryId = Guid.NewGuid();
    private readonly Guid _comicLibraryId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _otherProfileId = Guid.NewGuid();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly IArtworkThumbnailService _thumbnails = Substitute.For<IArtworkThumbnailService>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string Author => "Ada Example " + _tag;
    private string PenName => "A. Example " + _tag;

    private async Task SeedAsync()
    {
        await using var db = database.NewContext();
        var account = new User { Email = _tag + "@example.com", DisplayName = "Reader" };
        db.AddRange(
            new MediaLibrary { Id = _bookLibraryId, Name = "Books " + _tag, Type = LibraryType.EBook, FolderPaths = ["/books"] },
            new MediaLibrary { Id = _comicLibraryId, Name = "Comics " + _tag, Type = LibraryType.Comic, FolderPaths = ["/comics"] },
            account,
            new UserProfile { Id = _profileId, Name = "Sam", UserId = account.Id },
            new UserProfile { Id = _otherProfileId, Name = "Kim", UserId = account.Id });
        await db.SaveChangesAsync(Token);
    }

    private async Task<T> ManageAsync<T>(Func<ReadingEditManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        var gate = new ReferenceWriteGate();
        var comics = new ComicScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), gate);
        return await act(new ReadingEditManager(new ReadingEditRepository(db, gate), new ReadingNameRepository(db, gate), comics, _thumbnails, _tasks, Substitute.For<IClientNotifier>()));
    }

    private async Task<Guid> ScanBookAsync(string title, string author, string? series = null, decimal? position = null, string? publisher = null, string folder = "read")
    {
        await using var db = database.NewContext();
        var saved = await new BookScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate()).SaveAsync(new EbookScanRecord
        {
            LibraryId = _bookLibraryId,
            FolderPath = $"/books/{_tag}/{folder}/{title}",
            FilePath = $"/books/{_tag}/{folder}/{title}/book.epub",
            SizeBytes = 10,
            Container = "epub",
            Publisher = publisher,
            Identity = new BookIdentity(title, null, [author], [], series, position, 2020, null, null, false)
        }, Token);
        return saved.Id;
    }

    private async Task<Guid> ScanComicAsync(string series, int number, int? year = 2016, string folder = "a", ComicInfo? info = null)
    {
        await using var db = database.NewContext();
        var repository = new ComicScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());
        var saved = await repository.SaveAsync(new ComicScanRecord
        {
            LibraryId = _comicLibraryId,
            FilePath = $"/comics/{_tag}/{folder}/{series} {number:D3}.cbz",
            SizeBytes = 10,
            Container = "cbz",
            PageCount = 20,
            Info = info,
            Identity = new ComicIdentity
            {
                Series = series,
                SeriesKey = BookNames.TitleKey(series),
                Title = $"{series} #{number}",
                IssueKey = $"i{number}",
                Kind = ComicIssueKind.Issue,
                RunYear = year,
                Number = number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                SortNumber = number
            }
        }, Token);
        foreach (var id in saved.ChangedSeriesIds) await repository.RefreshSeriesAsync(id, Token);
        return saved.Id;
    }

    private async Task<Book> BookAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Books.AsNoTracking().Include(b => b.Series).Include(b => b.Cast).ThenInclude(c => c.Actor).FirstAsync(b => b.Id == id, Token);
    }

    private async Task<ComicIssue?> IssueAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.ComicIssues.AsNoTracking().AsSplitQuery().Include(i => i.MediaParts).Include(i => i.ComicSeries).Include(i => i.Cast).ThenInclude(c => c.Actor).OrderBy(i => i.Id).FirstOrDefaultAsync(i => i.Id == id, Token);
    }

    private async Task<BookEdits> BookEditsAsync(Guid id) => await ManageAsync(m => m.GetBookAsync(id, Token)) ?? throw new InvalidOperationException("No such book.");

    private async Task AddAsync(params object[] rows)
    {
        await using var db = database.NewContext();
        db.AddRange(rows);
        await db.SaveChangesAsync(Token);
    }

    private static Guid PersonId(Book book) => book.Cast.Single().ActorId;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task What_an_admin_typed_survives_a_scan_and_is_no_longer_credited_to_a_source()
    {
        await SeedAsync();
        var id = await ScanBookAsync("First Light", Author, "The Lights " + _tag, 1, "File House");
        await AddAsync(new CatalogLink { MediaItemId = id, ProviderId = "one", ExternalId = "1", Supplied = [BookDetail.Publisher, BookDetail.Overview] });

        var edits = await BookEditsAsync(id);
        edits.Title = "  First Light, Revised ";
        edits.Publisher = "Typed House";
        edits.Authors = [Author, "Bo Second " + _tag];
        edits.SeriesName = "Typed Series " + _tag;
        edits.SeriesPosition = 2.5m;
        edits.AgeRating = "Teen 13+";
        edits.Genres = ["Sea Stories", "sea stories"];
        edits.LockedFields = ["Title", "publisher", "Cast", "Series", "ContentRating", "GenreNames", "FilePath"];
        Assert.True(await ManageAsync(m => m.SaveBookAsync(id, edits, Token)));
        await ScanBookAsync("First Light", Author, "The Lights " + _tag, 1, "File House");

        var book = await BookAsync(id);
        Assert.Equal("First Light, Revised", book.Title);
        Assert.Equal(BookNames.SortTitle("First Light, Revised"), book.SortTitle);
        Assert.Equal("Typed House", book.Publisher);
        Assert.Equal($"{Author}, Bo Second {_tag}", book.Authors);
        Assert.Equal("Typed Series " + _tag, book.Series?.Name);
        Assert.Equal(2.5m, book.SeriesPosition);
        Assert.Equal("Teen 13+", book.ContentRating);
        Assert.Equal(["Sea Stories"], book.GenreNames);
        Assert.Equal(["Title", "ContentRating", "Publisher", "GenreNames", "Series", "Cast"], book.LockedFields);
        await using var db = database.NewContext();
        Assert.Equal([BookDetail.Overview], (await db.CatalogLinks.SingleAsync(l => l.MediaItemId == id, Token)).Supplied);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Saving_without_changes_changes_nothing()
    {
        await SeedAsync();
        var id = await ScanBookAsync("First Light", Author, "The Lights " + _tag, 1);
        var before = await BookAsync(id);

        Assert.True(await ManageAsync(async m => await m.SaveBookAsync(id, await BookEditsAsync(id), Token)));

        var after = await BookAsync(id);
        Assert.Equal((before.Title, before.SortTitle, before.SeriesId, before.SeriesPosition, before.Authors), (after.Title, after.SortTitle, after.SeriesId, after.SeriesPosition, after.Authors));
        Assert.Empty(after.LockedFields);
        _thumbnails.DidNotReceiveWithAnyArgs().RemoveThumbnailsForSource(Arg.Any<string>());
        Assert.False(await ManageAsync(m => m.SaveBookAsync(Guid.NewGuid(), new BookEdits { Title = "Nothing" }, Token)));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_new_cover_replaces_the_old_one_and_its_thumbnails()
    {
        await SeedAsync();
        var id = await ScanBookAsync("First Light", Author);
        var edits = await BookEditsAsync(id);
        edits.CoverUrl = "/api/artwork/custom/new.jpg";
        await ManageAsync(m => m.SaveBookAsync(id, edits, Token));
        edits.CoverUrl = "/api/artwork/custom/newer.jpg";
        await ManageAsync(m => m.SaveBookAsync(id, edits, Token));

        var book = await BookAsync(id);
        Assert.Equal(("/api/artwork/custom/newer.jpg", "/api/artwork/custom/newer.jpg"), (book.PosterUrl, book.OriginalPosterUrl));
        _thumbnails.Received(1).RemoveThumbnailsForSource("/api/artwork/custom/new.jpg");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Merged_book_series_stay_together_after_a_scan_and_split_again_when_the_name_is_removed()
    {
        await SeedAsync();
        var first = await ScanBookAsync("One", Author, "The Lights " + _tag, 1);
        var second = await ScanBookAsync("Two", Author, "Lights Saga " + _tag, 2);
        var (kept, merged) = ((await BookAsync(first)).SeriesId ?? Guid.Empty, (await BookAsync(second)).SeriesId ?? Guid.Empty);
        await AddAsync(
            new ProfileFavorite { ProfileId = _profileId, BookSeriesId = kept }, new ProfileFavorite { ProfileId = _profileId, BookSeriesId = merged },
            new ProfileFavorite { ProfileId = _otherProfileId, BookSeriesId = merged });

        Assert.Equal(NameChange.NotAllowed, await ManageAsync(m => m.MergeAsync(NamedKind.BookSeries, kept, kept, Token)));
        Assert.Equal(NameChange.NotFound, await ManageAsync(m => m.MergeAsync(NamedKind.BookSeries, kept, Guid.NewGuid(), Token)));
        Assert.Equal(NameChange.Done, await ManageAsync(m => m.MergeAsync(NamedKind.BookSeries, kept, merged, Token)));
        await ScanBookAsync("Two", Author, "Lights Saga " + _tag, 2);

        Assert.Equal(kept, (await BookAsync(second)).SeriesId);
        await using (var db = database.NewContext())
        {
            Assert.Equal(2, await db.ProfileFavorites.CountAsync(f => f.BookSeriesId == kept, Token));
            Assert.False(await db.BookSeries.AnyAsync(s => s.Id == merged, Token));
        }

        var names = await ManageAsync(m => m.GetNamesAsync(NamedKind.BookSeries, kept, Token));
        var other = Assert.Single(names?.OtherNames ?? []);
        Assert.Equal("Lights Saga " + _tag, other.Name);
        Assert.True(await ManageAsync(m => m.ForgetNameAsync(NamedKind.BookSeries, kept, other.Id, Token)));
        Assert.False(await ManageAsync(m => m.ForgetNameAsync(NamedKind.BookSeries, kept, other.Id, Token)));
        _tasks.Received(1).QueueScanLibrary(_bookLibraryId);
        await using (var db = database.NewContext()) Assert.Null((await db.MediaParts.SingleAsync(p => p.MediaItemId == second, Token)).LastAnalyzedAt);

        await ScanBookAsync("Two", Author, "Lights Saga " + _tag, 2);
        Assert.NotEqual(kept, (await BookAsync(second)).SeriesId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_renamed_book_series_keeps_its_name_and_takes_books_filed_under_either_name()
    {
        await SeedAsync();
        var first = await ScanBookAsync("One", Author, "The Lights " + _tag, 1);
        var id = (await BookAsync(first)).SeriesId ?? Guid.Empty;

        Assert.Equal(NameChange.Done, await ManageAsync(m => m.RenameAsync(NamedKind.BookSeries, id, "Northern Lights " + _tag, Token)));
        await ScanBookAsync("One", Author, "The Lights " + _tag, 1);
        var second = await ScanBookAsync("Two", Author, "Northern Lights " + _tag, 2);

        Assert.Equal((id, "Northern Lights " + _tag), ((await BookAsync(first)).SeriesId, (await BookAsync(first)).Series?.Name));
        Assert.Equal(id, (await BookAsync(second)).SeriesId);
        Assert.Equal(NameChange.NotAllowed, await ManageAsync(m => m.RenameAsync(NamedKind.BookSeries, id, "  ", Token)));
        Assert.Empty((await ManageAsync(m => m.GetNamesAsync(NamedKind.BookSeries, id, Token)))?.OtherNames ?? [new OtherNameVM()]);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Merged_authors_share_their_books_series_and_favorites_and_stay_merged()
    {
        await SeedAsync();
        var first = await ScanBookAsync("One", Author, "The Lights " + _tag, 1);
        var second = await ScanBookAsync("Two", PenName, "The Lamps " + _tag, 2);
        var (kept, merged) = (PersonId(await BookAsync(first)), PersonId(await BookAsync(second)));
        Assert.NotEqual((await BookAsync(first)).SeriesId, (await BookAsync(second)).SeriesId);
        await AddAsync(new ProfileFavorite { ProfileId = _profileId, ActorId = merged });

        Assert.Equal(NameChange.InUse, await ManageAsync(m => m.AddNameAsync(kept, PenName, Token)));
        Assert.Equal(NameChange.InUse, await ManageAsync(m => m.RenameAsync(NamedKind.Person, kept, PenName, Token)));
        Assert.Equal(NameChange.Done, await ManageAsync(m => m.MergeAsync(NamedKind.Person, kept, merged, Token)));
        await ScanBookAsync("Two", PenName, "The Lamps " + _tag, 2);
        var third = await ScanBookAsync("Three", PenName, "The Lights " + _tag, 3);

        foreach (var id in new[] { second, third })
        {
            var book = await BookAsync(id);
            Assert.Equal((kept, Author), (PersonId(book), book.Authors));
        }
        Assert.Equal((await BookAsync(first)).SeriesId, (await BookAsync(third)).SeriesId);
        await using var db = database.NewContext();
        Assert.False(await db.Actors.AnyAsync(a => a.Id == merged, Token));
        Assert.Equal(1, await db.ProfileFavorites.CountAsync(f => f.ActorId == kept, Token));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Someone_credited_twice_on_one_book_keeps_both_roles()
    {
        await SeedAsync();
        var id = await ScanBookAsync("One", Author);
        var edits = await BookEditsAsync(id);
        edits.Narrators = [PenName];
        await ManageAsync(m => m.SaveBookAsync(id, edits, Token));
        var cast = (await BookAsync(id)).Cast;
        var (writer, reader) = (cast.Single(c => c.Roles == MediaCastRole.Author).ActorId, cast.Single(c => c.Roles == MediaCastRole.Narrator).ActorId);

        await ManageAsync(m => m.MergeAsync(NamedKind.Person, writer, reader, Token));

        var book = await BookAsync(id);
        Assert.Equal((writer, MediaCastRole.Author | MediaCastRole.Narrator), (book.Cast.Single().ActorId, book.Cast.Single().Roles));
        Assert.Equal((Author, Author), (book.Authors, book.Narrators));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Someone_who_also_acts_keeps_their_film_credits_when_their_books_move()
    {
        await SeedAsync();
        var first = await ScanBookAsync("One", Author);
        var second = await ScanBookAsync("Two", PenName);
        var (kept, merged) = (PersonId(await BookAsync(first)), PersonId(await BookAsync(second)));
        var film = new Movie { Title = "Film " + _tag, LibraryId = _bookLibraryId };
        await AddAsync(film, new MediaCastMember { ActorId = merged, MediaItemId = film.Id, Roles = MediaCastRole.Actor });

        await ManageAsync(m => m.MergeAsync(NamedKind.Person, kept, merged, Token));

        await using var db = database.NewContext();
        Assert.Equal(film.Id, (await db.MediaCastMembers.SingleAsync(c => c.ActorId == merged, Token)).MediaItemId);
        Assert.Equal(kept, PersonId(await BookAsync(second)));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_pen_name_finds_the_same_person_and_a_rename_is_kept_by_later_scans()
    {
        await SeedAsync();
        var first = await ScanBookAsync("One", Author);
        var id = PersonId(await BookAsync(first));

        Assert.Equal(NameChange.Done, await ManageAsync(m => m.AddNameAsync(id, PenName, Token)));
        Assert.Equal(NameChange.NotAllowed, await ManageAsync(m => m.AddNameAsync(id, Author.ToUpperInvariant(), Token)));
        Assert.Equal(id, PersonId(await BookAsync(await ScanBookAsync("Two", PenName))));

        Assert.Equal(NameChange.Done, await ManageAsync(m => m.RenameAsync(NamedKind.Person, id, "Ada B. Example " + _tag, Token)));
        await ScanBookAsync("One", Author);
        var book = await BookAsync(first);
        Assert.Equal((id, "Ada B. Example " + _tag), (PersonId(book), book.Authors));
        Assert.Equal([PenName, Author], (await ManageAsync(m => m.GetNamesAsync(NamedKind.Person, id, Token)))?.OtherNames.Select(n => n.Name));

        Assert.Equal(NameChange.Done, await ManageAsync(m => m.RenameAsync(NamedKind.Person, id, Author, Token)));
        Assert.Equal([PenName, "Ada B. Example " + _tag], (await ManageAsync(m => m.GetNamesAsync(NamedKind.Person, id, Token)))?.OtherNames.Select(n => n.Name));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Merged_comic_series_join_runs_and_double_issues_without_losing_a_readers_place()
    {
        await SeedAsync();
        var one = await ScanComicAsync("Harbor Watch", 1);
        var copyOfOne = await ScanComicAsync("Harbour Watch", 1, folder: "b");
        var two = await ScanComicAsync("Harbour Watch", 2, folder: "b");
        var old = await ScanComicAsync("Harbour Watch", 1, 1988, "c");
        var (kept, merged) = ((await IssueAsync(one))?.ComicSeriesId ?? Guid.Empty, (await IssueAsync(two))?.ComicSeriesId ?? Guid.Empty);
        await AddAsync(
            new UserReadingState { ProfileId = _profileId, MediaItemId = one, PageIndex = 3, Progress = 0.2, LastReadAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new UserReadingState { ProfileId = _profileId, MediaItemId = copyOfOne, PageIndex = 12, Progress = 0.6, IsFinished = true, TimesFinished = 2, LastReadAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc) },
            new UserReadingState { ProfileId = _otherProfileId, MediaItemId = copyOfOne, PageIndex = 5 },
            new ProfileFavorite { ProfileId = _profileId, MediaItemId = merged });

        Assert.Equal(NameChange.Done, await ManageAsync(m => m.MergeAsync(NamedKind.ComicSeries, kept, merged, Token)));

        Assert.Null(await IssueAsync(copyOfOne));
        Assert.Equal(2, (await IssueAsync(one))?.MediaParts.Count);
        Assert.Equal(("Harbor Watch #2", kept), ((await IssueAsync(two))?.Title, (await IssueAsync(two))?.ComicSeriesId));
        Assert.Equal(kept, (await IssueAsync(old))?.ComicSeriesId);
        await using (var db = database.NewContext())
        {
            Assert.Equal(2, await db.ComicRuns.CountAsync(r => r.ComicSeriesId == kept, Token));
            Assert.False(await db.ComicSeries.AnyAsync(s => s.Id == merged, Token));
            var place = await db.UserReadingStates.SingleAsync(s => s.ProfileId == _profileId && s.MediaItemId == one, Token);
            Assert.Equal((12, true, 2), (place.PageIndex, place.IsFinished, place.TimesFinished));
            Assert.Equal(5, (await db.UserReadingStates.SingleAsync(s => s.ProfileId == _otherProfileId && s.MediaItemId == one, Token)).PageIndex);
            Assert.Equal(kept, (await db.ProfileFavorites.SingleAsync(f => f.ProfileId == _profileId, Token)).MediaItemId);
            Assert.Equal(1988, (await db.ComicSeries.SingleAsync(s => s.Id == kept, Token)).StartYear);
        }

        await ScanComicAsync("Harbour Watch", 2, folder: "b");
        Assert.Equal(("Harbor Watch #2", kept), ((await IssueAsync(two))?.Title, (await IssueAsync(two))?.ComicSeriesId));
        await ScanComicAsync("Harbour Watch", 1, folder: "b");
        Assert.Equal(2, (await IssueAsync(one))?.MediaParts.Count);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_renamed_comic_series_renames_its_issues_but_not_one_an_admin_titled()
    {
        await SeedAsync();
        var one = await ScanComicAsync("Harbor Watch", 1);
        var two = await ScanComicAsync("Harbor Watch", 2);
        var issue = await ManageAsync(m => m.GetComicIssueAsync(two, Token)) ?? throw new InvalidOperationException("No such issue.");
        issue.Title = "The Big One";
        issue.Credits.Single(c => c.Role == nameof(MediaCastRole.Writer)).Names = [Author];
        issue.LockedFields = ["Title", "Cast"];
        Assert.True(await ManageAsync(m => m.SaveComicIssueAsync(two, issue, Token)));

        var seriesId = (await IssueAsync(one))?.ComicSeriesId ?? Guid.Empty;
        var series = await ManageAsync(m => m.GetComicSeriesAsync(seriesId, Token)) ?? throw new InvalidOperationException("No such series.");
        series.Title = "Harbor Watch: Night Shift";
        series.Publisher = "Typed House";
        series.LockedFields = ["Title", "Publisher"];
        Assert.True(await ManageAsync(m => m.SaveComicSeriesAsync(seriesId, series, Token)));
        await ScanComicAsync("Harbor Watch", 1);
        await ScanComicAsync("Harbor Watch", 2);
        var three = await ScanComicAsync("Harbor Watch Night Shift", 3);

        Assert.Equal("Harbor Watch: Night Shift #1", (await IssueAsync(one))?.Title);
        Assert.Equal(("The Big One", Author), ((await IssueAsync(two))?.Title, (await IssueAsync(two))?.Writers));
        var third = await IssueAsync(three);
        Assert.Equal((seriesId, "Harbor Watch: Night Shift", "Typed House"), (third?.ComicSeriesId, third?.ComicSeries.Title, third?.ComicSeries.Publisher));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Comic_series_from_different_libraries_are_not_merged()
    {
        await SeedAsync();
        var one = (await IssueAsync(await ScanComicAsync("Harbor Watch", 1)))?.ComicSeriesId ?? Guid.Empty;
        var elsewhere = new ComicSeries { Title = "Harbour Watch", SeriesKey = "harbourwatch", LibraryId = _bookLibraryId };
        await AddAsync(elsewhere);

        Assert.Equal(NameChange.NotAllowed, await ManageAsync(m => m.MergeAsync(NamedKind.ComicSeries, one, elsewhere.Id, Token)));
    }

    private async Task<T> DatabaseAsync<T>(Func<VoraDbContext, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(db);
    }

    private async Task CreditAsync(Guid bookId, string provider, string authorId, string name)
    {
        await using var db = database.NewContext();
        var match = new BookMetadata { ProviderId = bookId.ToString("N"), Title = "Found", Authors = [new BookPerson(name, authorId)] };
        await new BookDetailsRepository(db, new ReferenceWriteGate()).SaveFoundAsync(bookId, provider, new FoundBook(match, null, null, null, provider), false, Token);
    }

    private Task<Guid> AuthorOfAsync(Guid bookId) => DatabaseAsync(db => db.MediaCastMembers.Where(c => c.MediaItemId == bookId).Select(c => c.ActorId).FirstAsync(Token));

    private Task<int> JoinAsync() => DatabaseAsync(db => new ReadingJoiner(db, new ReferenceWriteGate(), NullLogger<ReadingJoiner>.Instance).JoinAsync(Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Authors_a_catalog_lists_as_one_person_join_by_themselves_until_an_admin_splits_them()
    {
        await SeedAsync();
        var (one, two, three) = (await ScanBookAsync("One", Author), await ScanBookAsync("Two", Author), await ScanBookAsync("Three", PenName));
        await CreditAsync(one, "library", "P" + _tag, Author);
        await CreditAsync(three, "library", "P" + _tag, Author);

        Assert.Equal(1, await JoinAsync());
        Assert.Equal(await AuthorOfAsync(one), await AuthorOfAsync(three));
        Assert.Equal(0, await JoinAsync());

        var names = await ManageAsync(async m => await m.GetNamesAsync(NamedKind.Person, await AuthorOfAsync(one), Token)) ?? throw new InvalidOperationException("No such person.");
        await ManageAsync(async m => await m.ForgetNameAsync(NamedKind.Person, await AuthorOfAsync(one), names.OtherNames.Single().Id, Token));
        await ScanBookAsync("Three", PenName);
        await CreditAsync(three, "library", "P" + _tag, Author);
        Assert.NotEqual(await AuthorOfAsync(one), await AuthorOfAsync(three));
        Assert.Equal(0, await JoinAsync());

        await ManageAsync(async m => await m.MergeAsync(NamedKind.Person, await AuthorOfAsync(one), await AuthorOfAsync(three), Token));
        Assert.Equal(await AuthorOfAsync(one), await AuthorOfAsync(three));
        Assert.False(await DatabaseAsync(db => db.KeptApart.AnyAsync(k => k.MatchKey.EndsWith(_tag) || k.OtherKey.EndsWith(_tag), Token)));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_joined_name_with_initials_is_known_again_with_and_without_spaces()
    {
        await SeedAsync();
        var (one, two) = (await ScanBookAsync("One", "Ada Bea Lamp" + _tag), await ScanBookAsync("Two", $"A. B. Lamp{_tag}"));
        await CreditAsync(one, "library", "P" + _tag, "Ada Bea Lamp" + _tag);
        await CreditAsync(two, "library", "P" + _tag, "Ada Bea Lamp" + _tag);

        Assert.Equal(1, await JoinAsync());
        await ScanBookAsync("Two", $"A. B. Lamp{_tag}");
        var three = await ScanBookAsync("Three", $"A.B. Lamp{_tag}");

        Assert.Equal(await AuthorOfAsync(one), await AuthorOfAsync(two));
        Assert.Equal(await AuthorOfAsync(one), await AuthorOfAsync(three));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Different_authors_stay_apart()
    {
        await SeedAsync();
        var (one, other) = (await ScanBookAsync("One", Author), await ScanBookAsync("Two", "Bea Example " + _tag));
        var sameInitial = await ScanBookAsync("Three", PenName);
        await CreditAsync(one, "library", "P" + _tag, Author);
        await CreditAsync(other, "library", "P" + _tag, "Bea Example " + _tag);
        await CreditAsync(sameInitial, "library", "Q" + _tag, PenName);

        Assert.Equal(0, await JoinAsync());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_split_series_joins_by_itself_until_an_admin_takes_the_name_away()
    {
        await SeedAsync();
        var (one, two) = (await ScanBookAsync("One", Author, $"{_tag} Moon Diary", 1), await ScanBookAsync("Two", Author, $"{_tag} Moon Diary", 2));
        var three = await ScanBookAsync("Three", Author, $"{_tag} Moon Diarys", 3);
        var clash = await ScanBookAsync("Four", Author, $"{_tag} Moons Diary", 2);
        await ScanBookAsync("Five", Author, $"{_tag} Moons Diary", 3);

        Assert.Equal(1, await JoinAsync());
        var kept = (await BookAsync(one)).SeriesId ?? Guid.Empty;
        Assert.Equal(kept, (await BookAsync(three)).SeriesId);
        Assert.NotEqual(kept, (await BookAsync(clash)).SeriesId);
        await ScanBookAsync("Three", Author, $"{_tag} Moon Diarys", 3);
        Assert.Equal(kept, (await BookAsync(three)).SeriesId);

        var names = await ManageAsync(m => m.GetNamesAsync(NamedKind.BookSeries, kept, Token)) ?? throw new InvalidOperationException("No such series.");
        await ManageAsync(m => m.ForgetNameAsync(NamedKind.BookSeries, kept, names.OtherNames.Single().Id, Token));
        await ScanBookAsync("Three", Author, $"{_tag} Moon Diarys", 3);
        Assert.NotEqual(kept, (await BookAsync(three)).SeriesId);
        Assert.Equal(0, await JoinAsync());

        var archive = new MemoryBackupArchive();
        await DatabaseAsync(async db => { await Names(db).WriteAsync(archive, Token); return true; });
        await DatabaseAsync(db => db.KeptApart.ExecuteDeleteAsync(Token));
        await DatabaseAsync(db => Names(db).ReadAsync(archive, Token));
        Assert.Equal(0, await JoinAsync());
        Assert.Equal(kept, (await BookAsync(two)).SeriesId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_numbered_in_two_ways_joins_and_keeps_one_numbering_after_later_scans()
    {
        await SeedAsync();
        var (name, other) = ($"{_tag} Harbor", $"The Chronicles of {_tag} Harbor");
        string[] titles = ["One", "Two", "Three"];
        var (read, listened) = (new List<Guid>(), new List<Guid>());
        for (var i = 0; i < titles.Length; i++) read.Add(await ScanBookAsync(titles[i], Author, name, i + 1));
        foreach (var number in new[] { 4, 5 }) await ScanBookAsync($"Later {number}", Author, name, number);
        await DatabaseAsync(db => db.Books.Where(b => read.Contains(b.Id)).ExecuteUpdateAsync(set => set.SetProperty(b => b.Format, BookFormat.Audiobook), Token));
        for (var i = 0; i < titles.Length; i++) listened.Add(await ScanBookAsync(titles[i], Author, other, (i + 1) % 3 + 1, folder: "heard"));
        var extra = await ScanBookAsync("Prequel", Author, other, 1, folder: "heard");

        Assert.Equal(1, await JoinAsync());
        async Task OneNumberingAsync()
        {
            var kept = (await BookAsync(read[0])).SeriesId;
            Assert.NotNull(kept);
            for (var i = 0; i < titles.Length; i++)
            {
                foreach (var book in new[] { await BookAsync(read[i]), await BookAsync(listened[i]) }) Assert.Equal((kept, (decimal?)(i + 1)), (book.SeriesId, book.SeriesPosition));
            }
            var unnumbered = await BookAsync(extra);
            Assert.Equal((kept, null), (unnumbered.SeriesId, unnumbered.SeriesPosition));
        }
        await OneNumberingAsync();

        for (var i = 0; i < titles.Length; i++) await ScanBookAsync(titles[i], Author, other, (i + 1) % 3 + 1, folder: "heard");
        await ScanBookAsync("Prequel", Author, other, 1, folder: "heard");
        await OneNumberingAsync();
        Assert.Equal(0, await JoinAsync());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Only_matches_older_than_the_rules_are_asked_about_again()
    {
        await SeedAsync();
        var (one, two, settled) = (await ScanBookAsync("One", Author), await ScanBookAsync("Two", PenName), await ScanBookAsync("Three", "Zed Other " + _tag));
        foreach (var id in new[] { one, two, settled }) await CreditAsync(id, "library", "P" + id.ToString("N"), Author);
        Task<List<Guid>> AskAsync(DateTime before) => DatabaseAsync(db => new BookDetailsRepository(db, new ReferenceWriteGate()).GetToAskAgainAsync(_bookLibraryId, ["library"], before, Token));

        (await AskAsync(DateTime.UtcNow.AddHours(1))).Should().BeEquivalentTo([one, two]);
        (await AskAsync(DateTime.UtcNow.AddHours(-1))).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Two_formats_link_by_a_work_id_and_stay_apart_once_an_admin_unlinks_them()
    {
        await SeedAsync();
        var (read, listened) = (await ScanBookAsync("Whale Hunt", Author), await ScanBookAsync("Long Voyage", Author));
        await DatabaseAsync(db => db.Books.Where(b => b.Id == listened).ExecuteUpdateAsync(set => set.SetProperty(b => b.Format, BookFormat.Audiobook), Token));
        await DatabaseAsync(async db =>
        {
            var ids = new WorkIdRepository(db);
            var wanted = await ids.GetWithoutIdsAsync(Token);
            wanted.Where(b => b.BookId == read || b.BookId == listened).Should().OnlyContain(b => !b.WasAsked && b.Files.Count == 1);
            await ids.SaveAsync(new Dictionary<Guid, List<string>> { [read] = ["gr:" + _tag], [listened] = ["gr:" + _tag, "ol:W" + _tag] }, Token);
            (await ids.GetWithoutIdsAsync(Token)).Should().NotContain(b => b.BookId == read);
            return true;
        });

        Assert.Equal(1, await JoinAsync());
        Assert.Equal((await BookAsync(read)).WorkId, (await BookAsync(listened)).WorkId);
        Assert.Equal(0, await JoinAsync());

        await DatabaseAsync(db => new EditionRepository(db).UnlinkAsync(listened, Token));
        Assert.Equal(0, await JoinAsync());
        Assert.NotEqual((await BookAsync(read)).WorkId, (await BookAsync(listened)).WorkId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Books_that_got_one_catalog_id_earlier_are_linked_later()
    {
        await SeedAsync();
        var (older, newer) = (await ScanBookAsync("Whale Hunt", Author), await ScanBookAsync("Long Voyage", Author));
        var match = new BookMetadata { ProviderId = "W" + _tag, Title = "Found" };
        await DatabaseAsync(db => db.Books.Where(b => b.Id == newer).ExecuteUpdateAsync(set => set.SetProperty(b => b.Format, BookFormat.Audiobook), Token));
        foreach (var id in new[] { newer, older }) await DatabaseAsync(async db => { await new BookDetailsRepository(db, new ReferenceWriteGate()).SaveFoundAsync(id, "openlibrary_books", new FoundBook(match, null, null, null, "Open Library"), false, Token); return true; });
        Assert.Equal((await BookAsync(older)).WorkId, (await BookAsync(newer)).WorkId);

        var apart = new BookWork { Title = "Apart", MatchKey = "apart|" + _tag };
        await AddAsync(apart);
        await DatabaseAsync(db => db.Books.Where(b => b.Id == newer).ExecuteUpdateAsync(set => set.SetProperty(b => b.WorkId, apart.Id), Token));
        Assert.Equal(1, await JoinAsync());
        Assert.Equal((await BookAsync(older)).WorkId, (await BookAsync(newer)).WorkId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task One_book_under_two_titles_links_once_a_source_names_it()
    {
        await SeedAsync();
        var (read, listened) = (await ScanBookAsync("Whale Hunt", Author), await ScanBookAsync("Long Voyage", Author));
        await DatabaseAsync(db => db.Books.Where(b => b.Id == listened).ExecuteUpdateAsync(set => set.SetProperty(b => b.Format, BookFormat.Audiobook), Token));
        Task<IReadOnlyList<BookToName>> AloneAsync() => DatabaseAsync(db => new WorkRepository(db).GetWithoutOtherHalfAsync(WorkIdSources.WikidataPlugin, DateTime.UtcNow.AddDays(-30), 1000, Token));
        async Task SaveAsync(Guid id, string? work) => await DatabaseAsync(async db => { await new WorkRepository(db).SaveAsync(id, WorkIdSources.WikidataPlugin, work, Token); return true; });

        (await AloneAsync()).Select(b => b.Id).Should().Contain([read, listened]);
        await SaveAsync(read, null);
        (await AloneAsync()).Select(b => b.Id).Should().Contain(listened).And.NotContain(read);
        foreach (var id in new[] { read, listened }) await SaveAsync(id, "Q" + _tag);

        Assert.Equal(1, await JoinAsync());
        Assert.Equal((await BookAsync(read)).WorkId, (await BookAsync(listened)).WorkId);
        (await AloneAsync()).Select(b => b.Id).Should().NotContain([read, listened]);
    }

    private static ReadingNamesBackupSection Names(VoraDbContext db)
    {
        var gate = new ReferenceWriteGate();
        return new ReadingNamesBackupSection(db, gate, new ComicScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), gate));
    }

    private static MediaEditsBackupSection Edits(VoraDbContext db) => new(db, new BackupReferenceMapper(db), Options.Create(new StoragePathsOptions()));

    private async Task ClearAsync()
    {
        await using var db = database.NewContext();
        await db.MediaItems.Where(m => m.LibraryId == _bookLibraryId || m.LibraryId == _comicLibraryId).ExecuteDeleteAsync(Token);
        await db.BookSeries.Where(s => s.Name.EndsWith(_tag)).ExecuteDeleteAsync(Token);
        await db.Actors.Where(a => a.Name.EndsWith(_tag)).ExecuteDeleteAsync(Token);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_rebuilt_server_gets_the_merges_renames_and_typed_details_back_from_a_backup()
    {
        async Task<(Guid One, Guid Two, Guid First, Guid Second)> ScanAllAsync() => (
            await ScanBookAsync("One", Author, "The Lights " + _tag, 1), await ScanBookAsync("Two", PenName, "Lights Saga " + _tag, 2),
            await ScanComicAsync("Harbor Watch", 1), await ScanComicAsync("Harbour Watch", 2, folder: "b"));
        await SeedAsync();
        var (one, two, first, second) = await ScanAllAsync();
        var (kept, merged) = ((await BookAsync(one)).SeriesId ?? Guid.Empty, (await BookAsync(two)).SeriesId ?? Guid.Empty);
        await ManageAsync(m => m.MergeAsync(NamedKind.Person, PersonOf(one), PersonOf(two), Token));
        await ManageAsync(m => m.MergeAsync(NamedKind.BookSeries, kept, merged, Token));
        await ManageAsync(m => m.RenameAsync(NamedKind.BookSeries, kept, "Northern Lights " + _tag, Token));
        await ManageAsync(async m => await m.MergeAsync(NamedKind.ComicSeries, await SeriesOfAsync(first), await SeriesOfAsync(second), Token));
        var edits = await BookEditsAsync(two);
        edits.Narrators = ["Nat Example " + _tag];
        edits.SeriesPosition = 7;
        edits.LockedFields = ["Cast", "Series"];
        await ManageAsync(m => m.SaveBookAsync(two, edits, Token));
        var issue = await ManageAsync(m => m.GetComicIssueAsync(second, Token)) ?? throw new InvalidOperationException("No such issue.");
        issue.Credits.Single(c => c.Role == nameof(MediaCastRole.Inker)).Names = ["Ink Example " + _tag];
        issue.LockedFields = ["Cast"];
        await ManageAsync(m => m.SaveComicIssueAsync(second, issue, Token));

        var archive = new MemoryBackupArchive();
        await DatabaseAsync(async db =>
        {
            await Names(db).WriteAsync(archive, Token);
            await Edits(db).WriteAsync(archive, Token);
            return true;
        });
        await ClearAsync();
        (one, two, first, second) = await ScanAllAsync();
        Assert.NotEqual(await SeriesOfAsync(first), await SeriesOfAsync(second));

        await DatabaseAsync(db => Names(db).ReadAsync(archive, Token));
        await DatabaseAsync(db => Edits(db).ReadAsync(archive, Token));
        await DatabaseAsync(db => Names(db).ReadAsync(archive, Token));

        var (book, typed) = (await BookAsync(one), await BookAsync(two));
        Assert.Equal((book.SeriesId, "Northern Lights " + _tag, 7m), (typed.SeriesId, typed.Series?.Name, typed.SeriesPosition));
        Assert.Equal((Author, "Nat Example " + _tag), (typed.Authors, typed.Narrators));
        Assert.Equal(PersonId(book), typed.Cast.Single(c => c.Roles == MediaCastRole.Author).ActorId);
        Assert.Equal(await SeriesOfAsync(first), await SeriesOfAsync(second));
        var shown = await IssueAsync(second);
        Assert.Equal(("Harbor Watch #2", MediaCastRole.Inker), (shown?.Title, shown?.Cast.Single().Roles));
        Assert.Equal(1, await DatabaseAsync(db => db.ComicSeriesNames.CountAsync(n => n.LibraryId == _comicLibraryId, Token)));

        Guid PersonOf(Guid id) => DatabaseAsync(db => db.MediaCastMembers.Where(c => c.MediaItemId == id).Select(c => c.ActorId).SingleAsync(Token)).GetAwaiter().GetResult();
        Task<Guid> SeriesOfAsync(Guid id) => DatabaseAsync(db => db.ComicIssues.Where(i => i.Id == id).Select(i => i.ComicSeriesId).SingleAsync(Token));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Names_of_titles_this_server_does_not_have_are_skipped()
    {
        await SeedAsync();
        var id = PersonId(await BookAsync(await ScanBookAsync("One", Author)));
        await ManageAsync(m => m.AddNameAsync(id, PenName, Token));
        var archive = new MemoryBackupArchive();
        await DatabaseAsync(async db =>
        {
            await Names(db).WriteAsync(archive, Token);
            return true;
        });
        await ClearAsync();

        var result = await DatabaseAsync(db => Names(db).ReadAsync(archive, Token));

        Assert.True(result.RowsSkipped > 0);
        Assert.False(await DatabaseAsync(db => db.PersonNames.AnyAsync(n => n.Name == PenName, Token)));
    }
}
