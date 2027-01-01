using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Api.Tests;

public class EbookEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IEbookOpener _opener = Substitute.For<IEbookOpener>();
    private readonly IEbookNarrationSound _narration = Substitute.For<IEbookNarrationSound>();
    private readonly IAnnotationManager _annotations = Substitute.For<IAnnotationManager>();
    private readonly IBookScanRepository _scans = Substitute.For<IBookScanRepository>();
    private readonly IReadingManager _reading = Substitute.For<IReadingManager>();
    private readonly IReadAlongManager _readAlong = Substitute.For<IReadAlongManager>();
    private readonly IBookPageManager _pages = Substitute.For<IBookPageManager>();
    private readonly Guid _book = Guid.NewGuid();
    private readonly Guid _audiobook = Guid.NewGuid();

    public EbookEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        _books.GetFactsAsync(_book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookFacts(_book, null, 0, null, BookFormat.EBook));
        _books.GetFactsAsync(_audiobook, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookFacts(_audiobook, null, 60, null, BookFormat.Audiobook));
        _scans.GetUnreadableFilesAsync(default, default).ReturnsForAnyArgs([]);
    }

    private HttpClient CreateClient(bool? isAdmin = false)
    {
        var client = _factory.SharedServer(stubs => stubs.Replace(_books).Replace(_opener).Replace(_narration).Replace(_annotations).Replace(_scans).Replace(_reading).Replace(_readAlong).Replace(_pages)).CreateClient();
        if (isAdmin is { } admin) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: admin));
        return client;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_book_that_cannot_be_opened_says_why()
    {
        _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(null, "This book is protected."));

        using var response = await CreateClient().GetAsync($"/api/books/{_book}/read-url", Token);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(Token)).Should().Contain("This book is protected.");
    }

    [Fact]
    public async Task The_pages_of_a_pdf_come_with_an_address_that_works_without_signing_in()
    {
        _pages.GetPagesAsync(_book, null, 2048, Arg.Any<ReadingStateVM?>(), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>())
            .Returns(new BookPagesAnswer(new BookPagesVM { BookId = _book, Pages = [new BookPageImageVM { Width = 600, Height = 800, LargeUrl = "/api/books/pages/token/0?w=1600" }] }, null));
        _pages.GetPagesAsync(_audiobook, null, null, Arg.Any<ReadingStateVM?>(), Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookPagesAnswer(null, "It is protected."));
        _pages.OpenPageAsync("token", 0, 1600, Arg.Any<CancellationToken>()).Returns(new Application.Comics.ComicPageImage(new MemoryStream([1, 2, 3]), "image/webp"));

        var pages = await CreateClient().GetFromJsonAsync<BookPagesVM>($"/api/books/{_book}/pages?largestSide=2048", Token);
        using var refused = await CreateClient().GetAsync($"/api/books/{_audiobook}/pages", Token);
        using var page = await CreateClient(isAdmin: null).GetAsync(pages?.Pages[0].LargeUrl, Token);
        using var missing = await CreateClient(isAdmin: null).GetAsync("/api/books/pages/token/1?w=1600", Token);

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        page.Content.Headers.ContentType?.MediaType.Should().Be("image/webp");
        (await page.Content.ReadAsByteArrayAsync(Token)).Should().Equal(1, 2, 3);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_reading_address_works_without_signing_in_and_only_for_the_file_it_names()
    {
        var file = Guid.NewGuid();
        _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(file, null));

        var address = await CreateClient().GetFromJsonAsync<EbookAddressVM>($"/api/books/{_book}/read-url", Token);
        var baseUrl = address?.BaseUrl ?? string.Empty;
        baseUrl.Should().StartWith("/api/books/read/").And.EndWith("/");

        using var page = await CreateClient(isAdmin: null).GetAsync(baseUrl + "manifest.json", Token);
        page.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _opener.Received(1).OpenAsync(_book, file, Arg.Any<CancellationToken>());

        _opener.ClearReceivedCalls();
        using var altered = await CreateClient(isAdmin: null).GetAsync("/api/books/read/x" + baseUrl["/api/books/read/".Length..] + "manifest.json", Token);
        altered.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _opener.DidNotReceiveWithAnyArgs().OpenAsync(default, default, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Serves_the_narration_a_book_brings_along()
    {
        var file = Guid.NewGuid();
        var path = Path.Combine(Path.GetTempPath(), $"vora-narrated-{Guid.NewGuid():N}.epub");
        await File.WriteAllBytesAsync(path, NarratedEpub.Build(), Token);
        try
        {
            _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(file, null));
            _opener.OpenAsync(_book, file, Arg.Any<CancellationToken>()).Returns(Ebook.Open(path));
            _narration.GetAsync(null!, null!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new EbookSound([new BookFile("0.mp3", 30, "mp3")], new Dictionary<string, double> { ["a.mp3"] = 30 }));
            var address = await CreateClient().GetFromJsonAsync<EbookAddressVM>($"/api/books/{_book}/read-url", Token);
            var client = CreateClient(isAdmin: null);

            (await client.GetStringAsync(address!.BaseUrl + "manifest.json", Token)).Should().Contain("narration.json").And.Contain("narration/index.m3u8");
            (await client.GetStringAsync(address.BaseUrl + "narration.json", Token)).Should().Contain("\"fragment\":\"s1\"").And.Contain("\"begin\":1");
            (await client.GetStringAsync(address.BaseUrl + "narration/index.m3u8", Token)).Should().Contain("11.ts").And.NotContain("12.ts");
            (await client.GetStringAsync(address.BaseUrl + "narration/2/index.m3u8", Token)).Should().Contain("5.ts").And.NotContain("6.ts");
            using var past = await client.GetAsync(address.BaseUrl + "narration/12.ts", Token);
            past.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_book_read_aloud_has_its_sentences_unless_it_brings_a_recording(bool hasRecording)
    {
        var file = Guid.NewGuid();
        var path = Path.Combine(Path.GetTempPath(), $"vora-aloud-{Guid.NewGuid():N}.epub");
        await File.WriteAllBytesAsync(path, NarratedEpub.Build(hasRecording), Token);
        try
        {
            var book = Ebook.Open(path);
            _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(file, null));
            _opener.OpenAsync(_book, file, Arg.Any<CancellationToken>()).Returns(book);
            _opener.ReadSpokenPagesAsync(book, Arg.Any<CancellationToken>()).Returns(new EbookContent("[\"sentences\"]"u8.ToArray(), "application/json"));
            _opener.ReadAsync(book, "p.xhtml", Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call => new EbookContent(System.Text.Encoding.UTF8.GetBytes($"marked {call.ArgAt<bool>(2)}"), "text/plain"));
            _opener.ReadDocumentAsync(book, "p.xhtml", Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call => new EbookContent(System.Text.Encoding.UTF8.GetBytes($"marked {call.ArgAt<bool>(2)}"), "text/plain"));
            _narration.GetAsync(null!, null!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new EbookSound([new BookFile("0.mp3", 30, "mp3")], new Dictionary<string, double> { ["a.mp3"] = 30 }));
            var address = (await CreateClient().GetFromJsonAsync<EbookAddressVM>($"/api/books/{_book}/read-url?readAloud=true", Token))!.BaseUrl;
            var client = CreateClient(isAdmin: null);

            var manifest = await client.GetStringAsync(address + "manifest.json", Token);
            manifest.Should().Contain("narration.json");
            manifest.Contains("narration-audio").Should().Be(hasRecording);
            (await client.GetStringAsync(address + "narration.json", Token)).Contains("sentences").Should().Be(!hasRecording);
            (await client.GetStringAsync(address + "content/p.xhtml", Token)).Should().Be($"marked {!hasRecording}");
            (await client.GetStringAsync(address + "document/p.xhtml", Token)).Should().Be($"marked {!hasRecording}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Reading_aloud_excludes_an_audiobook_and_needs_read_along()
    {
        var file = Guid.NewGuid();
        _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(file, null));
        using var both = await CreateClient().GetAsync($"/api/books/{_book}/read-url?readAloud=true&audiobookId={_audiobook}", Token);
        both.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var path = Path.Combine(Path.GetTempPath(), $"vora-aloud-{Guid.NewGuid():N}.epub");
        await File.WriteAllBytesAsync(path, NarratedEpub.Build(withSound: false), Token);
        try
        {
            _opener.OpenAsync(_book, file, Arg.Any<CancellationToken>()).Returns(Ebook.Open(path));
            var denied = CreateClient(isAdmin: null);
            denied.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), extraClaims: [new("canUseReadAlong", "False")]));
            var address = (await denied.GetFromJsonAsync<EbookAddressVM>($"/api/books/{_book}/read-url?readAloud=true", Token))!.BaseUrl;
            (await denied.GetStringAsync(address + "manifest.json", Token)).Should().NotContain("narration");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{\"kind\":\"Highlight\",\"locator\":\"{}\"}")]
    [InlineData("{\"kind\":\"Bookmark\"}")]
    [InlineData("{\"kind\":\"Bookmark\",\"locator\":\"{}\",\"color\":\"Black\"}")]
    public async Task An_annotation_that_makes_no_sense_is_refused(string body)
    {
        using var response = await CreateClient().PostAsync($"/api/books/{_book}/annotations", new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await _annotations.DidNotReceiveWithAnyArgs().AddAsync(default, default, null!, null!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Read_along_is_refused_until_it_is_ready_and_hidden_from_accounts_without_it()
    {
        _opener.FindReadableFileAsync(_book, Arg.Any<CancellationToken>()).Returns(new EbookOpening(Guid.NewGuid(), null));
        _readAlong.FindMapAsync(default, default, default, Arg.Any<CancellationToken>()).ReturnsForAnyArgs((ReadAlongMap?)null);

        using var early = await CreateClient().GetAsync($"/api/books/{_book}/read-url?audiobookId={_audiobook}", Token);
        using var wrong = await CreateClient().GetAsync($"/api/books/{_book}/read-url?audiobookId={_book}", Token);
        var denied = CreateClient(isAdmin: null);
        denied.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), extraClaims: [new("canUseReadAlong", "False")]));
        using var hidden = await denied.GetAsync($"/api/books/{_book}/read-url?audiobookId={_audiobook}", Token);

        early.StatusCode.Should().Be(HttpStatusCode.Conflict);
        wrong.StatusCode.Should().Be(HttpStatusCode.NotFound);
        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_an_admin_manages_read_along_and_links_books()
    {
        var viewer = CreateClient();
        using var overview = await viewer.GetAsync("/api/read-along", Token);
        using var make = await viewer.PostAsync($"/api/books/{_book}/read-along/{_audiobook}", null, Token);
        using var link = await viewer.PostAsJsonAsync($"/api/books/{_book}/link", new { otherBookId = _audiobook }, Token);
        _readAlong.RequestAsync(_book, _audiobook, Arg.Any<CancellationToken>()).Returns(ReadAlongRequestOutcome.TurnedOffForLibrary);
        using var off = await CreateClient(isAdmin: true).PostAsync($"/api/books/{_book}/read-along/{_audiobook}", null, Token);

        new[] { overview, make, link }.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Forbidden);
        off.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await off.Content.ReadAsStringAsync(Token)).Should().Contain("Read-along is off for this library.");
    }

    [Fact]
    public async Task Only_an_admin_sees_the_files_that_could_not_be_read()
    {
        using var viewer = await CreateClient().GetAsync($"/api/books/unreadable-files?libraryId={Guid.NewGuid()}", Token);
        using var admin = await CreateClient(isAdmin: true).GetAsync($"/api/books/unreadable-files?libraryId={Guid.NewGuid()}", Token);

        viewer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        admin.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Notes_are_answered_as_a_markdown_file()
    {
        _annotations.ExportAsync(Arg.Any<Guid>(), _book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new NotesFile("Café - notes.md", "# Café"));

        using var response = await CreateClient().GetAsync($"/api/books/{_book}/annotations/markdown", Token);

        response.Content.Headers.ContentType!.ToString().Should().Be("text/markdown; charset=utf-8");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("Café - notes.md");
        (await response.Content.ReadAsStringAsync(Token)).Should().Be("# Café");
        (await CreateClient().GetAsync($"/api/books/{Guid.NewGuid()}/annotations/markdown", Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_series_is_marked_as_read_up_to_a_book()
    {
        var series = Guid.NewGuid();
        var book = Guid.NewGuid();
        _reading.SetSeriesFinishedAsync(default, series, true, default, book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(true, false);

        using var done = await CreateClient().PostAsJsonAsync($"/api/books/series/{series}/finished", new { throughBookId = book }, Token);
        using var unknown = await CreateClient().PostAsJsonAsync($"/api/books/series/{series}/finished", new { finished = false, format = "EBook" }, Token);

        done.StatusCode.Should().Be(HttpStatusCode.NoContent);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _reading.Received(1).SetSeriesFinishedAsync(Arg.Any<Guid>(), series, true, null, book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
        await _reading.Received(1).SetSeriesFinishedAsync(Arg.Any<Guid>(), series, false, BookFormat.EBook, null, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }
}
