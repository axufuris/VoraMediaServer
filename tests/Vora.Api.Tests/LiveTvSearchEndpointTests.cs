using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Iptv.ViewModels;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;

namespace Vora.Api.Tests;

public sealed class LiveTvSearchEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;
    private readonly ILiveTvSearch _liveTvSearch = Substitute.For<ILiveTvSearch>();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();

    public LiveTvSearchEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient Client(bool signedIn = true)
    {
        var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILiveTvSearch>();
            services.AddSingleton(_liveTvSearch);
        }));
        var client = factory.CreateClient();
        if (signedIn)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", JwtTestHelpers.IssueProfileToken(_accountId, _profileId));
            client.DefaultRequestHeaders.Add("X-Vora-Device-Id", "living-room");
        }
        return client;
    }

    [Fact]
    public async Task An_anonymous_request_is_rejected()
    {
        var response = await Client(signedIn: false).GetAsync("/api/search/live-tv?q=arsenal", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=%20ab%20")]
    public async Task A_query_under_three_characters_is_refused(string query)
    {
        var response = await Client().GetAsync($"/api/search/live-tv{query}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await _liveTvSearch.DidNotReceive().SearchAsync(Arg.Any<string>(), Arg.Any<LiveTvSearchViewer>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_trimmed_query_is_searched_for_this_viewer_and_device_and_only_live_tv_comes_back()
    {
        var hit = new LiveTvSearchResultVM
        {
            Channel = new IptvChannelVM { Id = Guid.NewGuid(), Name = "Sports 1", ExternalChannelId = "sports.1" },
            Program = new IptvProgramDto { Id = "p1", ChannelId = "sports.1", Title = "Live Premier League", Description = "Arsenal v Chelsea" },
            Match = LiveTvSearchMatch.Program,
        };
        _liveTvSearch.SearchAsync("arsenal", Arg.Any<LiveTvSearchViewer>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([hit]);

        using var results = JsonDocument.Parse(await Client().GetStringAsync("/api/search/live-tv?q=%20arsenal%20", TestContext.Current.CancellationToken));

        results.RootElement.GetArrayLength().Should().Be(1);
        var only = results.RootElement[0];
        only.GetProperty("program").GetProperty("title").GetString().Should().Be("Live Premier League");
        only.GetProperty("match").GetString().Should().Be("Program");
        await _liveTvSearch.Received(1).SearchAsync(
            "arsenal",
            Arg.Is<LiveTvSearchViewer>(v => v.AccountId == _accountId && v.ProfileId == _profileId && v.DeviceId == "living-room" && !v.IsAdmin),
            LiveTvSearch.GuideResultLimit,
            Arg.Any<CancellationToken>());
    }
}
