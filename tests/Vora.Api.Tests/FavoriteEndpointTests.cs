using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Vora.Api.Tests.Infra;
using Vora.Application.Favorites;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public sealed class FavoriteEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IFavoritesManager _favorites = Substitute.For<IFavoritesManager>();
    private readonly Guid _profileId = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient Client(bool signedIn = true)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_favorites)).CreateClient();
        if (signedIn) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), _profileId));
        return client;
    }

    [Fact]
    public async Task Someone_signed_out_has_no_favorites() =>
        (await Client(signedIn: false).GetAsync("/api/favorites", Token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Theory]
    [InlineData("titles", FavoriteKind.Title)]
    [InlineData("series", FavoriteKind.BookSeries)]
    [InlineData("people", FavoriteKind.Person)]
    public async Task Each_kind_is_added_and_removed_for_the_profile(string path, FavoriteKind kind)
    {
        var (known, unknown) = (Guid.NewGuid(), Guid.NewGuid());
        _favorites.AddAsync(_profileId, kind, known, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(true);
        var client = Client();

        (await client.PutAsync($"/api/favorites/{path}/{known}", null, Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutAsync($"/api/favorites/{path}/{unknown}", null, Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.DeleteAsync($"/api/favorites/{path}/{known}", Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await _favorites.Received(1).RemoveAsync(_profileId, kind, known, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_ids_come_back_by_kind()
    {
        var title = Guid.NewGuid();
        _favorites.GetAsync(_profileId, Arg.Any<CancellationToken>()).Returns(new FavoritesVM { Titles = [title] });

        using var answer = JsonDocument.Parse(await Client().GetStringAsync("/api/favorites", Token));

        answer.RootElement.GetProperty("titles")[0].GetGuid().Should().Be(title);
        answer.RootElement.GetProperty("series").GetArrayLength().Should().Be(0);
        answer.RootElement.GetProperty("people").GetArrayLength().Should().Be(0);
    }
}
