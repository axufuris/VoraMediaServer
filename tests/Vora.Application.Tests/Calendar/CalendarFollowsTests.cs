using Vora.Application.Books.Import;
using Vora.Application.Calendar;
using Vora.Application.Media;
using Vora.Application.Requests.Approval;
using Vora.Domain.Entities.Discovery;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Calendar;

public class CalendarFollowsTests
{
    private readonly Guid _profile = Guid.NewGuid();
    private readonly ICalendarFollowsRepository _follows = Substitute.For<ICalendarFollowsRepository>();
    private readonly IReadingImportRepository _library = Substitute.For<IReadingImportRepository>();
    private readonly IReadingApprovalRepository _reading = Substitute.For<IReadingApprovalRepository>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public CalendarFollowsTests()
    {
        Wants();
        _follows.GetShowsBeingWatchedAsync(default, [], default).ReturnsForAnyArgs(new HashSet<Guid>());
        _follows.GetComicSeriesAsync(default, [], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([]);
        _follows.GetBookSeriesAsync(default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([]);
        _follows.GetFavoritePeopleAsync(default, Token).ReturnsForAnyArgs([]);
        _library.GetShelfAsync(MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([]);
        _reading.GetSeriesBeingReadAsync(default, Token).ReturnsForAnyArgs([]);
    }

    private void Wants(params UserWatchlistItem[] entries) => _follows.GetWatchlistAsync(_profile, Arg.Any<CancellationToken>()).Returns([.. entries]);

    private async Task<CalendarEventDto> MarkAsync(CalendarEventDto entry) =>
        (await new CalendarFollows(_follows, _library, _reading).MarkAsync(_profile, [entry], MediaAccessFilter.Everything, Token)).Single();

    private static CalendarEventDto Book(string type = "EBook") => new()
    {
        Id = "b", ExternalId = "hc:77", ExternalProviderId = "chaptarr", Title = "The Paper Lighthouse", SubTitle = "Ada Example", MediaType = type, SeriesNames = ["Harbour Tales"]
    };

    [Fact]
    public async Task A_film_on_the_profiles_own_watchlist_is_followed_and_a_show_with_the_same_id_is_not()
    {
        Wants(new UserWatchlistItem { ExternalId = "42", ProviderId = "tmdb_discovery", Type = "Movie" });

        (await MarkAsync(new CalendarEventDto { ExternalId = "42", ExternalProviderId = "tmdb_discovery", MediaType = "Movie" })).IsFollowed.Should().BeTrue();
        (await MarkAsync(new CalendarEventDto { ExternalId = "42", ExternalProviderId = "tmdb_discovery", MediaType = "Episode" })).IsFollowed.Should().BeFalse();
    }

    [Fact]
    public async Task Someone_elses_watchlist_dot_is_not_following()
    {
        (await MarkAsync(new CalendarEventDto { ExternalId = "42", ExternalProviderId = "tmdb_discovery", MediaType = "Movie", IsWatchlisted = true })).IsFollowed.Should().BeFalse();
    }

    [Fact]
    public async Task A_show_the_profile_is_watching_is_followed()
    {
        var show = Guid.NewGuid();
        _follows.GetShowsBeingWatchedAsync(_profile, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(show)), Arg.Any<CancellationToken>()).Returns([show]);

        (await MarkAsync(new CalendarEventDto { LibraryItemId = show, MediaType = "Episode" })).IsFollowed.Should().BeTrue();
    }

    [Theory]
    [InlineData("EBook", "chaptarr", "hc:77", "Other", "Nobody", true)]
    [InlineData("EBook", "isbn", "9780000000002", "the paper lighthouse", "Ada Example", true)]
    [InlineData("Audiobook", "chaptarr", "hc:77", "The Paper Lighthouse", "Ada Example", false)]
    [InlineData("EBook", "title", "x", "The Paper Lighthouse", "Somebody Else", false)]
    public async Task A_wanted_book_is_marked_in_its_own_format(string type, string provider, string id, string title, string author, bool marked)
    {
        Wants(new UserWatchlistItem { Type = type, ProviderId = provider, ExternalId = id, Title = title, Author = author });

        var book = await MarkAsync(Book());

        (book.IsWatchlisted, book.IsFollowed).Should().Be((marked, marked));
    }

    [Theory]
    [InlineData("Harbour Tales", "Ada Example", true)]
    [InlineData("Harbour Tales", "Somebody Else", false)]
    [InlineData("Lamps", "Ada Example", false)]
    public async Task The_next_book_of_a_series_being_read_is_followed(string series, string author, bool followed)
    {
        _reading.GetSeriesBeingReadAsync(_profile, Arg.Any<CancellationToken>()).Returns([new SeriesOnShelf(series, author, 2)]);

        var book = await MarkAsync(Book("Audiobook"));

        (book.IsFollowed, book.IsWatchlisted).Should().Be((followed, false));
    }

    [Theory]
    [InlineData("Harbour Tales", "Ada Example", true, true)]
    [InlineData("Harbour Tales", "Ada Example", false, true)]
    [InlineData("Harbour Tales", "Somebody Else", true, false)]
    [InlineData("Lamps", "Ada Example", true, false)]
    public async Task A_book_names_its_series_on_the_shelf_and_is_followed_when_that_is_a_favorite(string name, string author, bool isFavorite, bool found)
    {
        var series = new BookSeriesOnShelf(Guid.NewGuid(), name, author, isFavorite);
        _follows.GetBookSeriesAsync(default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([series]);

        var book = await MarkAsync(Book());

        (book.BookSeriesId, book.IsFollowed).Should().Be((found ? series.Id : (Guid?)null, found && isFavorite));
    }

    [Theory]
    [InlineData("Ada Example", true)]
    [InlineData("Somebody Else", false)]
    public async Task A_book_by_a_favorite_author_is_followed(string person, bool followed)
    {
        _follows.GetFavoritePeopleAsync(default, Token).ReturnsForAnyArgs([person]);

        (await MarkAsync(Book())).Should().BeEquivalentTo(new { IsFollowed = followed, BookSeriesId = (Guid?)null });
    }

    [Fact]
    public async Task An_issue_of_a_favorite_comic_series_is_followed()
    {
        _follows.GetComicSeriesAsync(default, [], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([new ComicSeriesOnShelf(Guid.NewGuid(), "9001", false, true)]);

        (await MarkAsync(new CalendarEventDto { ExternalId = "9001", MediaType = "Comic" })).IsFollowed.Should().BeTrue();
    }

    [Fact]
    public async Task A_book_on_the_shelf_opens_only_in_the_same_format()
    {
        var shelved = new ShelfBook(Guid.NewGuid(), BookFormat.EBook, "The Paper Lighthouse", "Ada Example", null, null);
        _library.GetShelfAsync(MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([shelved]);

        (await MarkAsync(Book())).Should().BeEquivalentTo(new { LibraryItemId = (Guid?)shelved.Id, IsInLibrary = true });
        (await MarkAsync(Book("Audiobook"))).LibraryItemId.Should().BeNull();
    }

    [Fact]
    public async Task An_issue_of_a_wanted_comic_series_is_followed()
    {
        var series = new ComicSeriesOnShelf(Guid.NewGuid(), "9001", false, false);
        _follows.GetComicSeriesAsync(default, [], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([series]);
        _follows.GetWatchlistAsync(default, Token).ReturnsForAnyArgs([
            new UserWatchlistItem { Type = "Comic", Title = "Harbor Watch", MediaItemId = series.Id },
            new UserWatchlistItem { Type = "Comic", Title = "Paper Lanterns", ProviderId = "kapowarr_requester", ExternalId = "9002" },
            new UserWatchlistItem { Type = "Comic", Title = "Tide Table", ProviderId = "anilist_discovery", ExternalId = "9003" }]);

        foreach (var (id, wanted) in new[] { ("9001", true), ("9002", true), ("9003", false) })
        {
            (await MarkAsync(new CalendarEventDto { ExternalId = id, MediaType = "Comic" })).Should().BeEquivalentTo(new { IsWatchlisted = wanted, IsFollowed = wanted });
        }
    }

    [Fact]
    public async Task An_issue_of_a_comic_series_being_read_is_followed()
    {
        var series = new ComicSeriesOnShelf(Guid.NewGuid(), "9001", true, false);
        _follows.GetComicSeriesAsync(default, [], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([series]);

        (await MarkAsync(new CalendarEventDto { ExternalId = "9001", MediaType = "Comic" })).Should().BeEquivalentTo(new { LibraryItemId = (Guid?)series.Id, IsFollowed = true, IsInLibrary = false });
        (await MarkAsync(new CalendarEventDto { ExternalId = "9002", MediaType = "Comic" })).IsFollowed.Should().BeFalse();
    }
}
