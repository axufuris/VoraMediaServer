using Microsoft.EntityFrameworkCore;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Comics;
using Vora.Application.Favorites;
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

public sealed class PostgresFavoritesTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _ebooks = Guid.NewGuid();
    private readonly Guid _comics = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private Guid _book, _other, _series, _author, _comicSeries, _issue, _movie;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task SeedAsync()
    {
        await using var db = database.NewContext();
        var user = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" };
        var series = new BookSeries { Name = "Tideline " + _tag, MatchKey = "tideline " + _tag };
        var author = new Actor { Name = "Ada " + _tag };
        var movies = new MediaLibrary { Name = "M " + _tag, Type = LibraryType.Movie, FolderPaths = ["/m"] };
        var book = new Book { Title = "Salt Road " + _tag, LibraryId = _ebooks, Format = BookFormat.EBook, Series = series };
        var other = new Book { Title = "Home " + _tag, LibraryId = _ebooks, Format = BookFormat.EBook };
        foreach (var written in new[] { book, other }) written.Cast.Add(new MediaCastMember { Actor = author, Roles = MediaCastRole.Author, MediaItem = written });
        var comic = new ComicSeries { Title = "Salt Harbor " + _tag, SeriesKey = "salt harbor " + _tag, LibraryId = _comics };
        var run = new ComicRun { ComicSeries = comic };
        var issue = new ComicIssue { Title = comic.Title + " #1", IssueKey = "1", LibraryId = _comics, ComicSeries = comic, ComicRun = run, Number = "1", ReadingOrder = 1 };
        issue.Cast.Add(new MediaCastMember { Actor = author, Roles = MediaCastRole.Writer, MediaItem = issue });
        var movie = new Movie { Title = "Film " + _tag, Library = movies };
        db.AddRange(
            new MediaLibrary { Id = _ebooks, Name = "E " + _tag, Type = LibraryType.EBook, FolderPaths = ["/e"] },
            new MediaLibrary { Id = _comics, Name = "C " + _tag, Type = LibraryType.Comic, FolderPaths = ["/c"] },
            user, new UserProfile { Id = _profileId, Name = _tag, User = user }, series, author, movies, book, other, comic, run, issue, movie);
        await db.SaveChangesAsync(Token);
        (_book, _other, _series, _author, _comicSeries, _issue, _movie) = (book.Id, other.Id, series.Id, author.Id, comic.Id, issue.Id, movie.Id);
    }

    private async Task<T> UseAsync<T>(Func<FavoritesManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(new FavoritesManager(new FavoriteRepository(db), _notifier));
    }

    private Task<bool> AddAsync(FavoriteKind kind, Guid id, MediaAccessFilter? access = null) =>
        UseAsync(f => f.AddAsync(_profileId, kind, id, access ?? MediaAccessFilter.Everything, Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_favorite_is_kept_once_and_filters_every_list()
    {
        await SeedAsync();
        foreach (var (kind, id) in new[] { (FavoriteKind.Title, _book), (FavoriteKind.Title, _comicSeries), (FavoriteKind.Title, _issue), (FavoriteKind.BookSeries, _series), (FavoriteKind.Person, _author) })
        {
            (await AddAsync(kind, id)).Should().BeTrue();
            (await AddAsync(kind, id)).Should().BeTrue();
        }

        var mine = await UseAsync(f => f.GetAsync(_profileId, Token));
        mine.Titles.Should().BeEquivalentTo([_book, _comicSeries, _issue]);
        mine.Series.Should().Equal(_series);
        mine.People.Should().Equal(_author);
        await _notifier.Received(5).NotifyFavoritesChangedAsync(_profileId);

        await using var db = database.NewContext();
        var books = new BookRepository(db, new CatalogCredits([], []));
        var comics = new ComicRepository(db, new CatalogCredits([], []));
        var all = MediaAccessFilter.Everything;
        (await books.ListAsync(new BookListQuery { LibraryId = _ebooks, FavoritesOnly = true }, _profileId, all, Token)).Items.Select(b => b.Id).Should().Equal(_book);
        (await books.ListSeriesAsync(_ebooks, null, null, all, _profileId, Token)).Should().ContainSingle();
        (await books.ListSeriesAsync(_ebooks, null, null, all, Guid.NewGuid(), Token)).Should().BeEmpty();
        (await books.ListPeopleAsync(_ebooks, BookPersonRole.Author, null, all, _profileId, Token)).Should().ContainSingle().Which.Books.Should().Be(2);
        (await comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _comics, FavoritesOnly = true }, _profileId, all, Token)).Total.Should().Be(1);
        (await comics.ListIssuesAsync(new ComicIssueQuery { LibraryId = _comics, FavoritesOnly = true }, _profileId, all, Token)).Total.Should().Be(1);
        (await comics.ListPeopleAsync(_comics, null, all, _profileId, Token)).Should().ContainSingle();
        (await comics.ListPeopleAsync(_comics, null, all, Guid.NewGuid(), Token)).Should().BeEmpty();

        await UseAsync(async f => { await f.RemoveAsync(_profileId, FavoriteKind.Title, _book, Token); return true; });
        (await books.ListAsync(new BookListQuery { LibraryId = _ebooks, FavoritesOnly = true }, _profileId, all, Token)).Total.Should().Be(0);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Only_books_and_comics_the_profile_can_open_become_favorites()
    {
        await SeedAsync();
        var comicsOnly = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_comics] };

        (await AddAsync(FavoriteKind.Title, _movie)).Should().BeFalse();
        (await AddAsync(FavoriteKind.Title, Guid.NewGuid())).Should().BeFalse();
        (await AddAsync(FavoriteKind.Title, _book, comicsOnly)).Should().BeFalse();
        (await AddAsync(FavoriteKind.BookSeries, _series, comicsOnly)).Should().BeFalse();
        (await AddAsync(FavoriteKind.Person, _author, comicsOnly)).Should().BeTrue();
        await _notifier.Received(1).NotifyFavoritesChangedAsync(_profileId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Removing_a_title_or_a_profile_takes_its_favorites_with_it()
    {
        await SeedAsync();
        await AddAsync(FavoriteKind.Title, _book);
        await AddAsync(FavoriteKind.Title, _other);

        await using var db = database.NewContext();
        await db.Books.Where(b => b.Id == _book).ExecuteDeleteAsync(Token);
        (await UseAsync(f => f.GetAsync(_profileId, Token))).Titles.Should().Equal(_other);
        await db.UserProfiles.Where(p => p.Id == _profileId).ExecuteDeleteAsync(Token);
        (await db.ProfileFavorites.CountAsync(f => f.ProfileId == _profileId, Token)).Should().Be(0);
    }
}
