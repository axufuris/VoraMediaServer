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
    private readonly Guid _profile = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> SendAsync(string path, bool isSignedIn = true)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_manager)).CreateClient();
        if (isSignedIn) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), _profile, isAdmin: false));
        using var form = new MultipartFormDataContent { { new StringContent("Title"), "file", "export.csv" } };
        return await client.PostAsync(path, form, Token);
    }

    [Theory]
    [InlineData("/api/books/import/preview?replaceRatings=true", true, false)]
    [InlineData("/api/books/import", false, true)]
    public async Task Only_the_import_saves_and_it_goes_into_the_signed_in_profile(string path, bool replaces, bool saves)
    {
        _manager.RunAsync(default, string.Empty, default, default, MediaAccessFilter.Everything, default).ReturnsForAnyArgs(new ReadingImportVM());

        using var response = await SendAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _manager.Received(1).RunAsync(_profile, "Title", replaces, saves, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Another_file_is_refused_with_the_reason()
    {
        using var response = await SendAsync("/api/books/import");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Token)).Should().Contain("Goodreads or StoryGraph export");
    }

    [Fact]
    public async Task Signing_in_is_required()
    {
        using var response = await SendAsync("/api/books/import", isSignedIn: false);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
