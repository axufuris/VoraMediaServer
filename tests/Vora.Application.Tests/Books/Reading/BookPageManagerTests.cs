using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SixLabors.ImageSharp;
using Vora.Application.Books;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Application.Tests.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books.Reading;

public sealed class BookPageManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-book-pages-").FullName;
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly Guid _book = Guid.NewGuid();
    private readonly BookPageManager _manager;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public BookPageManagerTests()
    {
        var signer = new StreamingTokenSigner(Microsoft.Extensions.Options.Options.Create(new Application.Auth.JwtOptions { SecretKey = new string('k', 64) }), NullLogger<StreamingTokenSigner>.Instance);
        var pdf = new PdfPageProcess(PdfPageHostEntry.Options());
        var reader = new ComicReader(new ComicPageCache(Path.Combine(_root, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance), pdf, Substitute.For<IAvifDecoder>());
        _books.GetFactsAsync(_book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookFacts(_book, null, 0, null, BookFormat.EBook));
        _manager = new BookPageManager(_books, reader, pdf, signer, NullLogger<BookPageManager>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Keep(params (string Name, byte[] Content)[] files) =>
        _books.GetFilesAsync(_book, Arg.Any<CancellationToken>()).Returns(files.Select(file =>
        {
            var path = Path.Combine(_root, file.Name);
            File.WriteAllBytes(path, file.Content);
            return new BookFile(path, 0, null, Guid.NewGuid());
        }).ToList());

    private async Task<Size> OpenAsync(string url)
    {
        var parts = url.Split('/', '?', '=');
        using var page = await _manager.OpenPageAsync(parts[4], int.Parse(parts[5]), int.Parse(parts[7]), Token);
        return page == null ? default : (await Image.LoadAsync(page.Content, Token)).Size;
    }

    [Fact]
    public async Task A_pdf_opens_as_pages_with_its_contents_where_reading_stopped()
    {
        Keep(("a.epub", []), ("a.pdf", TestComics.Pdf(null, null, [("One", 0), ("Two", 2)], (300, 400), (600, 400), (300, 400))));
        var state = new ReadingStateVM { Locator = BookPagePlaces.LocatorFor(1, 0.5), Progress = 0.5 };

        var pages = (await _manager.GetPagesAsync(_book, null, null, state, MediaAccessFilter.Everything, Token)).Pages;

        pages.Should().NotBeNull();
        pages?.StartPage.Should().Be(1);
        pages?.Pages.Select(p => p.IsDoublePage).Should().Equal(false, true, false);
        pages?.Contents.Select(c => (c.Title, c.PageIndex)).Should().Equal(("One", 0), ("Two", 2));
        (await OpenAsync(pages?.Pages[0].SmallUrl ?? "")).Should().Be(new Size(240, 320));
        (await OpenAsync(pages?.Pages[0].ZoomUrl ?? "")).Width.Should().Be(3200);
        (await OpenAsync((pages?.Pages[0].SmallUrl ?? "").Replace("/pages/", "/pages/x"))).Should().Be(default(Size));
    }

    [Fact]
    public async Task No_page_is_larger_than_a_screen_can_draw()
    {
        Keep(("a.pdf", TestComics.Pdf((300, 400))));

        var page = (await _manager.GetPagesAsync(_book, null, 2048, null, MediaAccessFilter.Everything, Token)).Pages?.Pages.Single();

        (await OpenAsync(page?.ZoomUrl ?? "")).Should().Be(new Size(1200, 1600));
    }

    [Fact]
    public async Task Says_why_it_has_no_pages()
    {
        Keep(("a.epub", []));
        (await _manager.GetPagesAsync(_book, null, null, null, MediaAccessFilter.Everything, Token)).WhyNot.Should().Be(BookPageManager.HasNoPages);

        Keep(("a.pdf", "%PDF-1.4 broken"u8.ToArray()));
        (await _manager.GetPagesAsync(_book, null, null, null, MediaAccessFilter.Everything, Token)).WhyNot.Should().Contain("damaged");

        (await _manager.GetPagesAsync(Guid.NewGuid(), null, null, null, MediaAccessFilter.Everything, Token)).Should().Be(new BookPagesAnswer(null, null));
    }

    [Theory]
    [InlineData(null, 0.5, 5)]
    [InlineData("""{"href":"one.xhtml","type":"application/xhtml+xml","locations":{"position":3}}""", 1.0, 10)]
    [InlineData("""{"href":"book.pdf","type":"application/pdf","locations":{"position":3}}""", 0.9, 2)]
    [InlineData("""{"href":"book.pdf","type":"application/pdf","locations":{"position":300}}""", 0.9, 10)]
    [InlineData("not json", 0, 0)]
    public void The_page_comes_from_the_place_or_else_from_how_far_the_book_was_read(string? locator, double progress, int page) =>
        BookPagePlaces.PageFor(locator, progress, 11).Should().Be(page);
}
