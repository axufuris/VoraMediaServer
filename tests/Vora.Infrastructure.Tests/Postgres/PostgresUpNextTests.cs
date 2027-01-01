using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.UpNext;
using Vora.Application.Collections;
using Vora.Application.Comics;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.ReaderApps.Opds;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresUpNextTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _ebooks = Guid.NewGuid();
    private readonly Guid _audiobooks = Guid.NewGuid();
    private readonly Guid _comics = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly List<Book> _books = [];
    private readonly List<ComicIssue> _issues = [];
    private Guid _seriesId, _comicSeriesId;

    private static MediaAccessFilter Everything => MediaAccessFilter.Everything;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task SeedAsync(bool guarded = true)
    {
        await using var db = database.NewContext();
        var user = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" };
        var series = new BookSeries { Name = "Tideline " + _tag, MatchKey = "tideline " + _tag };
        var comic = new ComicSeries { Title = "Salt Harbor " + _tag, SeriesKey = "salt harbor " + _tag, LibraryId = _comics };
        var run = new ComicRun { ComicSeries = comic };
        for (var i = 1; i <= 4; i++)
        {
            _books.Add(new Book { Title = $"Tideline {i} {_tag}", LibraryId = _ebooks, Format = BookFormat.EBook, Series = series, SeriesPosition = i, PosterUrl = $"/{i}.jpg", Overview = "It ends badly", Authors = "Ada Example" });
            _issues.Add(new ComicIssue { Title = $"{comic.Title} #{i}", IssueKey = $"{i}", LibraryId = _comics, ComicSeries = comic, ComicRun = run, Number = $"{i}", ReadingOrder = i, PosterUrl = $"/{i}.jpg", Overview = "It ends badly" });
        }
        db.AddRange(
            new MediaLibrary { Id = _ebooks, Name = "E " + _tag, Type = LibraryType.EBook, FolderPaths = ["/e"] },
            new MediaLibrary { Id = _audiobooks, Name = "A " + _tag, Type = LibraryType.Audiobook, FolderPaths = ["/a"] },
            new MediaLibrary { Id = _comics, Name = "C " + _tag, Type = LibraryType.Comic, FolderPaths = ["/c"] },
            user, new UserProfile { Id = _profileId, Name = _tag, User = user, SpoilerGuard = guarded }, series, comic, run);
        db.AddRange(_books);
        db.AddRange(_issues);
        await db.SaveChangesAsync(Token);
        (_seriesId, _comicSeriesId) = (series.Id, comic.Id);
    }

    private async Task ReadAsync(Guid itemId, bool finished)
    {
        await using var db = database.NewContext();
        await db.UserReadingStates.Where(s => s.ProfileId == _profileId && s.MediaItemId == itemId).ExecuteDeleteAsync(Token);
        db.Add(new UserReadingState { ProfileId = _profileId, MediaItemId = itemId, Progress = finished ? 1 : 0.4, IsFinished = finished, TimesFinished = finished ? 1 : 0 });
        await db.SaveChangesAsync(Token);
    }

    private async Task<List<bool>> HiddenBooksAsync(Guid? profileId = null)
    {
        await using var db = database.NewContext();
        var page = await new BookRepository(db, new CatalogCredits([], [])).ListAsync(new BookListQuery { SeriesId = _seriesId, Sort = BookSort.Series }, profileId ?? _profileId, Everything, Token);
        page.Items.Should().OnlyContain(b => b.HidesSpoilers == (b.CoverUrl == null));
        return page.Items.OrderBy(b => b.SeriesPosition).Select(b => b.HidesSpoilers).ToList();
    }

    private async Task<T> UpNextAsync<T>(Func<BookUpNextRepository, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(new BookUpNextRepository(db));
    }

    private Task<Guid?> NextAfterAsync(Book book, MediaAccessFilter? access = null) => UpNextAsync(async shelf =>
        await shelf.FindNextInSeriesAsync(await shelf.GetPlaceAsync(book.Id, access ?? Everything, Token) ?? throw new InvalidOperationException(), _profileId, access ?? Everything, Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Later_books_stay_hidden_until_the_one_before_is_finished()
    {
        await SeedAsync();
        (await HiddenBooksAsync()).Should().Equal(false, false, false, false);

        await ReadAsync(_books[1].Id, finished: false);
        (await HiddenBooksAsync()).Should().Equal(false, false, true, true);

        await ReadAsync(_books[1].Id, finished: true);
        (await HiddenBooksAsync()).Should().Equal(false, false, false, true);
        (await HiddenBooksAsync(Guid.NewGuid())).Should().Equal(false, false, false, false);
    }

    [Theory(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Linked_editions_share_a_mark_unless_the_profile_turned_that_off(bool shares)
    {
        await SeedAsync();
        var spoken = new Book { Title = _books[0].Title, LibraryId = _audiobooks, Format = BookFormat.Audiobook, Authors = "Ada Example" };
        await using (var db = database.NewContext())
        {
            var work = new BookWork { Title = spoken.Title, MatchKey = spoken.Title };
            spoken.WorkId = work.Id;
            db.AddRange(work, spoken);
            await db.SaveChangesAsync(Token);
            await db.Books.Where(b => b.Id == _books[0].Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.WorkId, work.Id), Token);
            await db.UserProfiles.Where(p => p.Id == _profileId).ExecuteUpdateAsync(s => s.SetProperty(p => p.LinkedEditionsShareMarks, shares), Token);
        }

        var watchlist = Substitute.For<IReadingWatchlist>();
        await using (var db = database.NewContext())
        {
            var manager = new ReadingManager(new BookRepository(db, new CatalogCredits([], [])), new ReadingStateRepository(db), watchlist, Substitute.For<IClientNotifier>());
            (await manager.SetFinishedAsync(_profileId, _books[0].Id, true, Everything, Token))?.IsFinished.Should().BeTrue();
        }

        await using var after = database.NewContext();
        (await after.UserReadingStates.AnyAsync(s => s.ProfileId == _profileId && s.MediaItemId == spoken.Id && s.IsFinished, Token)).Should().Be(shares);
        await watchlist.Received(1).TakeOffAsync(_profileId, _books[0].Id, shares, Arg.Any<CancellationToken>());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_guard_is_off_unless_the_profile_asks()
    {
        await SeedAsync(guarded: false);
        await ReadAsync(_books[0].Id, finished: false);

        (await HiddenBooksAsync()).Should().Equal(false, false, false, false);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_hidden_book_keeps_its_description_back_on_its_page_and_in_search()
    {
        await SeedAsync();
        await ReadAsync(_books[0].Id, finished: false);
        await using var db = database.NewContext();
        var books = new BookRepository(db, new CatalogCredits([], []));

        var later = (await books.GetDetailsAsync(_books[2].Id, _profileId, Everything, Token))!;
        var current = (await books.GetDetailsAsync(_books[0].Id, _profileId, Everything, Token))!;
        var found = await books.GetItemsAsync(_books.ConvertAll(b => b.Id), _profileId, Everything, Token);

        (later.HidesSpoilers, later.CoverUrl, later.Overview).Should().Be((true, null, null));
        (current.HidesSpoilers, current.Overview).Should().Be((false, "It ends badly"));
        found.Count(b => b.HidesSpoilers).Should().Be(3);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_hidden_book_stays_hidden_in_reading_apps_and_out_of_a_playlist_picture()
    {
        await SeedAsync();
        await ReadAsync(_books[1].Id, finished: false);
        await using var db = database.NewContext();
        var playlist = new Playlist { ProfileId = _profileId, Name = _tag, MediaType = PlaylistMediaType.Books, Items = _books.Select((b, i) => new PlaylistItem { MediaItemId = b.Id, Order = i }).ToList() };
        db.Add(playlist);
        await db.SaveChangesAsync(Token);

        var books = new BookRepository(db, new CatalogCredits([], []));
        var catalog = new OpdsCatalog(books, new ComicRepository(db, new CatalogCredits([], [])), new ReaderAppRepository(db), TimeProvider.System);
        var shelf = await catalog.OneSeriesAsync(new OpdsReader(_profileId, Everything, CanDownload: true), _seriesId, 1, Token);
        var playlists = await new PlaylistRepository(db).GetPlaylistsAsync(_profileId, new PlaylistAccessFilter { Reading = Everything, ReadingTypes = PlaylistMediaTypes.Reading });

        shelf?.Publications.Select(p => (p.CoverUrl == null, p.Summary == null)).Should().Equal((false, false), (false, false), (true, true), (true, true));
        playlists.Single().PosterUrls.Should().Equal("/1.jpg", "/2.jpg");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Hidden_books_and_issues_stay_hidden_in_a_collection()
    {
        await SeedAsync();
        await ReadAsync(_books[1].Id, finished: false);
        await ReadAsync(_issues[1].Id, finished: false);
        await using var db = database.NewContext();
        var collection = new Collection { Title = _tag };
        db.Add(collection);
        db.AddRange(_books.Select(b => b.Id).Concat(_issues.Select(i => i.Id)).Select(id => new CollectionItem { CollectionId = collection.Id, MediaItemId = id }));
        await db.SaveChangesAsync(Token);

        var manager = new CollectionManager(new CollectionRepository(db), Substitute.For<ITaskQueueManager>(), Substitute.For<IClientNotifier>(), Substitute.For<IServerCalendar>(),
            new BookRepository(db, new CatalogCredits([], [])), new ComicRepository(db, new CatalogCredits([], [])));
        var shown = await manager.GetCollectionDetailsAsync(collection.Id, _profileId, new MediaAccessFilter { HasAllLibraryAccess = true, CollectedReading = [LibraryType.EBook, LibraryType.Comic] });

        shown?.Items.Where(i => i.PosterUrl == null).Select(i => i.Id).Should().BeEquivalentTo([_books[2].Id, _books[3].Id, _issues[2].Id, _issues[3].Id]);
        shown?.Items.Count(i => i.Book?.HidesSpoilers == true || i.ComicIssue?.HidesSpoilers == true).Should().Be(4);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Later_issues_stay_hidden_everywhere_an_issue_is_listed()
    {
        await SeedAsync();
        await ReadAsync(_issues[1].Id, finished: false);
        await using var db = database.NewContext();
        var comics = new ComicRepository(db, new CatalogCredits([], []));

        var page = await comics.ListIssuesAsync(new ComicIssueQuery { SeriesId = _comicSeriesId }, _profileId, Everything, Token);
        var current = (await comics.GetIssueAsync(_issues[1].Id, _profileId, Everything, Token))!;
        var later = (await comics.GetIssueAsync(_issues[2].Id, _profileId, Everything, Token))!;
        var onHome = await comics.GetIssueItemsAsync(_issues.ConvertAll(i => i.Id), _profileId, Everything, Token);

        page.Items.OrderBy(i => i.Title).Select(i => i.HidesSpoilers).Should().Equal(false, false, true, true);
        (current.Previous!.HidesSpoilers, current.HidesSpoilers, current.Next!.HidesSpoilers, current.Next.CoverUrl).Should().Be((false, false, true, null));
        (later.HidesSpoilers, later.Overview).Should().Be((true, null));
        onHome.OrderBy(i => i.Title).Select(i => (i.HidesSpoilers, i.CoverUrl == null)).Should().Equal((false, false), (false, false), (true, true), (true, true));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_next_book_skips_finished_ones_and_prefers_the_same_format()
    {
        await SeedAsync();
        var recording = new Book { Title = "Tideline 2 read aloud", LibraryId = _audiobooks, Format = BookFormat.Audiobook, SeriesId = _seriesId, SeriesPosition = 2, AddedAt = DateTime.UtcNow.AddDays(-9) };
        await using (var db = database.NewContext())
        {
            db.Add(recording);
            await db.SaveChangesAsync(Token);
        }

        (await NextAfterAsync(_books[0])).Should().Be(_books[1].Id);
        (await NextAfterAsync(_books[0], new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_ebooks] })).Should().Be(_books[1].Id);

        await ReadAsync(_books[1].Id, finished: true);
        await ReadAsync(recording.Id, finished: true);
        (await NextAfterAsync(_books[0])).Should().Be(_books[2].Id);
        (await NextAfterAsync(_books[3])).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_is_found_by_its_key_only_where_the_reader_may_open_it()
    {
        await SeedAsync();
        await ReadAsync(_books[0].Id, finished: true);

        var found = await UpNextAsync(s => s.FindSeriesAsync(["other", "tideline " + _tag], BookFormat.EBook, _profileId, Everything, Token));
        var barred = await UpNextAsync(s => s.FindSeriesAsync(["tideline " + _tag], BookFormat.EBook, _profileId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_comics] }, Token));

        (found!.Id, found.FirstUnreadBookId).Should().Be((_seriesId, _books[1].Id));
        barred.Should().BeNull();
    }
}
