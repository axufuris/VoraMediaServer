using System.Net.Http.Headers;
using System.Text.Json;
using Vora.Api.Tests.Infra;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;

namespace Vora.Api.Tests;

public sealed class ReadingSearchEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly ISearchManager _search = Substitute.For<ISearchManager>();

    [Theory]
    [InlineData(null, false, false, false)]
    [InlineData("audiobooks,ebooks", true, true, false)]
    [InlineData("comics", false, false, true)]
    public async Task Only_the_types_an_app_can_open_are_searched(string? capabilities, bool ebooks, bool audiobooks, bool comics)
    {
        _search.SearchAllAsync(string.Empty, false, [], [], [], [], false, cancellationToken: TestContext.Current.CancellationToken)
            .ReturnsForAnyArgs(new GlobalSearchVM { Query = "harbor" });
        var client = factory.SharedServer(stubs => stubs.Replace(_search)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid()));
        if (capabilities != null) client.DefaultRequestHeaders.Add("X-Vora-Capabilities", capabilities);

        using var answer = JsonDocument.Parse(await client.GetStringAsync("/api/search?q=harbor", TestContext.Current.CancellationToken));

        answer.RootElement.GetProperty("books").GetArrayLength().Should().Be(0);
        answer.RootElement.GetProperty("bookPeople").GetArrayLength().Should().Be(0);
        var viewer = (ReadingSearchViewer?)_search.ReceivedCalls().Single().GetArguments()[9];
        (viewer?.ShowsEbooks, viewer?.ShowsAudiobooks, viewer?.ShowsComics).Should().Be((ebooks, audiobooks, comics));
    }
}
