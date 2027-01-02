using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Linq.Expressions;
using Vora.Application.Analysis;
using Vora.Application.Books.Details;
using Vora.Application.Books.Scanning;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Net;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Books;

public class BookDetailsManagerTests
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly Guid _library = Guid.NewGuid();
    private readonly IBookDetailsRepository _books = Substitute.For<IBookDetailsRepository>();
    private readonly ICatalogRetries _retries = Substitute.For<ICatalogRetries>();
    private readonly IReadingRulesHistory _rules = Substitute.For<IReadingRulesHistory>();
    private readonly ISafeImageDownloader _images = Substitute.For<ISafeImageDownloader>();
    private readonly IBookCoverStore _covers = Substitute.For<IBookCoverStore>();
    private readonly List<IBookMetadataProvider> _providers = [];
    private readonly List<Guid> _again = [];

    private IBookMetadataProvider Provider(string id, params LibraryKind[] kinds)
    {
        var provider = Substitute.For<IBookMetadataProvider>();
        provider.Id.Returns(id);
        provider.Name.Returns(id);
        provider.SupportedLibraryKinds.Returns(kinds);
        provider.IsConfiguredAsync(Arg.Any<CancellationToken>()).Returns(true);
        provider.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookMetadata>.NotFound());
        _providers.Add(provider);
        return provider;
    }

    private BookToLookUp Book(BookToLookUp? like = null)
    {
        var book = (like ?? new BookToLookUp { Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "Example Book" }) with { LibraryId = _library };
        _books.GetAsync(book.Id, Arg.Any<CancellationToken>()).Returns(book);
        return book;
    }

    private void Due(params BookToLookUp[] due) =>
        _books.GetDueAsync(_library, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>()).Returns(due.Select(b => b.Id).ToList());

    private BookDetailsManager Manager(LibraryType type = LibraryType.Audiobook)
    {
        var libraries = Substitute.For<ILibraryRepository>();
        libraries.GetProjectedByIdAsync(_library, Arg.Any<Expression<Func<MediaLibrary, LibraryType?>>>()).Returns((LibraryType?)type);
        _books.GetToAskAgainAsync(_library, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(_again);
        _images.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Png);
        _covers.Save(Arg.Any<byte[]>(), ".png", Arg.Any<string>()).Returns("/api/artwork/custom/book_cover_1.png");
        return new BookDetailsManager(libraries, _books, _providers, _images, _covers, _retries, _rules, Substitute.For<IClientNotifier>(), NullLogger<BookDetailsManager>.Instance);
    }

    private static CatalogAnswer<BookMetadata> Found(BookMetadata? like = null) => CatalogAnswer<BookMetadata>.Found(like ?? new BookMetadata { ProviderId = "X1", Title = "Example Book" });

    [Fact]
    public async Task The_source_for_audiobooks_only_is_asked_before_the_general_one()
    {
        var general = Provider("a_general", LibraryKind.EBook, LibraryKind.Audiobook);
        var audio = Provider("z_audio", LibraryKind.Audiobook);
        var book = Book();
        Due(book);

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        Received.InOrder(() =>
        {
            audio.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>());
            general.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>());
        });
        await _books.Received(1).SaveNotFoundAsync(book.Id, "a_general", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_source_that_gives_no_answer_is_left_alone_for_the_rest_of_the_run_and_nothing_is_stored()
    {
        var limited = Provider("limited", LibraryKind.Audiobook);
        var until = DateTime.UtcNow.AddMinutes(40);
        limited.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookMetadata>.Unavailable(CatalogProblem.RateLimited, until));
        Due(Book(), Book(), Book());

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await limited.Received(1).FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>());
        await _books.DidNotReceive().SaveNotFoundAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _retries.Received(1).Wait(_library, until);
    }

    [Fact]
    public async Task One_failed_answer_skips_that_book_and_the_source_is_still_asked_about_the_others()
    {
        var shaky = Provider("shaky", LibraryKind.Audiobook);
        shaky.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookMetadata>.Unavailable(CatalogProblem.Unreachable), CatalogAnswer<BookMetadata>.NotFound());
        Due(Book(), Book(), Book());

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await shaky.Received(3).FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>());
        await _books.Received(2).SaveNotFoundAsync(Arg.Any<Guid>(), "shaky", Arg.Any<CancellationToken>());
        _retries.Received(1).Wait(_library, Arg.Is<DateTime>(until => until > DateTime.UtcNow.AddMinutes(55)));
    }

    [Fact]
    public async Task A_known_match_with_another_title_is_looked_up_again_and_kept_when_nothing_better_is_found()
    {
        var general = Provider("general", LibraryKind.Audiobook);
        var wrong = new BookMetadata { ProviderId = "W1", Title = "Some Other Book" };
        general.FindBookAsync(Arg.Is<BookQuery>(q => q.ProviderId == "W1"), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookMetadata>.Found(wrong));
        general.FindBookAsync(Arg.Is<BookQuery>(q => q.ProviderId == null), Arg.Any<CancellationToken>())
            .Returns(CatalogAnswer<BookMetadata>.Found(wrong with { ProviderId = "W2", Title = "First Light" }), CatalogAnswer<BookMetadata>.NotFound());
        var known = new KnownCatalogLink("general", "W1", null, [], DateTime.UtcNow.AddDays(-1));
        Due(Book(new BookToLookUp { Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "First Light", Links = [known] }));

        await Manager().LookUpLibraryAsync(_library, DateTime.UtcNow, new NullTaskProgressReporter(), Token);
        await Manager().LookUpLibraryAsync(_library, DateTime.UtcNow, new NullTaskProgressReporter(), Token);

        await _books.Received(1).SaveFoundAsync(Arg.Any<Guid>(), "general", Arg.Is<FoundBook>(f => f.Book.ProviderId == "W2"), false, Arg.Any<CancellationToken>());
        await _books.Received(1).SaveFoundAsync(Arg.Any<Guid>(), "general", Arg.Is<FoundBook>(f => f.Book.ProviderId == "W1"), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_match_from_before_the_rules_changed_is_searched_again_unless_an_admin_set_the_title()
    {
        var general = Provider("general", LibraryKind.Audiobook);
        general.FindBookAsync(Arg.Is<BookQuery>(q => q.ProviderId == "OLD"), Arg.Any<CancellationToken>()).Returns(Found(new BookMetadata { ProviderId = "OLD", Title = "First Light" }));
        general.FindBookAsync(Arg.Is<BookQuery>(q => q.ProviderId == null), Arg.Any<CancellationToken>()).Returns(Found(new BookMetadata { ProviderId = "NEW", Title = "Dawn" }));
        _rules.InUseSinceAsync(ReadingRules.Matches).Returns(DateTime.UtcNow.AddHours(-1));
        BookToLookUp Matched(DateTime at) => new() { Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "First Light", Links = [new KnownCatalogLink("general", "OLD", null, [], at)] };
        var (old, byHand, recent) = (Book(Matched(DateTime.UtcNow.AddDays(-1))), Book(Matched(DateTime.UtcNow.AddDays(-1)) with { IsTitleLocked = true }), Book(Matched(DateTime.UtcNow)));
        _again.AddRange([old.Id, byHand.Id, recent.Id]);
        Due();

        (await Manager().HasWorkAsync(_library, Token)).Should().BeTrue();
        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await _books.Received(1).SaveFoundAsync(old.Id, "general", Arg.Is<FoundBook>(f => f.Book.ProviderId == "NEW"), false, Arg.Any<CancellationToken>());
        await _books.Received(1).SaveFoundAsync(byHand.Id, "general", Arg.Is<FoundBook>(f => f.Book.ProviderId == "OLD"), false, Arg.Any<CancellationToken>());
        await _books.DidNotReceive().SaveFoundAsync(recent.Id, Arg.Any<string>(), Arg.Any<FoundBook>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_cover_is_fetched_only_for_a_book_without_one()
    {
        Provider("audio", LibraryKind.Audiobook).FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>())
            .Returns(Found(new BookMetadata { ProviderId = "X1", Title = "Example Book", CoverUrl = "https://example.org/cover.png" }));
        var bare = Book();
        var covered = Book(new BookToLookUp { Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "Covered", HasCover = true });
        Due(bare, covered);

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await _images.Received(1).DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _books.Received(1).SaveFoundAsync(bare.Id, "audio", Arg.Is<FoundBook>(f => f.CoverUrl != null), false, Arg.Any<CancellationToken>());
        await _books.Received(1).SaveFoundAsync(covered.Id, "audio", Arg.Is<FoundBook>(f => f.CoverUrl == null), false, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(3600, true, true)]
    [InlineData(3603, true, true)]
    [InlineData(3660, true, false)]
    [InlineData(3600, false, false)]
    public async Task Chapters_are_taken_only_when_the_recording_is_the_same_length(double seconds, bool isAccurate, bool taken)
    {
        var audio = Provider("audio", LibraryKind.Audiobook);
        audio.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>()).Returns(Found(new BookMetadata { ProviderId = "B000000001", Asin = "B000000001", Title = "Example Book" }));
        audio.GetChaptersAsync("B000000001", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookChapterList>.Found(new BookChapterList
        {
            Asin = "B000000001",
            Duration = TimeSpan.FromHours(1),
            IsAccurate = isAccurate,
            Chapters = [new BookChapter("One", TimeSpan.Zero, TimeSpan.FromMinutes(30)), new BookChapter("Two", TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30))]
        }));
        var book = Book(new BookToLookUp { Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "Example Book", LengthSeconds = seconds });
        Due(book);

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await _books.Received(1).SaveFoundAsync(book.Id, "audio", Arg.Is<FoundBook>(f => f.Chapters != null == taken), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_author_without_a_picture_is_looked_up_once_by_name()
    {
        var audio = Provider("audio", LibraryKind.Audiobook);
        audio.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>())
            .Returns(Found(new BookMetadata { ProviderId = "X1", Title = "Example Book", Authors = [new BookPerson("Ada Exámple", "A1"), new BookPerson("Someone Else", "A2")] }));
        audio.GetAuthorAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookAuthorMetadata>.NotFound());
        var ada = new BookAuthorToLookUp(Guid.NewGuid(), "Ada Example", false, []);
        Due(Book(new BookToLookUp
        {
            Id = Guid.NewGuid(), LibraryId = _library, Format = BookFormat.Audiobook, Title = "Example Book",
            Authors = [ada, new BookAuthorToLookUp(Guid.NewGuid(), "Someone Else", false, ["audio"])]
        }));

        await Manager().LookUpLibraryAsync(_library, null, new NullTaskProgressReporter(), Token);

        await audio.Received(1).GetAuthorAsync("A1", Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _books.Received(1).SaveAuthorAsync(ada.Id, "audio", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task One_book_says_whether_nothing_matched_or_nobody_answered()
    {
        var audio = Provider("audio", LibraryKind.Audiobook);
        var book = Book();

        Assert.Equal(CatalogLookupOutcome.NoMatch, await Manager().LookUpBookAsync(book.Id, Token));
        audio.FindBookAsync(Arg.Any<BookQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<BookMetadata>.Unavailable(CatalogProblem.Unreachable));
        Assert.Equal(CatalogLookupOutcome.Unavailable, await Manager().LookUpBookAsync(book.Id, Token));
        Assert.Equal(CatalogLookupOutcome.NotInLibrary, await Manager().LookUpBookAsync(Guid.NewGuid(), Token));
    }

    [Fact]
    public async Task Other_libraries_are_never_looked_up()
    {
        var audio = Provider("audio", LibraryKind.Audiobook);

        Assert.False(await Manager(LibraryType.Movie).HasWorkAsync(_library, Token));
        await audio.DidNotReceive().IsConfiguredAsync(Arg.Any<CancellationToken>());
    }
}
