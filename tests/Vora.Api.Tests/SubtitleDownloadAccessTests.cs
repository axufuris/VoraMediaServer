using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings.ViewModels;
using Vora.Application.Subtitles;
using Vora.Application.Subtitles.ViewModels;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class SubtitleDownloadAccessTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;
    private readonly ISubtitleSearchManager _subtitles = Substitute.For<ISubtitleSearchManager>();
    private readonly Guid _mediaId = Guid.NewGuid();

    public SubtitleDownloadAccessTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        _subtitles.IsAvailableAsync(Arg.Any<CancellationToken>()).Returns(true);
        _subtitles.SearchAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<SubtitleSearchResultVM>());
        _subtitles.DownloadAndAttachAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DownloadedSubtitleVM { Id = Guid.NewGuid(), Language = "en" });
    }

    private WebApplicationFactory<Program> Host() => _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<ISubtitleSearchManager>();
        services.AddSingleton(_subtitles);
    }));

    private static HttpClient ClientFor(WebApplicationFactory<Program> host, bool isAdmin = false, bool? subtitles = null)
    {
        var extra = new List<Claim>();
        if (subtitles is { } s) extra.Add(new Claim("canSearchSubtitles", s.ToString()));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin, extraClaims: extra));
        return client;
    }

    private async Task<HttpStatusCode> SearchAsync(HttpClient client)
    {
        using var response = await client.GetAsync($"/api/media/{_mediaId}/subtitles/search?languages=en", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> DownloadAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync($"/api/media/{_mediaId}/subtitles/download", new DownloadSubtitleRequest { ProviderFileId = "123", Language = "en" }, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static async Task<FeatureFlagsVM> FlagsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<FeatureFlagsVM>("/api/server/features", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task An_account_without_subtitle_downloads_is_refused_search_and_download()
    {
        using var host = Host();
        using var client = ClientFor(host, subtitles: false);

        (await SearchAsync(client)).Should().Be(HttpStatusCode.Forbidden);
        (await DownloadAsync(client)).Should().Be(HttpStatusCode.Forbidden);
        await _subtitles.DidNotReceiveWithAnyArgs().SearchAsync(default, default!, TestContext.Current.CancellationToken);
        await _subtitles.DidNotReceiveWithAnyArgs().DownloadAndAttachAsync(default, default!, default, default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_account_with_the_switch_and_a_token_from_before_it_may_search_and_download()
    {
        using var host = Host();
        using var allowed = ClientFor(host, subtitles: true);
        using var older = ClientFor(host);

        (await SearchAsync(allowed)).Should().Be(HttpStatusCode.OK);
        (await DownloadAsync(allowed)).Should().Be(HttpStatusCode.OK);
        (await SearchAsync(older)).Should().Be(HttpStatusCode.OK);
        (await DownloadAsync(older)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_features_flag_is_off_only_for_an_account_that_lost_subtitle_downloads()
    {
        using var host = Host();

        (await FlagsAsync(ClientFor(host, subtitles: false))).SubtitleSearch.Should().BeFalse();
        (await FlagsAsync(ClientFor(host, subtitles: true))).SubtitleSearch.Should().BeTrue();
        (await FlagsAsync(ClientFor(host))).SubtitleSearch.Should().BeTrue();
        (await FlagsAsync(ClientFor(host, isAdmin: true, subtitles: false))).SubtitleSearch.Should().BeTrue();
    }

    [Fact]
    public async Task The_profile_token_carries_the_accounts_choice_and_an_admin_keeps_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var member = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Reviewer", CanSearchSubtitles = false };
        var memberProfile = new UserProfile { Name = "Reviewer", UserId = member.Id, IsAdmin = true };
        var admin = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Admin", IsAdmin = true, CanSearchSubtitles = false };
        var adminProfile = new UserProfile { Name = "Admin", UserId = admin.Id, IsAdmin = true };
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
            db.AddRange(member, memberProfile, admin, adminProfile);
            await db.SaveChangesAsync(ct);
        }

        (await ClaimAsync(member.Id, memberProfile.Id)).Should().Be("False");
        (await ClaimAsync(admin.Id, adminProfile.Id)).Should().Be("True");
    }

    private async Task<string> ClaimAsync(Guid accountId, Guid profileId)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueAccountToken(accountId));
        using var response = await client.PostAsJsonAsync($"/api/auth/exchange-profile-token?accountId={accountId}&profileId={profileId}", new { pin = (string?)null }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<Exchanged>(TestContext.Current.CancellationToken);
        return new JwtSecurityTokenHandler().ReadJwtToken(body!.Token).Claims.Single(c => c.Type == "canSearchSubtitles").Value;
    }

    private sealed record Exchanged(string Token);
}
