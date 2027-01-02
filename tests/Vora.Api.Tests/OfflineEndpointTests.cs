using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Downloads;
using Vora.Application.Downloads.Copies;
using Vora.Domain.Enums;

namespace Vora.Api.Tests;

public sealed class OfflineEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly IOfflineManager _manager = Substitute.For<IOfflineManager>();
    private readonly IOfflineProgressManager _progress = Substitute.For<IOfflineProgressManager>();
    private readonly IOfflineCopyManager _copies = Substitute.For<IOfflineCopyManager>();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly string _path = Path.GetTempFileName();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => File.Delete(_path);

    private HttpClient Client(params Claim[] claims)
    {
        var client = Visitor();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(_accountId, _profileId, extraClaims: claims));
        return client;
    }

    private HttpClient Visitor() => factory.SharedServer(stubs => stubs.Replace(_manager).Replace(_progress).Replace(_copies)).CreateClient();

    [Theory]
    [InlineData("check")]
    [InlineData("prepare")]
    [InlineData("progress")]
    public async Task Someone_who_is_not_signed_in_is_turned_away(string route)
    {
        var response = await Visitor().PostAsJsonAsync($"/api/downloads/{route}", new { }, Token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_account_without_the_permission_is_told_so_by_the_check_and_can_prepare_nothing()
    {
        _manager.CheckAsync(default!, default, default!, Token).ReturnsForAnyArgs(new OfflineCheckVM());

        var check = await Client().PostAsJsonAsync("/api/downloads/check", new { items = Array.Empty<object>() }, Token);
        var prepare = await Client().PostAsJsonAsync("/api/downloads/prepare", new { items = Array.Empty<object>() }, Token);

        check.StatusCode.Should().Be(HttpStatusCode.OK);
        await _manager.Received(1).CheckAsync(Arg.Is<OfflineViewer>(v => v.ProfileId == _profileId), false, Arg.Any<OfflineCheckRequest>(), Arg.Any<CancellationToken>());
        prepare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _manager.DidNotReceiveWithAnyArgs().PrepareAsync(default!, default!, Token);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("prepare")]
    [InlineData("progress")]
    public async Task An_account_signed_in_without_a_profile_is_told_to_choose_one_and_changes_nothing(string route)
    {
        _manager.CheckAsync(default!, default, default!, Token).ReturnsForAnyArgs(new OfflineCheckVM());
        _manager.PrepareAsync(default!, default!, Token).ReturnsForAnyArgs(new OfflinePreparedVM());
        _progress.SaveAsync(default!, default!, Token).ReturnsForAnyArgs(new OfflineProgressVM());
        var client = Visitor();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueAccountToken(_accountId, isAdmin: true));

        var response = await client.PostAsJsonAsync($"/api/downloads/{route}", new { items = Array.Empty<object>(), entries = Array.Empty<object>() }, Token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString().Should().Be("profile_required");
        _manager.ReceivedCalls().Should().BeEmpty();
        _progress.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Preparing_goes_by_the_accounts_best_quality()
    {
        _manager.PrepareAsync(default!, default!, Token).ReturnsForAnyArgs(new OfflinePreparedVM());

        var response = await Client(new Claim("canSaveOffline", "True"), new Claim("bestOfflineQuality", "P720"))
            .PostAsJsonAsync("/api/downloads/prepare", new { items = new[] { new { kind = "Media", id = Guid.NewGuid(), quality = "Original" } } }, Token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _manager.Received(1).PrepareAsync(
            Arg.Is<OfflineViewer>(v => v.ProfileId == _profileId && v.BestQuality == OfflineQuality.P720 && !v.IsAdmin),
            Arg.Is<OfflinePrepareRequest>(r => r.Items.Single().Kind == OfflineKind.Media), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("check", "items", OfflineManager.MostToCheck)]
    [InlineData("prepare", "items", OfflineManager.MostToPrepare)]
    [InlineData("progress", "entries", OfflineProgressManager.MostEntries)]
    public async Task Too_many_at_once_is_refused(string route, string list, int most)
    {
        var body = new Dictionary<string, object> { [list] = Enumerable.Range(0, most + 1).Select(_ => new { kind = "Media", id = Guid.NewGuid() }).ToList() };

        var response = await Client(new Claim("canSaveOffline", "True")).PostAsJsonAsync($"/api/downloads/{route}", body, Token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Progress_is_taken_from_an_account_that_may_no_longer_save_anything()
    {
        _progress.SaveAsync(default!, default!, Token).ReturnsForAnyArgs(new OfflineProgressVM());

        var response = await Client().PostAsJsonAsync("/api/downloads/progress",
            new { entries = new[] { new { key = Guid.NewGuid(), kind = "Media", id = Guid.NewGuid(), action = "Finished", secondsAgo = 60 } } }, Token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _progress.Received(1).SaveAsync(
            Arg.Is<OfflineReporter>(r => r.AccountId == _accountId && r.ProfileId == _profileId),
            Arg.Is<OfflineProgressRequest>(r => r.Entries.Single().Action == OfflineAction.Finished), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_file_is_sent_in_parts_without_a_sign_in_and_starts_over_when_it_has_changed()
    {
        await File.WriteAllTextAsync(_path, "0123456789", Token);
        _manager.OpenFileAsync("good", Arg.Any<CancellationToken>()).Returns(new OfflineFile(_path, "application/zip", "one"));
        var client = Visitor();

        var whole = await client.GetAsync("/api/downloads/file/good", Token);
        var rest = await client.SendAsync(Rest(whole.Headers.ETag!), Token);
        var changed = await client.SendAsync(Rest(new EntityTagHeaderValue("\"other\"")), Token);

        (await whole.Content.ReadAsStringAsync(Token)).Should().Be("0123456789");
        rest.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        (await rest.Content.ReadAsStringAsync(Token)).Should().Be("456789");
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(4, null, true)]
    [InlineData(4, 9, true)]
    [InlineData(0, 4, false)]
    public async Task A_smaller_copy_is_collected_once_its_end_has_been_sent(int? from, int? to, bool isWhole)
    {
        await File.WriteAllTextAsync(_path, "0123456789", Token);
        var pick = new OfflineCopyPick(Guid.NewGuid(), Guid.NewGuid());
        _manager.OpenFileAsync("copy", Arg.Any<CancellationToken>()).Returns(new OfflineFile(_path, "video/mp4", null, pick));
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/downloads/file/copy");
        if (from != null) request.Headers.Range = new RangeHeaderValue(from, to);

        (await Visitor().SendAsync(request, Token)).IsSuccessStatusCode.Should().BeTrue();

        await _copies.Received(1).SentAsync(pick.CopyId, pick.RequestId, isWhole, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_address_that_is_wrong_or_too_old_answers_not_found()
    {
        _manager.OpenFileAsync(default!, Token).ReturnsForAnyArgs((OfflineFile?)null);

        (await Visitor().GetAsync("/api/downloads/file/old", Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static HttpRequestMessage Rest(EntityTagHeaderValue tag)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/downloads/file/good");
        request.Headers.Range = new RangeHeaderValue(4, null);
        request.Headers.IfRange = new RangeConditionHeaderValue(tag);
        return request;
    }
}
