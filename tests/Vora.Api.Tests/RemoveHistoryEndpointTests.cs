using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;

namespace Vora.Api.Tests;

public class RemoveHistoryEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;
    private readonly IStreamManager _streams = Substitute.For<IStreamManager>();
    private readonly IMusicManager _music = Substitute.For<IMusicManager>();
    private readonly IUserManager _users = Substitute.For<IUserManager>();
    private readonly Guid _account = Guid.NewGuid();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _entry = Guid.NewGuid();

    public RemoveHistoryEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        _streams.RemoveHistoryAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<HistoryOwner?>())
            .Returns(new RemovedHistoryVM { Removed = 1 });
        _music.RemovePlaysAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(1);
        _users.GetUserPlayHistoryAsync(default, default, default, default, default!, default!).ReturnsForAnyArgs((new List<UserProfileHistoryDto>(), 0));
    }

    // The same stand-ins for every test: the shared server registers only those of the test that starts it.
    private HttpClient CreateClient() => _factory.SharedServer(stubs => stubs.Replace(_streams).Replace(_music).Replace(_users)).CreateClient();

    private async Task<HttpResponseMessage> PostAsync(string path, bool isAdmin, params Guid[] ids)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestHelpers.IssueProfileToken(_account, _profile, isAdmin: isAdmin));
        return await client.PostAsJsonAsync(path, new { ids }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("/api/streaming/admin/history/remove")]
    [InlineData("/api/admin/music/history/remove")]
    public async Task Only_an_admin_can_use_the_servers_history(string path)
    {
        using var viewer = await PostAsync(path, isAdmin: false, _entry);
        using var admin = await PostAsync(path, isAdmin: true, _entry);

        viewer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        admin.StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.Content.ReadFromJsonAsync<RemovedHistoryVM>(TestContext.Current.CancellationToken))!.Removed.Should().Be(1);
    }

    [Fact]
    public async Task A_viewer_only_ever_removes_the_plays_of_the_profile_that_is_signed_in()
    {
        using var response = await PostAsync($"/api/users/{_account}/play-history/remove", isAdmin: false, _entry);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _streams.Received(1).RemoveHistoryAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == _entry), new HistoryOwner(_account, _profile));
    }

    [Fact]
    public async Task A_viewer_cannot_remove_from_another_account()
    {
        using var response = await PostAsync($"/api/users/{Guid.NewGuid()}/play-history/remove", isAdmin: false, _entry);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _streams.DidNotReceiveWithAnyArgs().RemoveHistoryAsync(default!, default);
    }

    public static TheoryData<string, bool> Limits => new()
    {
        { "none", true },
        { "ratings", false },
        { "unrated", false },
        { "libraries", true },
        { "admin", true },
    };

    // A rating limit is what marks a child's profile.
    [Theory]
    [MemberData(nameof(Limits))]
    public async Task A_childs_profile_cannot_remove_plays_and_is_told_so(string limit, bool allowed)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(
            _account,
            _profile,
            isAdmin: limit == "admin",
            hasAllLibraryAccess: limit != "libraries",
            hasAllRatings: limit != "ratings",
            extraClaims: limit == "unrated" ? [new Claim("blockUnrated", "True")] : null));

        var page = await client.GetFromJsonAsync<PlayHistoryPageVM>($"/api/users/{_account}/play-history?page=1&pageSize=25", TestContext.Current.CancellationToken);
        using var removal = await client.PostAsJsonAsync($"/api/users/{_account}/play-history/remove", new { ids = new[] { _entry } }, TestContext.Current.CancellationToken);

        page!.CanRemove.Should().Be(allowed);
        removal.StatusCode.Should().Be(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        await _streams.ReceivedWithAnyArgs(allowed ? 1 : 0).RemoveHistoryAsync(default!, default);
    }

    [Fact]
    public async Task An_admin_removes_from_any_profile_of_the_account()
    {
        using var response = await PostAsync($"/api/users/{_account}/play-history/remove", isAdmin: true, _entry);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _streams.Received(1).RemoveHistoryAsync(Arg.Any<IReadOnlyCollection<Guid>>(), new HistoryOwner(_account, null));
    }

    [Theory]
    [InlineData("/api/streaming/admin/history/remove")]
    [InlineData("/api/admin/music/history/remove")]
    public async Task An_empty_list_is_refused(string path)
    {
        using var response = await PostAsync(path, isAdmin: true);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
