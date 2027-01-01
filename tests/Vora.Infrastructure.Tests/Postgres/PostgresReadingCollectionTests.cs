using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books.Details;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Ai;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingCollectionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IAsyncLifetime
{
    private static readonly LibraryType[] AllReading = [LibraryType.EBook, LibraryType.Audiobook, LibraryType.Comic];
    private static readonly MediaAccessFilter CurrentApp = new() { CollectedReading = AllReading };
    private static readonly DateOnly Today = new(2027, 1, 1);

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly MediaLibrary _films = new() { Id = Guid.NewGuid(), Name = "M", Type = LibraryType.Movie, FolderPaths = ["/m"] };
    private readonly MediaLibrary _ebooks = new() { Id = Guid.NewGuid(), Name = "E", Type = LibraryType.EBook, FolderPaths = ["/e"] };
    private readonly MediaLibrary _audiobooks = new() { Id = Guid.NewGuid(), Name = "A", Type = LibraryType.Audiobook, FolderPaths = ["/a"] };
    private readonly MediaLibrary _comics = new() { Id = Guid.NewGuid(), Name = "C", Type = LibraryType.Comic, FolderPaths = ["/c"] };
    private Guid _film, _ebook, _audiobook, _series, _issue, _mixed, _readingOnly, _empty;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!PostgresDatabase.IsConfigured) return;
        var film = new Movie { Id = _film = Guid.NewGuid(), Title = "The Wizard", LibraryId = _films.Id, ContentRating = "PG", ReleaseDate = new DateOnly(1939, 8, 25) };
        var ebook = new Book { Id = _ebook = Guid.NewGuid(), Title = "The Wizard", Authors = "L. Frank Baum", Format = BookFormat.EBook, LibraryId = _ebooks.Id, GenreNames = ["Halloween"], ReleaseDate = new DateOnly(1900, 5, 17) };
        var audiobook = new Book { Id = _audiobook = Guid.NewGuid(), Title = "The Wizard", Format = BookFormat.Audiobook, LibraryId = _audiobooks.Id, ReleaseDate = new DateOnly(2008, 1, 1) };
        var gone = new Book { Id = Guid.NewGuid(), Title = "Lost", Format = BookFormat.EBook, LibraryId = _ebooks.Id, MissingSince = DateTime.UtcNow, GenreNames = ["Halloween"] };
        var series = new ComicSeries { Id = _series = Guid.NewGuid(), Title = "Oz", SeriesKey = "oz" + _tag, LibraryId = _comics.Id };
        var issue = new ComicIssue { Id = _issue = Guid.NewGuid(), Title = "Oz #1", IssueKey = "1", Number = "1", SortNumber = 1, ReadingOrder = 1, LibraryId = _comics.Id, ComicSeries = series, ComicRun = new ComicRun { ComicSeries = series } };
        var mixed = new Collection { Id = _mixed = Guid.NewGuid(), Title = "Oz " + _tag, DefaultSort = CollectionSortOrder.ReleaseDateAsc, Items = [film, ebook, audiobook, gone, series, issue] };
        var readingOnly = new Collection { Id = _readingOnly = Guid.NewGuid(), Title = "Books of Oz " + _tag, Items = [ebook, issue] };
        var empty = new Collection { Id = _empty = Guid.NewGuid(), Title = "Nothing yet " + _tag };

        await using var db = database.NewContext();
        db.AddRange(_films, _ebooks, _audiobooks, _comics, film, ebook, audiobook, gone, series, issue, mixed, readingOnly, empty,
            new UserProfile { Id = _reader, Name = "R", User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" } },
            new UserReadingState { ProfileId = _reader, MediaItem = ebook, Progress = 1, IsFinished = true, LastReadAt = DateTime.UtcNow });
        await db.SaveChangesAsync(Token);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<T> ManageAsync<T>(Func<CollectionManager, Task<T>> ask)
    {
        await using var db = database.NewContext();
        var credits = new CatalogCredits([], []);
        var calendar = Substitute.For<IServerCalendar>();
        calendar.TodayAsync().Returns(Today);
        return await ask(new CollectionManager(new CollectionRepository(db), Substitute.For<ITaskQueueManager>(), Substitute.For<IClientNotifier>(), calendar, new BookRepository(db, credits), new ComicRepository(db, credits)));
    }

    private Task<List<string>> ListedAsync(MediaAccessFilter access, Guid? library = null) => ManageAsync(async m =>
        (library is { } id ? await m.GetLibraryCollectionsAsync(id, access) : await m.GetGlobalCollectionsAsync(access))
            .Where(c => c.Title.EndsWith(_tag)).Select(c => $"{c.Title[..^9]}:{c.ItemCount}").ToList());

    [Fact]
    public async Task A_mixed_collection_opens_with_films_books_and_comics_in_order()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var details = await ManageAsync(m => m.GetCollectionDetailsAsync(_mixed, _reader, CurrentApp));

        details.Should().NotBeNull();
        var items = details?.Items ?? [];
        details?.ItemCount.Should().Be(5);
        items.Select(i => i.Type).Should().BeEquivalentTo("Movie", "Book", "Audiobook", "ComicSeries", "ComicIssue");
        items.Where(i => i.ReleaseDate != null).Select(i => i.Id).Should().Equal(_ebook, _film, _audiobook);
        var book = items.Single(i => i.Id == _ebook);
        book.Book?.Authors.Should().NotBeEmpty();
        book.IsPlayed.Should().BeTrue();
        items.Single(i => i.Id == _series).ComicSeries?.Unread.Should().Be(1);
        items.Single(i => i.Id == _issue).ComicIssue?.SeriesTitle.Should().Be("Oz");
    }

    [Fact]
    public async Task An_older_app_never_hears_of_the_books_or_of_a_collection_holding_only_them()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var details = await ManageAsync(m => m.GetCollectionDetailsAsync(_mixed, _reader, MediaAccessFilter.Everything));

        details?.Items.Select(i => i.Id).Should().Equal(_film);
        details?.ItemCount.Should().Be(1);
        (await ListedAsync(MediaAccessFilter.Everything)).Should().Equal("Nothing yet:0", "Oz:1");
        (await ListedAsync(CurrentApp)).Should().Equal("Books of Oz:2", "Nothing yet:0", "Oz:5");
        (await ManageAsync(m => m.GetAllCollectionsAsync(MediaAccessFilter.Everything))).Select(c => c.Id).Should().Contain(_mixed).And.NotContain(_readingOnly);
    }

    [Fact]
    public async Task An_app_without_a_comic_reader_gets_the_rest()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var details = await ManageAsync(m => m.GetCollectionDetailsAsync(_mixed, _reader, new MediaAccessFilter { CollectedReading = [LibraryType.EBook] }));

        details?.Items.Select(i => i.Id).Should().Equal(_ebook, _film);
    }

    [Fact]
    public async Task A_book_library_lists_the_collections_that_hold_its_books()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        (await ListedAsync(CurrentApp, _ebooks.Id)).Should().Equal("Books of Oz:2", "Oz:5");
        (await ListedAsync(CurrentApp, _audiobooks.Id)).Should().Equal("Oz:5");
        (await ListedAsync(MediaAccessFilter.Everything, _ebooks.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_restricted_profile_sees_only_the_books_it_may_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var filmsOnly = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_films.Id], CollectedReading = AllReading };
        var ratedBooks = new MediaAccessFilter { AllowedBookRatings = ["Kids"], CollectedReading = AllReading };

        (await ManageAsync(m => m.GetCollectionDetailsAsync(_mixed, _reader, filmsOnly)))?.Items.Select(i => i.Id).Should().Equal(_film);
        (await ManageAsync(m => m.GetCollectionDetailsAsync(_readingOnly, _reader, filmsOnly))).Should().BeNull();
        (await ManageAsync(m => m.GetCollectionDetailsAsync(_mixed, _reader, ratedBooks)))?.Items.Select(i => i.Type).Should().Equal("Movie");
    }

    [Fact]
    public async Task Search_and_the_holding_list_follow_the_same_rule()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var search = new SearchRepository(db);

        (await search.SearchCollectionsAsync(_tag, 10, CurrentApp, Today)).Select(c => c.Id).Should().Equal(_readingOnly, _mixed);
        (await search.SearchCollectionsAsync(_tag, 10, MediaAccessFilter.Everything, Today)).Select(c => c.Id).Should().Equal(_mixed);
        (await ManageAsync(m => m.GetCollectionsHoldingAsync(_ebook))).Should().BeEquivalentTo([_mixed, _readingOnly]);
    }

    [Fact]
    public async Task A_theme_finds_books_by_subject_and_by_meaning()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var vector = new float[1536];
        vector[0] = 1f;
        var model = "model-" + _tag;
        db.MediaItemEmbeddings.AddRange(
            new MediaItemEmbedding { MediaItemId = _ebook, Embedding = new Pgvector.Vector(vector), Model = model },
            new MediaItemEmbedding { MediaItemId = _series, Embedding = new Pgvector.Vector(vector), Model = model },
            new MediaItemEmbedding { MediaItemId = _film, Embedding = new Pgvector.Vector(vector), Model = model });
        await db.SaveChangesAsync(Token);
        var themes = new CollectionThemeRepository(db);

        (await themes.FindByKeywordsAsync(["halloween"], _ebooks.Id)).Should().Equal(_ebook);
        (await themes.FindNearestReadingAsync(vector, model, null, 10)).Should().BeEquivalentTo([_ebook, _series]);
        (await themes.FindNearestAsync(vector, model, null, 10)).Should().Equal(_film);
        var candidates = await themes.GetCandidatesAsync([_ebook, _series, _film]);
        candidates.ToDictionary(c => c.Id, c => c.Kind).Should().BeEquivalentTo(new Dictionary<Guid, string> { [_ebook] = "book", [_series] = "comic", [_film] = "movie" });
        candidates.Single(c => c.Id == _ebook).Genres.Should().Equal("Halloween");
    }
}
