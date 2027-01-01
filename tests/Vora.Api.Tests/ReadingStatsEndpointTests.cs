using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books.Stats;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class ReadingStatsEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IReadingStatsManager _stats = Substitute.For<IReadingStatsManager>();

    [Fact]
    public async Task The_signed_in_profile_gets_its_own_stats()
    {
        var profile = Guid.NewGuid();
        _stats.GetAsync(profile, 2026, "America/Chicago", Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ReadingStatsVM { Year = 2026, Books = 4 });
        var client = factory.SharedServer(stubs => stubs.Replace(_stats)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), profile, isAdmin: false));

        var answer = await client.GetFromJsonAsync<ReadingStatsVM>("/api/books/stats?year=2026&timeZone=America/Chicago", TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = null;
        using var anonymous = await client.GetAsync("/api/books/stats", TestContext.Current.CancellationToken);

        answer.Should().BeEquivalentTo(new { Year = 2026, Books = 4 });
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
