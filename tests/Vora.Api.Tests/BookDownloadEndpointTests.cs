using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.BookDownloads;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public sealed class BookDownloadEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly IBookDownloadManager _downloads = Substitute.For<IBookDownloadManager>();
    private readonly Guid _item = Guid.NewGuid();
    private readonly Guid _file = Guid.NewGuid();
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient Viewer(bool mayDownload = true)
    {
        var client = Anyone();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(
            Guid.NewGuid(), Guid.NewGuid(), extraClaims: [new Claim("canDownloadBookFiles", mayDownload.ToString())]));
        return client;
    }

    private HttpClient Anyone() => factory.SharedServer(stubs => stubs.Replace(_downloads)).CreateClient();

    [Fact]
    public async Task An_account_without_book_downloads_gets_nothing()
    {
        var viewer = Viewer(mayDownload: false);

        using var files = await viewer.GetAsync($"/api/book-downloads/{_item}", Token);
        using var address = await viewer.GetAsync($"/api/book-downloads/{_item}/{_file}/url", Token);
        using var sent = await viewer.PostAsync($"/api/book-downloads/{_item}/{_file}/send", null, Token);
        using var reader = await viewer.PutAsJsonAsync("/api/book-downloads/e-reader", new { address = "sam@kindle.test" }, Token);

        new[] { files.StatusCode, address.StatusCode, sent.StatusCode, reader.StatusCode }.Should().OnlyContain(status => status == HttpStatusCode.Forbidden);
        _downloads.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task The_signed_address_downloads_the_file_without_signing_in()
    {
        await File.WriteAllTextAsync(_path, "book", Token);
        _downloads.FindAsync(_item, _file, true, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>())
            .Returns(new BookDownloadResult(new BookDownload(_path, "Émile.epub", "application/epub+zip"), null));

        var address = await Viewer().GetFromJsonAsync<BookDownloadAddressVM>($"/api/book-downloads/{_item}/{_file}/url?epub=true", Token);
        using var response = await Anyone().GetAsync(address!.Url, Token);
        using var changed = await Anyone().GetAsync(address.Url + "x", Token);

        (await response.Content.ReadAsStringAsync(Token)).Should().Be("book");
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/epub+zip");
        response.Content.Headers.ContentDisposition.Should().BeEquivalentTo(new { DispositionType = "attachment", FileNameStar = "Émile.epub" });
        changed.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_title_the_viewer_cannot_open_is_not_found()
    {
        using var files = await Viewer().GetAsync($"/api/book-downloads/{_item}", Token);
        using var address = await Viewer().GetAsync($"/api/book-downloads/{_item}/{_file}/url", Token);

        files.StatusCode.Should().Be(HttpStatusCode.NotFound);
        address.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Sending_answers_with_the_reason_it_failed()
    {
        _downloads.SendAsync(default, default, default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs(BookDownloadManager.NoAddress, (string?)null);

        using var refused = await Viewer().PostAsync($"/api/book-downloads/{_item}/{_file}/send", null, Token);
        using var sent = await Viewer().PostAsync($"/api/book-downloads/{_item}/{_file}/send", null, Token);

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync(Token)).Should().Contain("email address first");
        sent.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
