using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute.ExceptionExtensions;
using Vora.Application.Books;
using Vora.Application.Books.UpNext;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Books.UpNext;

public sealed class BookUpNextManagerTests
{
    private static readonly Guid ProfileId = Guid.NewGuid();
    private static readonly Guid BookId = Guid.NewGuid();
    private static readonly Guid SeriesId = Guid.NewGuid();
    private readonly IBookUpNextRepository _shelf = Substitute.For<IBookUpNextRepository>();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IBookSeriesProvider _provider = Substitute.For<IBookSeriesProvider>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly BookUpNextManager _manager;
    private MediaAccessFilter _access = MediaAccessFilter.Everything;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public BookUpNextManagerTests()
    {
        _settings.GetPluginSettingAsync(Arg.Any<string>(), Arg.Any<string>()).Returns((string?)null);
        _provider.Id.Returns("order");
        _provider.Name.Returns("Order");
        _provider.Credit.Returns(new CatalogCredit("From Order", "https://example.com"));
        _provider.FindSeriesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(CatalogAnswer<BookSeriesFacts>.Found(new BookSeriesFacts(3, new NextBookSeries("The Second Harbour", ["Harbour Two"], "https://example.com/2"))));
        _books.GetItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), ProfileId, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>().Select(id => new BookListItemVM { Id = id }).ToList());
        Reading(new BookPlace(BookFormat.EBook, "Ada Example", SeriesId, "The Harbour", 3));
        _manager = new BookUpNextManager(_shelf, _books, [_provider], _settings, new BookSeriesCache(), NullLogger<BookUpNextManager>.Instance);
    }

    private void Reading(BookPlace? place) => _shelf.GetPlaceAsync(BookId, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(place);

    private void OnShelf(SeriesOnShelf? series) =>
        _shelf.FindSeriesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<BookFormat>(), ProfileId, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(series);

    private Task<BookUpNextVM?> AskAsync() => _manager.GetAsync(ProfileId, BookId, _access, Token);

    [Fact]
    public async Task The_next_book_of_the_series_comes_first_and_nobody_is_asked()
    {
        var next = Guid.NewGuid();
        _shelf.FindNextInSeriesAsync(Arg.Any<BookPlace>(), ProfileId, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(next);

        var upNext = (await AskAsync())!;

        (upNext.Kind, upNext.Book?.Id, upNext.SeriesId).Should().Be((BookUpNextKind.NextBook, next, SeriesId));
        await _provider.DidNotReceive().FindSeriesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task After_the_last_book_the_next_series_is_found_in_the_library_by_any_of_its_names()
    {
        var first = Guid.NewGuid();
        var nextSeries = Guid.NewGuid();
        _shelf.FindSeriesAsync(Arg.Is<IReadOnlyCollection<string>>(keys => keys.Contains(BookNames.SeriesKey("Harbour Two", "Ada Example"))), BookFormat.EBook, ProfileId, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>())
            .Returns(new SeriesOnShelf(nextSeries, "Harbour Two", first));

        var upNext = (await AskAsync())!;

        (upNext.Kind, upNext.Book?.Id, upNext.SeriesId, upNext.SeriesName, upNext.HasMissingBooks).Should().Be((BookUpNextKind.NextSeries, first, nextSeries, "Harbour Two", false));
        upNext.Credit!.Text.Should().Be("From Order");
    }

    [Fact]
    public async Task A_source_that_requires_no_credit_gets_none()
    {
        _provider.Credit.Returns((CatalogCredit?)null);

        var upNext = (await AskAsync())!;

        upNext.Kind.Should().Be(BookUpNextKind.NextSeries);
        upNext.Credit.Should().BeNull();
    }

    [Fact]
    public async Task A_next_series_that_is_not_on_the_server_is_named()
    {
        var upNext = (await AskAsync())!;

        (upNext.Kind, upNext.Book, upNext.SeriesId, upNext.SeriesName, upNext.PageUrl).Should().Be((BookUpNextKind.NextSeries, null, null, "The Second Harbour", "https://example.com/2"));
    }

    [Fact]
    public async Task Books_missing_between_here_and_the_next_series_are_pointed_out()
    {
        Reading(new BookPlace(BookFormat.EBook, "Ada Example", SeriesId, "The Harbour", 2));

        (await AskAsync())!.HasMissingBooks.Should().BeTrue();
    }

    [Fact]
    public async Task A_restricted_reader_is_not_told_about_a_series_they_cannot_open()
    {
        _access = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [Guid.NewGuid()] };

        (await AskAsync())!.Kind.Should().Be(BookUpNextKind.None);
    }

    [Fact]
    public async Task A_next_series_already_read_is_not_offered()
    {
        OnShelf(new SeriesOnShelf(Guid.NewGuid(), "The Second Harbour", null));

        (await AskAsync())!.Kind.Should().Be(BookUpNextKind.None);
    }

    [Fact]
    public async Task An_answer_is_kept_but_a_failure_is_asked_again()
    {
        var found = CatalogAnswer<BookSeriesFacts>.Found(new BookSeriesFacts(null, null));
        _provider.FindSeriesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException());
        (await AskAsync())!.Kind.Should().Be(BookUpNextKind.None);

        _provider.ClearReceivedCalls();
        _provider.FindSeriesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(found);
        await AskAsync();
        await AskAsync();

        await _provider.Received(1).FindSeriesAsync("The Harbour", "Ada Example", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_book_outside_a_series_has_nothing_next_and_a_hidden_book_is_not_found()
    {
        Reading(new BookPlace(BookFormat.EBook, "Ada Example", null, null, null));
        (await AskAsync())!.Kind.Should().Be(BookUpNextKind.None);

        Reading(null);
        (await AskAsync()).Should().BeNull();
    }
}
