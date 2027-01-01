using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Discovery;
using Vora.Application.Discovery.Requests;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Discovery;

public sealed class ReadingDiscoveryTests
{
    private readonly IReadingDiscoveryRepository _own = Substitute.For<IReadingDiscoveryRepository>();
    private readonly IReadingImportRepository _shelf = Substitute.For<IReadingImportRepository>();
    private readonly IRequestRepository _requests = Substitute.For<IRequestRepository>();
    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly IDiscoveryRepository _rows = Substitute.For<IDiscoveryRepository>();
    private readonly IDiscoveryProvider _films = Substitute.For<IDiscoveryProvider>();
    private readonly IDiscoveryProvider _books = Substitute.For<IDiscoveryProvider>();
    private readonly List<DiscoveryRowConfig> _stored = [];
    private readonly DiscoveryReader _reader = new(Guid.NewGuid());
    private readonly ISpoilerGuard _spoilers = Substitute.For<ISpoilerGuard>();
    private readonly ReadingDiscovery _reading;
    private readonly DiscoveryManager _manager;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ReadingDiscoveryTests()
    {
        _films.Id.Returns("films");
        _films.Sections.Returns([DiscoverySections.Screen]);
        _films.GetAvailableRowsAsync(Arg.Any<CancellationToken>()).Returns([new DiscoveryRowDefinitionDto { Id = "hits", Name = "Hits", ProviderId = "films" }]);
        _books.Id.Returns("books");
        _books.ProviderName.Returns("Books Online");
        _books.Sections.Returns([DiscoverySections.EBook]);
        _books.IsConfiguredAsync(Arg.Any<CancellationToken>()).Returns(true);
        _books.GetAvailableRowsAsync(Arg.Any<CancellationToken>()).Returns([new DiscoveryRowDefinitionDto { Id = "trending", Name = "Trending", ProviderId = "books", Section = DiscoverySections.EBook, IsOnByDefault = true }]);
        _rows.GetRowConfigsAsync().Returns(_ => _stored.ToList());
        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryType>>>()).Returns([LibraryType.Movie, LibraryType.EBook]);
        _shelf.GetShelfAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns([]);
        _requests.GetOpenRequestsAsync().Returns([]);
        _spoilers.FindHiddenAsync(Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
        _reading = new ReadingDiscovery(_own, _shelf, _requests, _libraries, _spoilers, [_films, _books], NullLogger<ReadingDiscovery>.Instance);
        _manager = new DiscoveryManager([_films, _books], [], _rows, Substitute.For<IMediaRepository>(), _requests, _reading, NullLogger<DiscoveryManager>.Instance);
    }

    private static DiscoveryItemDto Book(string title, string author = "Ada Example", string type = "EBook") =>
        new() { ExternalId = title, ProviderId = "books", Title = title, Type = type, Authors = [new DiscoveryCreatorDto(author)] };

    [Fact]
    public async Task An_app_that_does_not_know_reading_rows_gets_none()
    {
        (await _manager.GetAdminRowConfigsAsync(Token)).Select(row => row.RowId).Should().Equal("hits");
        var asking = () => _manager.GetRowItemsAsync("books", "trending", cancellationToken: Token);
        await asking.Should().ThrowAsync<KeyNotFoundException>();
        (await _manager.GetItemDetailsAsync("books", "1", "EBook", Token)).Should().BeNull();
        await _manager.SearchAsync("harbour", Token);
        await _books.DidNotReceive().SearchAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reading_rows_are_on_from_the_start_for_the_libraries_the_server_has()
    {
        var rows = await _manager.GetAdminRowConfigsAsync(Token, showReading: true);

        rows.Where(row => row.IsEnabled).Select(row => (row.Section, row.RowId, row.ProviderName)).Should().Equal(
            ("EBook", "next_in_series_ebook", "This server"),
            ("EBook", "more_by_authors_ebook", "This server"),
            ("EBook", "popular_ebook", "This server"),
            ("EBook", "trending", "Books Online"));
        rows.Should().ContainSingle(row => !row.IsEnabled).Which.Section.Should().Be("Screen");
    }

    [Fact]
    public async Task A_popular_book_the_reader_has_not_reached_keeps_its_cover_back()
    {
        var (reached, later, profileId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _own.GetPopularBooksAsync(BookFormat.EBook, Arg.Any<MediaAccessFilter>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([
            new ServerTitle(reached, "Harbour", "Ada Example", 2001, "/one.jpg"), new ServerTitle(later, "Lanterns", "Ada Example", 2003, "/two.jpg")]);
        _spoilers.FindHiddenAsync(profileId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([later]);

        var row = await _reading.GetRowItemsAsync("popular_ebook", profileId, MediaViewer.Everyone, Token);

        row.Select(title => title.PosterUrl).Should().Equal("/one.jpg", null);
    }

    [Fact]
    public async Task A_row_switched_off_stays_off()
    {
        _stored.Add(new DiscoveryRowConfig { ProviderId = "books", RowId = "trending", IsEnabled = false });

        var asking = () => _manager.GetRowItemsAsync("books", "trending", cancellationToken: Token, reader: _reader);

        await asking.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Saving_from_an_older_page_keeps_the_reading_rows()
    {
        _stored.Add(new DiscoveryRowConfig { ProviderId = "books", RowId = "trending", Name = "Trending", IsEnabled = false });
        _stored.Add(new DiscoveryRowConfig { ProviderId = "films", RowId = "gone", Name = "Gone", IsEnabled = true });

        await _manager.UpdateAdminRowConfigsAsync([new DiscoveryRowConfigRequest { ProviderId = "films", RowId = "hits", Name = "Hits", IsEnabled = true }]);

        await _rows.Received().UpdateRowConfigsAsync(Arg.Is<List<DiscoveryRowConfig>>(saved =>
            saved.Count == 2 && saved[1].RowId == "trending" && !saved[1].IsEnabled && saved[1].OrderIndex == 1));
    }

    [Fact]
    public async Task A_book_is_marked_when_it_is_here_in_either_format_or_asked_for()
    {
        var (ebook, recording) = (Guid.NewGuid(), Guid.NewGuid());
        _shelf.GetShelfAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns([
            new ShelfBook(ebook, BookFormat.EBook, "The Harbour", "Ada Example", null, null),
            new ShelfBook(recording, BookFormat.Audiobook, "Lanterns", "Ada Example", null, null)]);
        _requests.GetOpenRequestsAsync().Returns([new MediaRequest { ExternalId = "hc:1", Title = "Tides", Type = "EBook", Status = RequestStatus.Pending, DetailsJson = new ReadingRequestDetails { Author = "Ada Example" }.ToJson() }]);
        _books.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns([Book("Harbour"), Book("Lanterns"), Book("Tides"), Book("Harbour", "Bo Sample")]);

        var books = (await _manager.GetRowItemsAsync("books", "trending", cancellationToken: Token, reader: _reader)).ToList();

        books.Select(book => (book.InLibrary, book.MediaItemId, book.OtherEditionId, book.RequestStatus)).Should().Equal(
            (true, ebook, null, null),
            (false, null, recording, null),
            (false, null, null, RequestStatus.Pending),
            (false, null, null, null));
    }

    [Fact]
    public async Task Requests_are_not_shown_to_someone_who_cannot_ask()
    {
        _requests.GetOpenRequestsAsync().Returns([new MediaRequest { ExternalId = "hc:1", Title = "Tides", Type = "EBook", DetailsJson = new ReadingRequestDetails { Author = "Ada Example" }.ToJson() }]);

        (await _reading.FindLocalAsync([Book("Tides")], new MediaViewer(MediaAccessFilter.Everything, false), Token)).Single().RequestStatus.Should().BeNull();
    }

    [Fact]
    public async Task A_comic_is_found_by_the_name_of_its_series()
    {
        var series = Guid.NewGuid();
        _own.GetComicSeriesAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns([new SeriesTitle(series, "The Harbor Watch"), new SeriesTitle(Guid.NewGuid(), "???")]);

        var found = await _reading.FindLocalAsync([Book("Harbor Watch", type: "Comic"), Book("!!!", type: "Comic")], MediaViewer.Everyone, Token);

        found.Select(copy => copy.MediaItemId).Should().Equal(series, null);
    }

    [Fact]
    public async Task More_by_an_author_leaves_out_what_is_here_and_survives_a_failure()
    {
        _own.GetAuthorsReadAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(["Ada Example", "Ada Example; Cy Other", "Bo Sample"]);
        _shelf.GetShelfAsync(Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns([new ShelfBook(Guid.NewGuid(), BookFormat.EBook, "Harbour", "Ada Example", null, null)]);
        _books.GetByAuthorAsync("Ada Example", Arg.Any<CancellationToken>()).Returns([Book("Harbour"), .. Enumerable.Range(1, 9).Select(n => Book($"Book {n}"))]);
        _books.GetByAuthorAsync("Bo Sample", Arg.Any<CancellationToken>()).Returns<IEnumerable<DiscoveryItemDto>>(_ => throw new HttpRequestException("down"));

        var more = await _reading.GetRowItemsAsync("more_by_authors_ebook", Guid.NewGuid(), MediaViewer.Everyone, Token);

        more.Select(book => book.Title).Should().Equal("Book 1", "Book 2", "Book 3", "Book 4", "Book 5", "Book 6");
        await _books.Received(1).GetByAuthorAsync("Ada Example", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_search_nobody_could_answer_says_so()
    {
        _books.SearchAsync("harbour", Arg.Any<CancellationToken>()).Returns<IEnumerable<DiscoveryItemDto>>(_ => throw new HttpRequestException("Books Online is busy"));

        var searching = () => _manager.SearchReadingAsync("EBook", "harbour", MediaViewer.Everyone, Token);

        (await searching.Should().ThrowAsync<HttpRequestException>()).WithMessage("Books Online is busy");
        (await _manager.SearchReadingAsync("Comic", "harbour", MediaViewer.Everyone, Token)).Should().BeEmpty();
    }
}
