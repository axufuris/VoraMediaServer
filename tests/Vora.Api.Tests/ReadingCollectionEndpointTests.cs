using System.Net.Http.Headers;
using Vora.Api.Tests.Infra;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Api.Tests;

public sealed class ReadingCollectionEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly ICollectionManager _collections = Substitute.For<ICollectionManager>();

    [Theory]
    [InlineData(null)]
    [InlineData("ebooks,audiobooks,comics")]
    [InlineData("reading-collections")]
    [InlineData("reading-collections,ebooks", LibraryType.EBook)]
    [InlineData("reading-collections,ebooks,audiobooks,comics", LibraryType.EBook, LibraryType.Audiobook, LibraryType.Comic)]
    public async Task Books_and_comics_reach_only_apps_that_show_them_in_collections(string? capabilities, params LibraryType[] expected)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_collections)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid()));
        if (capabilities != null) client.DefaultRequestHeaders.Add("X-Vora-Capabilities", capabilities);

        using var response = await client.GetAsync($"/api/collections/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        var access = _collections.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MediaAccessFilter>().First();
        access.CollectedReading.Should().BeEquivalentTo(expected);
    }
}
