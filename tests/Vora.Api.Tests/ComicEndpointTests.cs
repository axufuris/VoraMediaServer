using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class ComicEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly IComicPageManager _pages = Substitute.For<IComicPageManager>();
    private readonly IComicReadingManager _reading = Substitute.For<IComicReadingManager>();
    private readonly Guid _issue = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(bool signedIn = true)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_comics).Replace(_pages).Replace(_reading)).CreateClient();
        if (signedIn) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));
        return client;
    }

    [Theory]
    [InlineData("series")]
    [InlineData("issues")]
    [InlineData("people")]
    [InlineData("continue-reading")]
    public async Task Lists_need_a_signed_in_profile(string route)
    {
        using var response = await CreateClient(signedIn: false).GetAsync("/api/comics/" + route, Token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_comic_opens_at_the_saved_page_and_a_finished_one_at_the_start()
    {
        _pages.GetPagesAsync(_issue, default, default, default, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new ComicPagesAnswer(new ComicPagesVM(), null));
        _reading.GetStateAsync(default, _issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new ComicReadingStateVM { PageIndex = 7 }, new ComicReadingStateVM { PageIndex = 7, IsFinished = true });
        var client = CreateClient();

        using var open = await client.GetAsync($"/api/comics/issues/{_issue}/pages?largestSide=2048", Token);
        using var again = await client.GetAsync($"/api/comics/issues/{_issue}/pages?largestSide=2048", Token);

        open.StatusCode.Should().Be(HttpStatusCode.OK);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        await _pages.Received(1).GetPagesAsync(_issue, null, 2048, 7, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
        await _pages.Received(1).GetPagesAsync(_issue, null, 2048, 0, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_comic_that_cannot_be_opened_says_why_and_an_unknown_one_is_not_found()
    {
        _pages.GetPagesAsync(default, default, default, default, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new ComicPagesAnswer(null, "The archive is damaged."), new ComicPagesAnswer(null, null));

        using var broken = await CreateClient().GetAsync($"/api/comics/issues/{_issue}/pages", Token);
        using var unknown = await CreateClient().GetAsync($"/api/comics/issues/{_issue}/pages", Token);

        broken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await broken.Content.ReadAsStringAsync(Token)).Should().Contain("The archive is damaged.");
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_page_address_works_without_signing_in()
    {
        _pages.OpenPageAsync("good", 2, 480, new ComicPiece(1, 3), Arg.Any<CancellationToken>()).Returns(_ => new ComicPageImage(new MemoryStream([1, 2, 3]), "image/jpeg"));
        var client = CreateClient(signedIn: false);

        using var page = await client.GetAsync("/api/comics/pages/good/2?w=480&piece=1&of=3", Token);
        using var refused = await client.GetAsync("/api/comics/pages/bad/2?w=480", Token);

        page.StatusCode.Should().Be(HttpStatusCode.OK);
        page.Content.Headers.ContentType?.MediaType.Should().Be("image/jpeg");
        page.Headers.CacheControl?.Private.Should().BeTrue();
        (await page.Content.ReadAsByteArrayAsync(Token)).Should().Equal(1, 2, 3);
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_series_is_marked_as_read_up_to_an_issue()
    {
        var series = Guid.NewGuid();
        _reading.SetSeriesFinishedAsync(default, series, true, _issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(true, false);

        using var done = await CreateClient().PostAsJsonAsync($"/api/comics/series/{series}/finished", new { throughIssueId = _issue }, Token);
        using var unknown = await CreateClient().PostAsJsonAsync($"/api/comics/series/{series}/finished", new { throughIssueId = _issue }, Token);

        done.StatusCode.Should().Be(HttpStatusCode.NoContent);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
