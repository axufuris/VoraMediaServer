using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books.Recaps;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class RecapEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IRecapManager _recaps = Substitute.For<IRecapManager>();

    [Fact]
    public async Task A_recap_belongs_to_the_signed_in_profile()
    {
        var profile = Guid.NewGuid();
        var book = Guid.NewGuid();
        _recaps.StartAsync(profile, book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookRecapVM { IsOn = true, State = RecapState.Making });
        _recaps.StartCharactersAsync(profile, book, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new BookCharactersVM { State = RecapState.Ready, Characters = [new BookCharacterVM { Name = "Mara" }] });
        _recaps.SetOnAsync(profile, true, Arg.Any<CancellationToken>()).Returns(true);
        var client = factory.SharedServer(stubs => stubs.Replace(_recaps)).CreateClient();
        using var anonymous = await client.PostAsync($"/api/books/{book}/recap", null, TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), profile, isAdmin: false));

        using var started = await client.PostAsync($"/api/books/{book}/recap", null, TestContext.Current.CancellationToken);
        using var listed = await client.PostAsync($"/api/books/{book}/characters", null, TestContext.Current.CancellationToken);
        using var nobody = await client.GetAsync($"/api/books/{Guid.NewGuid()}/characters", TestContext.Current.CancellationToken);
        using var other = await client.GetAsync($"/api/books/{Guid.NewGuid()}/recap", TestContext.Current.CancellationToken);
        using var turnedOn = await client.PutAsJsonAsync("/api/books/recaps", new { isOn = true }, TestContext.Current.CancellationToken);

        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await started.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("\"state\":\"Making\"");
        (await listed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("\"name\":\"Mara\"");
        nobody.StatusCode.Should().Be(HttpStatusCode.NotFound);
        other.StatusCode.Should().Be(HttpStatusCode.NotFound);
        turnedOn.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
