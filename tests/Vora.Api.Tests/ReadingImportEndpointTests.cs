using System.Net;
using System.Net.Http.Headers;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books.Import;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class ReadingImportEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IReadingImportManager _manager = Substitute.For<IReadingImportManager>();
    private readonly IReadingServerImport _servers = Substitute.For<IReadingServerImport>();
    private readonly Guid _profile = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> SendAsync(string path, bool isSignedIn = true)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_manager).Replace(_servers)).CreateClient();
        if (isSignedIn) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), _profile, isAdmin: false));
        using var form = new MultipartFormDataContent { { new StringContent("Title"), "file", "export.csv" } };
        return await client.PostAsync(path, form, Token);
    }

    [Theory]
    [InlineData("/api/books/import/preview?replaceRatings=true", true, false)]
    [InlineData("/api/books/import", false, true)]
    public async Task Only_the_import_saves_and_it_goes_into_the_signed_in_profile(string path, bool replaces, bool saves)
    {
        _manager.RunAsync(default, string.Empty, default, default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs(new ReadingImportVM());

        using var response = await SendAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _manager.Received(1).RunAsync(_profile, "Title", replaces, saves, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Another_file_is_refused_with_the_reason()
    {
        using var response = await SendAsync("/api/books/import");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Token)).Should().Contain("Goodreads, StoryGraph or Calibre export");
    }

    private async Task<HttpResponseMessage> AskServerAsync(string path)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_manager).Replace(_servers)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), _profile, isAdmin: false));
        return await client.PostAsync(path, new StringContent("""{"key":"made-up","replaceRatings":true}""", System.Text.Encoding.UTF8, "application/json"), Token);
    }

    [Theory]
    [InlineData("/api/books/import/servers/komga_history/preview", false)]
    [InlineData("/api/books/import/servers/komga_history", true)]
    public async Task A_servers_history_goes_into_the_signed_in_profile(string path, bool saves)
    {
        _servers.RunAsync(default, string.Empty, new ReadingServerImportRequest(), default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs(new ReadingServerImportResult(new ReadingImportVM { ServerName = "Komga" }, null));

        using var response = await AskServerAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _servers.Received(1).RunAsync(_profile, "komga_history", Arg.Is<ReadingServerImportRequest>(request => request.Key == "made-up" && request.ReplaceRatings), saves, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, HttpStatusCode.BadRequest)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task A_refused_key_says_why_and_an_unknown_server_is_not_found(bool isKnown, HttpStatusCode status)
    {
        _servers.RunAsync(default, string.Empty, new ReadingServerImportRequest(), default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs(isKnown ? new ReadingServerImportResult(null, "Komga refused the key.") : null);

        using var response = await AskServerAsync("/api/books/import/servers/komga_history");

        response.StatusCode.Should().Be(status);
        if (isKnown) (await response.Content.ReadAsStringAsync(Token)).Should().Contain("refused the key");
    }

    [Fact]
    public async Task Signing_in_is_required()
    {
        using var response = await SendAsync("/api/books/import", isSignedIn: false);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
