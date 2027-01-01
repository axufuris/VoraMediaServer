using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books.Import;
using Vora.Application.Books.Reading;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Discovery;
using Vora.Application.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Books.Import;

public class ReadingImportManagerTests
{
    private const string Isbn = "9780306406157";

    private readonly Guid _profile = Guid.NewGuid();
    private readonly List<ShelfBook> _shelf = [];
    private readonly List<UserReadingState> _states = [];
    private readonly List<ReadingHistoryEntry> _history = [];
    private readonly List<UserMediaRating> _ratings = [];
    private readonly List<UserWatchlistItem> _wanted = [];
    private readonly IReadingImportRepository _books = Substitute.For<IReadingImportRepository>();
    private readonly IEbookPlaces _places = Substitute.For<IEbookPlaces>();
    private readonly IReadingWatchlist _watchlist = Substitute.For<IReadingWatchlist>();
    private readonly List<ShelfComic> _comics = [];
    private readonly List<ShelfFile> _files = [];
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly ReadingImportManager _manager;

    public ReadingImportManagerTests()
    {
        _books.GetShelfAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(_ => _shelf.ToList());
        _books.GetComicShelfAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(_ => _comics.ToList());
        _books.GetFilesAsync(Arg.Any<CancellationToken>()).Returns(_ => _files.ToList());
        _books.GetStatesAsync(_profile, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(_ => _states.ToList());
        _books.GetFinishedReadsAsync(_profile, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(_ => _history.ToList());
        _books.GetRatingsAsync(_profile, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(_ => _ratings.ToList());
        _books.When(b => b.Add(Arg.Any<UserReadingState>())).Do(call => _states.Add(call.Arg<UserReadingState>()));
        _books.When(b => b.Add(Arg.Any<ReadingHistoryEntry>())).Do(call => _history.Add(call.Arg<ReadingHistoryEntry>()));
        _books.When(b => b.Add(Arg.Any<UserMediaRating>())).Do(call => _ratings.Add(call.Arg<UserMediaRating>()));
        _books.GetWantedAsync(_profile, Arg.Any<CancellationToken>()).Returns(_ => _wanted.ToList());
        _books.When(b => b.Add(Arg.Any<UserWatchlistItem>())).Do(call => _wanted.Add(call.Arg<UserWatchlistItem>()));
        _books.When(b => b.Remove(Arg.Any<UserWatchlistItem>())).Do(call => _wanted.Remove(call.Arg<UserWatchlistItem>()));
        _books.TrySaveAsync(Arg.Any<CancellationToken>()).Returns(true);
        _manager = new ReadingImportManager(_books, _places, _watchlist, _notifier, NullLogger<ReadingImportManager>.Instance);
    }

    private ShelfBook Own(string title, string author = "Ada Example", BookFormat format = BookFormat.EBook, string? isbn = null, Guid? work = null)
    {
        var book = new ShelfBook(Guid.NewGuid(), format, title, author, isbn, work);
        _shelf.Add(book);
        return book;
    }

    private static string Row(string title, string author = "Ada Example", string isbn = "", string format = "digital", string status = "read", string dates = "", string count = "1", string stars = "") =>
        $"\"{title}\",\"{author}\",,{isbn},{format},{status},2020/01/01,,\"{dates}\",{count},{stars},";

    private async Task<ReadingImportVM> ImportAsync(string row, bool replaceRatings = false, bool save = true) =>
        (await _manager.RunAsync(_profile, $"{ReadingExportTests.StoryGraphHeader}\n{row}\n", replaceRatings, save, new MediaAccessFilter { HasAllLibraryAccess = true }, TestContext.Current.CancellationToken))!;

    private ShelfComic OwnIssue(string series, string? number, int? volume = null, int? pages = 20, int? year = null, string? comicVineId = null, string? issueKey = null)
    {
        var comic = new ShelfComic(Guid.NewGuid(), Guid.NewGuid(), Application.Books.BookNames.TitleKey(series), year, year, issueKey ?? $"made-up|{number}|{volume}", number, volume, comicVineId, pages);
        _comics.Add(comic);
        return comic;
    }

    private Task<ReadingImportVM> ImportAsync(params ReadTitle[] titles) =>
        _manager.RunAsync(_profile, "Made-up server", new ReadingHistory(titles), false, true, new MediaAccessFilter { HasAllLibraryAccess = true }, TestContext.Current.CancellationToken);

    private static ReadTitle Title(ReadTitleKind kind, string title, double progress = 0.5) => new() { Kind = kind, Title = title, Authors = ["Ada Example"], Progress = progress, LastReadAt = new DateTime(2024, 3, 2, 20, 15, 0, DateTimeKind.Utc) };

    [Theory]
    [InlineData(3600, 900)]
    [InlineData(7200, 1800)]
    public async Task An_audiobook_keeps_its_second_when_the_recording_is_the_same_and_its_share_when_it_is_not(double elsewhere, double second)
    {
        _shelf.Add(new ShelfBook(Guid.NewGuid(), BookFormat.Audiobook, "Salt", "Ada Example", null, null, "B000TEST01", 3610));

        var result = await ImportAsync(Title(ReadTitleKind.Audiobook, "Another name", second / elsewhere) with { Asin = "b000test01", PositionSeconds = second, LengthSeconds = elsewhere });

        result.Should().BeEquivalentTo(new { ServerName = "Made-up server", Source = (ReadingExportSource?)null, InLibrary = 1, Started = 1, PlacesAdded = 1 });
        var state = _states.Should().ContainSingle().Subject;
        state.PositionSeconds.Should().BeApproximately(elsewhere == 3600 ? 900 : 902.5, 0.001);
        state.LastReadAt.Should().Be(new DateTime(2024, 3, 2, 20, 15, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task A_book_opens_where_its_share_falls_and_a_known_place_is_never_moved()
    {
        var salt = Own("Salt");
        var stone = Own("Stone");
        _states.Add(new UserReadingState { ProfileId = _profile, MediaItemId = stone.Id, Progress = 0.1, Locator = "{}" });
        _places.FindAsync(salt.Id, 0.5, Arg.Any<CancellationToken>()).Returns(new EbookPlaceFound("""{"href":"two.xhtml"}""", 0.48));

        var result = await ImportAsync(Title(ReadTitleKind.Book, "Salt"), Title(ReadTitleKind.Book, "Stone"));

        result.Should().BeEquivalentTo(new { InLibrary = 2, Started = 1, PlacesAdded = 1 });
        _states[1].Should().BeEquivalentTo(new { MediaItemId = salt.Id, Progress = 0.48, Locator = """{"href":"two.xhtml"}""" });
        _states[0].Progress.Should().Be(0.1);
    }

    [Fact]
    public async Task Issues_are_found_by_number_year_and_Comic_Vine_and_never_guessed()
    {
        var first = OwnIssue("The Paper Comet", "1", year: 2001);
        OwnIssue("The Paper Comet", "1", year: 2015);
        var linked = OwnIssue("Somewhere Else", "9", comicVineId: "4321");
        var volume = OwnIssue("Tin Garden", null, volume: 3);
        var numbered = OwnIssue("Salt Roads", null, volume: 2);
        var comic = Title(ReadTitleKind.Comic, "An issue");

        var result = await ImportAsync(
            comic with { Series = "Paper Comet (2001)", Number = "001", IsFinished = true, FinishedAt = new DateTime(2024, 1, 5, 9, 0, 0, DateTimeKind.Utc) },
            comic with { Series = "Paper Comet", Number = "1" },
            comic with { Series = "Unknown", Number = "2", ComicVineId = "4321", PageIndex = 40 },
            comic with { Series = "Tin Garden", Volume = 3, PageIndex = 7 },
            comic with { Series = "Tin Garden", Volume = 3, Number = "12" },
            comic with { Series = "Tin Garden", Number = "3" },
            comic with { Series = "Salt Roads", Number = "2", Path = "/data/Renamed/Renamed v02.cbz" });

        result.Should().BeEquivalentTo(new { Books = 7, Comics = 7, InLibrary = 4, NotInLibrary = 3, NewlyRead = 1, DatesAdded = 1, Started = 3, PlacesAdded = 2 });
        result.Missing.Select(missing => missing.Title).Should().BeEquivalentTo("Paper Comet #1", "Tin Garden #12", "Tin Garden #3");
        _states.Should().Contain(state => state.MediaItemId == numbered.Id);
        _states.Single(state => state.MediaItemId == first.Id).IsFinished.Should().BeTrue();
        _states.Single(state => state.MediaItemId == linked.Id).PageIndex.Should().Be(19);
        _states.Single(state => state.MediaItemId == volume.Id).PageIndex.Should().Be(7);
        await _watchlist.Received(4).TakeComicOffAsync(_profile, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_same_file_is_the_same_title_whatever_it_is_called()
    {
        var comic = OwnIssue("Paper Comet", "1");
        var book = Own("Salt");
        _files.Add(new ShelfFile(comic.Id, @"D:\comics\Comet 001.cbz", 1234));
        _files.Add(new ShelfFile(book.Id, "/books/salt.pdf", 99));
        _files.Add(new ShelfFile(Guid.NewGuid(), "/hidden/secret.pdf", 5));

        var result = await ImportAsync(
            Title(ReadTitleKind.Comic, "Other") with { Path = "/data/Comet 001.cbz", Size = 1234 },
            Title(ReadTitleKind.Unknown, "Other") with { Path = "/data/Salt.pdf", Size = 99, IsFinished = true },
            Title(ReadTitleKind.Unknown, "Other") with { Path = "/data/secret.pdf", Size = 5 });

        result.Should().BeEquivalentTo(new { InLibrary = 2, NotInLibrary = 1, Comics = 1 });
        _states.Select(state => state.MediaItemId).Should().BeEquivalentTo([comic.Id, book.Id]);
    }

    [Fact]
    public async Task A_read_book_is_marked_with_its_dates_and_a_second_import_adds_nothing()
    {
        var book = Own("Salt");
        var row = Row("Salt", dates: "2022/01/01-2022/01/10, 2023/05/08", count: "2", stars: "4.25");

        var first = await ImportAsync(row);
        var second = await ImportAsync(row);

        first.Should().BeEquivalentTo(new { Books = 1, InLibrary = 1, NewlyRead = 1, DatesAdded = 2, RatingsAdded = 1, IsSaved = true });
        second.Should().BeEquivalentTo(new { NewlyRead = 0, AlreadyRead = 1, DatesAdded = 0, RatingsAdded = 0, RatingsKept = 1 });
        var state = _states.Should().ContainSingle().Subject;
        state.Should().BeEquivalentTo(new { MediaItemId = book.Id, IsFinished = true, TimesFinished = 2, FinishedAt = new DateTime(2023, 5, 8, 12, 0, 0, DateTimeKind.Utc) });
        _history.Should().HaveCount(2).And.OnlyContain(h => h.IsClosed && h.Progress == 1);
        _ratings.Single().Rating.Should().Be(8.5m);
    }

    [Fact]
    public async Task The_to_read_shelf_goes_on_the_watchlist_once()
    {
        var owned = Own("Salt", format: BookFormat.Audiobook);
        var file = string.Join('\n', Row("Salt", status: "to-read"), Row("Stone", isbn: "9780306406157", status: "to-read"), Row("Sand", status: "to-read"));

        var first = await ImportAsync(file);
        var second = await ImportAsync(file);

        first.Should().BeEquivalentTo(new { WantToRead = 3, WantToReadAdded = 3, NotInLibrary = 2 });
        second.WantToReadAdded.Should().Be(0);
        _wanted.Should().HaveCount(3);
        _wanted[0].Should().BeEquivalentTo(new { MediaItemId = (Guid?)owned.Id, Type = "Audiobook", ExternalId = "", Author = "Ada Example" });
        _wanted[1].Should().BeEquivalentTo(new { MediaItemId = (Guid?)null, Type = "EBook", ExternalId = "9780306406157", ProviderId = WantedBook.ByIsbn });
        _wanted[2].Should().BeEquivalentTo(new { ProviderId = WantedBook.ByTitle });
        _wanted[2].ExternalId.Length.Should().Be(64);
        await _notifier.Received(1).NotifyWatchlistUpdatedAsync(_profile);
    }

    [Fact]
    public async Task A_book_that_was_started_stays_off_the_watchlist_and_a_read_one_leaves_it()
    {
        var started = Own("Salt");
        _states.Add(new UserReadingState { ProfileId = _profile, MediaItemId = started.Id, StartedAt = DateTime.UtcNow });
        Own("Stone", isbn: "9780306406157");
        _wanted.Add(new UserWatchlistItem { Title = "Stone", Author = "Ada Example", Type = "EBook", ExternalId = "9780306406157", ProviderId = WantedBook.ByIsbn });

        (await ImportAsync(Row("Salt", status: "to-read"))).WantToReadAdded.Should().Be(0);
        await ImportAsync(Row("Stone", status: "read"));

        _wanted.Should().BeEmpty();
    }

    [Fact]
    public async Task Both_editions_are_marked_and_the_dates_go_on_the_one_that_was_read()
    {
        var work = Guid.NewGuid();
        var ebook = Own("Salt", isbn: Isbn, work: work);
        var audiobook = Own("Salt", format: BookFormat.Audiobook, work: work);

        await ImportAsync(Row("Another name", isbn: Isbn, format: "audio", dates: "2022/01/10"));

        _states.Select(s => s.MediaItemId).Should().BeEquivalentTo([ebook.Id, audiobook.Id]);
        _history.Single().MediaItemId.Should().Be(audiobook.Id);
    }

    [Fact]
    public async Task A_date_vora_recorded_itself_a_day_off_is_not_added_again()
    {
        var book = Own("Salt");
        _history.Add(new ReadingHistoryEntry { ProfileId = _profile, MediaItemId = book.Id, FinishedAt = new DateTime(2022, 1, 11, 3, 0, 0, DateTimeKind.Utc) });

        (await ImportAsync(Row("Salt", dates: "2022/01/10"))).DatesAdded.Should().Be(0);
    }

    [Theory]
    [InlineData("2022/01/10", false)]
    [InlineData("", false)]
    [InlineData("2024/06/01", true)]
    public async Task A_book_being_read_again_keeps_its_place_unless_it_was_finished_since(string finished, bool isMarked)
    {
        var book = Own("Salt");
        _states.Add(new UserReadingState { ProfileId = _profile, MediaItemId = book.Id, Progress = 0.4, Locator = "{}", LastReadAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc) });

        await ImportAsync(Row("Salt", dates: finished));

        _states.Single().Should().BeEquivalentTo(new { IsFinished = isMarked, Progress = 0.4, TimesFinished = 1 });
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 10)]
    public async Task A_rating_already_in_vora_changes_only_when_asked(bool replace, int expected)
    {
        var book = Own("Salt");
        _ratings.Add(new UserMediaRating { ProfileId = _profile, MediaItemId = book.Id, Rating = 4 });

        await ImportAsync(Row("Salt", stars: "5"), replace);

        _ratings.Single().Rating.Should().Be(expected);
    }

    [Fact]
    public async Task A_book_being_read_is_started_without_a_place()
    {
        Own("Salt");

        (await ImportAsync(Row("Salt", status: "currently-reading"))).Started.Should().Be(1);

        _states.Single().Should().BeEquivalentTo(new { IsFinished = false, Progress = 0d, StartedAt = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc) });
        (await ImportAsync(Row("Salt", status: "currently-reading"))).Started.Should().Be(0);
    }

    [Theory]
    [InlineData("Salt: A Novel", "Salt", true)]
    [InlineData("Salt", "Salt: A Novel", true)]
    [InlineData("The Salt", "Salt", true)]
    [InlineData("Salt 2", "Salt", false)]
    public async Task Titles_match_with_and_without_a_subtitle(string exported, string owned, bool matches)
    {
        Own(owned);

        (await ImportAsync(Row(exported))).InLibrary.Should().Be(matches ? 1 : 0);
    }

    [Fact]
    public async Task A_short_title_that_fits_two_books_matches_neither_and_another_author_never_matches()
    {
        Own("Salt: The Sea");
        Own("Salt: The Mine");
        Own("Stone", "Bo Sample");

        (await ImportAsync(Row("Salt"))).InLibrary.Should().Be(0);
        var result = await ImportAsync(Row("Stone", status: "to-read"));

        result.Should().BeEquivalentTo(new { NotInLibrary = 1, WantToRead = 1 });
        result.Missing.Single().Should().BeEquivalentTo(new { Title = "Stone", Author = "Ada Example", Shelf = ExportedShelf.ToRead });
    }

    [Fact]
    public async Task A_preview_saves_nothing()
    {
        Own("Salt");

        var result = await ImportAsync(Row("Salt"), save: false);

        result.Should().BeEquivalentTo(new { NewlyRead = 1, IsSaved = false });
        await _books.DidNotReceive().TrySaveAsync(Arg.Any<CancellationToken>());
        _books.Received(1).Discard();
        await _notifier.DidNotReceive().NotifyReadingStateChangedAsync(Arg.Any<Guid>(), Arg.Any<Guid>());
    }
}
