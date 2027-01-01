using Vora.Application.Media;
using Vora.Application.SmartLists;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingShelfTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IAsyncLifetime
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private readonly MediaLibrary _ebooks = new() { Id = Guid.NewGuid(), Name = "E", Type = LibraryType.EBook, FolderPaths = ["/e"] };
    private readonly MediaLibrary _audiobooks = new() { Id = Guid.NewGuid(), Name = "A", Type = LibraryType.Audiobook, FolderPaths = ["/a"] };
    private readonly MediaLibrary _comics = new() { Id = Guid.NewGuid(), Name = "C", Type = LibraryType.Comic, FolderPaths = ["/c"] };
    private readonly List<object> _rows = [];
    private readonly Dictionary<Guid, string> _names = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Guid[] Libraries => [_ebooks.Id, _audiobooks.Id, _comics.Id];

    public async ValueTask InitializeAsync()
    {
        if (!PostgresDatabase.IsConfigured) return;
        await using var db = database.NewContext();
        var user = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" };
        db.AddRange(_ebooks, _audiobooks, _comics, user, new UserProfile { Id = _reader, Name = "R", User = user }, new UserProfile { Id = _other, Name = "O", User = user });
        await db.SaveChangesAsync(Token);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Book Book(string title, int addedDaysAgo, BookFormat format = BookFormat.EBook, BookWork? work = null, BookSeries? series = null, decimal? position = null, Actor? author = null)
    {
        var book = new Book
        {
            Id = Guid.NewGuid(), Title = title, Format = format, LibraryId = format == BookFormat.EBook ? _ebooks.Id : _audiobooks.Id,
            AddedAt = Now.AddDays(-addedDaysAgo), Work = work, Series = series, SeriesPosition = position
        };
        if (author != null) book.Cast.Add(new MediaCastMember { Actor = author, Roles = MediaCastRole.Author, MediaItem = book });
        return Keep(book, title);
    }

    private (ComicSeries Series, List<ComicIssue> Issues) Comic(string title, params int[] addedDaysAgo)
    {
        var series = Keep(new ComicSeries { Id = Guid.NewGuid(), Title = title, SeriesKey = title + _tag, LibraryId = _comics.Id, AddedAt = Now.AddDays(-addedDaysAgo.Max()) }, title);
        var run = new ComicRun { ComicSeries = series };
        var issues = addedDaysAgo.Select((days, i) => Keep(new ComicIssue
        {
            Id = Guid.NewGuid(), Title = $"{title} #{i + 1}", IssueKey = $"{i + 1}", Number = $"{i + 1}", ReadingOrder = i + 1,
            LibraryId = _comics.Id, ComicSeries = series, ComicRun = run, AddedAt = Now.AddDays(-days)
        }, $"{title} #{i + 1}")).ToList();
        return (series, issues);
    }

    private T Keep<T>(T item, string name) where T : MediaItem
    {
        _rows.Add(item);
        _names[item.Id] = name;
        return item;
    }

    private void Read(MediaItem item, Guid profileId, int daysAgo, bool finished = true) =>
        _rows.Add(new UserReadingState { ProfileId = profileId, MediaItemId = item.Id, IsFinished = finished, Progress = finished ? 1 : 0.3, LastReadAt = Now.AddDays(-daysAgo), TimesFinished = finished ? 1 : 0 });

    private Task SaveAsync() => WithAsync(async db => { db.AddRange(_rows); return await db.SaveChangesAsync(Token); });

    private async Task<T> WithAsync<T>(Func<VoraDbContext, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(db);
    }

    private ReadingShelfQuery Query(params ReadingShelfKind[] kinds) => new() { Kinds = kinds, LibraryIds = Libraries };

    private async Task<List<string>> PickAsync(ReadingShelfQuery query, Guid? profileId = null, MediaAccessFilter? access = null) =>
        (await WithAsync(db => new ReadingShelfRepository(db).PickAsync(query, profileId ?? _reader, access ?? MediaAccessFilter.Everything, Token))).Select(p => $"{p.Kind}: {_names[p.Id]}").ToList();

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Recently_added_shows_one_tile_per_work_newest_first()
    {
        var work = new BookWork { Title = "Salt Road", MatchKey = "salt road " + _tag };
        Book("Salt Road", 3, work: work);
        Book("Salt Road read aloud", 1, BookFormat.Audiobook, work);
        Book("Home", 2);
        var gone = Book("Gone", 0);
        gone.MissingSince = Now;
        await SaveAsync();

        (await PickAsync(Query(ReadingShelfKind.Book, ReadingShelfKind.Audiobook))).Should().Equal("Audiobook: Salt Road read aloud", "Book: Home");
        (await PickAsync(Query(ReadingShelfKind.Book))).Should().Equal("Book: Home", "Book: Salt Road");
        (await PickAsync(Query(ReadingShelfKind.Book) with { ExcludedLibraryIds = [_ebooks.Id] })).Should().BeEmpty();
        (await PickAsync(Query(ReadingShelfKind.Book), access: new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_comics.Id] })).Should().BeEmpty();
        (await PickAsync(Query(ReadingShelfKind.Book) with { Limit = 1 })).Should().Equal("Book: Home");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task New_comics_show_an_issue_that_came_alone_and_the_series_when_several_came_together()
    {
        Comic("Harbor Watch", 60, 30, 1);
        Comic("Paper Lanterns", 3, 3, 2);
        await SaveAsync();

        (await PickAsync(Query(ReadingShelfKind.ComicIssue))).Should().Equal("ComicIssue: Harbor Watch #3", "ComicSeries: Paper Lanterns");
        (await PickAsync(Query(ReadingShelfKind.ComicSeries) with { Sort = SmartListSortBy.TitleAsc })).Should().Equal("ComicSeries: Harbor Watch", "ComicSeries: Paper Lanterns");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_long_series_does_not_crowd_the_others_out_of_the_row()
    {
        Comic("Endless", Enumerable.Range(1, 600).ToArray());
        Comic("Small", 900);
        await SaveAsync();

        (await PickAsync(Query(ReadingShelfKind.ComicIssue) with { Limit = 2 })).Should().Equal("ComicSeries: Endless", "ComicIssue: Small #1");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Popular_counts_people_across_editions_then_falls_back_to_ratings()
    {
        var work = new BookWork { Title = "Salt Road", MatchKey = "popular " + _tag };
        var ebook = Book("Salt Road", 9, work: work);
        var audio = Book("Salt Road read aloud", 9, BookFormat.Audiobook, work);
        var home = Book("Home", 1);
        Book("Best rated", 5).ThirdPartyRating1 = 9;
        Book("Unrated", 1);
        Read(ebook, _reader, 3);
        Read(audio, _other, 3, finished: false);
        Read(home, _reader, 1);
        await SaveAsync();

        (await PickAsync(Query(ReadingShelfKind.Book) with { Sort = SmartListSortBy.Popular })).Should().Equal("Book: Salt Road", "Book: Home", "Book: Best rated", "Book: Unrated");
        (await PickAsync(Query(ReadingShelfKind.Book) with { Sort = SmartListSortBy.Popular, UnreadOnly = true })).Should().Equal("Book: Best rated", "Book: Unrated");
        (await PickAsync(Query(ReadingShelfKind.Book) with { Sort = SmartListSortBy.MostWatched })).Should().Equal("Book: Home", "Book: Salt Road");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Favorites_bring_their_titles_and_what_is_new_from_them()
    {
        var series = new BookSeries { Name = "Tideline", MatchKey = "tideline " + _tag };
        var author = new Actor { Name = "Ada " + _tag };
        var loved = Book("Loved", 50);
        Book("In a loved series", 4, series: series, position: 2);
        Book("By a loved author", 3, author: author);
        Read(Book("Read by a loved author", 2, author: author), _reader, 1);
        Book("Somebody else", 1);
        var (comic, _) = Comic("Harbor Watch", 80, 1);
        await SaveAsync();
        await WithAsync(async db =>
        {
            db.AddRange(
                new ProfileFavorite { ProfileId = _reader, MediaItemId = loved.Id },
                new ProfileFavorite { ProfileId = _reader, MediaItemId = comic.Id },
                new ProfileFavorite { ProfileId = _reader, BookSeriesId = series.Id },
                new ProfileFavorite { ProfileId = _reader, ActorId = author.Id });
            return await db.SaveChangesAsync(Token);
        });
        var fromFavorites = Query(ReadingShelfKind.Book, ReadingShelfKind.ComicIssue) with { Scope = ReadingShelfScope.FromFavorites, UnreadOnly = true, AddedSince = Now.AddDays(-30) };
        var favorites = Query(ReadingShelfKind.Book, ReadingShelfKind.ComicSeries) with { Scope = ReadingShelfScope.Favorites, Sort = SmartListSortBy.TitleAsc };

        (await PickAsync(fromFavorites)).Should().Equal("ComicIssue: Harbor Watch #2", "Book: By a loved author", "Book: In a loved series");
        (await PickAsync(favorites)).Should().Equal("ComicSeries: Harbor Watch", "Book: Loved");
        (await PickAsync(favorites with { Sort = SmartListSortBy.DateAddedDesc })).Should().HaveCount(2);
        (await PickAsync(fromFavorites, _other)).Should().BeEmpty();
        (await PickAsync(favorites, _other)).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_next_book_follows_the_last_one_finished_and_keeps_its_format()
    {
        var tideline = new BookSeries { Name = "Tideline", MatchKey = "next " + _tag };
        var second = new BookWork { Title = "Two", MatchKey = "two " + _tag };
        Read(Book("One", 9, series: tideline, position: 1), _reader, 5);
        Book("Two", 9, work: second, series: tideline, position: 2);
        Book("Two read aloud", 9, BookFormat.Audiobook, second, tideline, 2);
        Book("Three", 9, series: tideline, position: 3);

        var started = new BookSeries { Name = "Started", MatchKey = "started " + _tag };
        Read(Book("S1", 9, series: started, position: 1), _reader, 5);
        Read(Book("S2", 9, series: started, position: 2), _reader, 2, finished: false);

        var other = new BookSeries { Name = "Listened", MatchKey = "listened " + _tag };
        var done = new BookWork { Title = "L2", MatchKey = "l2 " + _tag };
        Read(Book("L1", 9, BookFormat.Audiobook, series: other, position: 1), _reader, 1);
        Read(Book("L2", 9, work: done, series: other, position: 2), _reader, 8);
        Book("L2 read aloud", 9, BookFormat.Audiobook, done, other, 2);
        Book("L3", 9, BookFormat.Audiobook, series: other, position: 3);
        await SaveAsync();

        async Task<List<string>> NextAsync(ReadingShelfQuery query, Guid profileId) =>
            (await WithAsync(db => new ReadingShelfRepository(db).NextBooksAsync(query, profileId, MediaAccessFilter.Everything, Token))).Select(p => $"{p.Kind}: {_names[p.Id]}").ToList();

        (await NextAsync(Query(ReadingShelfKind.Book, ReadingShelfKind.Audiobook), _reader)).Should().Equal("Audiobook: L3", "Book: Two");
        (await NextAsync(Query(ReadingShelfKind.Audiobook), _reader)).Should().Equal("Audiobook: L3", "Audiobook: Two read aloud");
        (await NextAsync(Query(ReadingShelfKind.Book), _other)).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Picked_titles_are_read_back_as_the_items_their_lists_show()
    {
        var book = Book("Salt Road", 1);
        var (series, issues) = Comic("Harbor Watch", 2, 1);
        await SaveAsync();

        var everything = MediaAccessFilter.Everything;
        var credits = new Vora.Application.Books.Details.CatalogCredits([], []);
        (await WithAsync(db => new BookRepository(db, credits).GetItemsAsync([book.Id], _reader, everything, Token))).Should().ContainSingle().Which.Title.Should().Be("Salt Road");
        (await WithAsync(db => new ComicRepository(db, credits).GetSeriesItemsAsync([series.Id], _reader, everything, Token))).Should().ContainSingle().Which.Title.Should().Be("Harbor Watch");
        (await WithAsync(db => new ComicRepository(db, credits).GetIssueItemsAsync([issues[1].Id], _reader, everything, Token))).Should().ContainSingle().Which.Id.Should().Be(issues[1].Id);
    }
}
