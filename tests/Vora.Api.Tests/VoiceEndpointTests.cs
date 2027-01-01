using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.ModelFiles;
using Vora.Application.Voices;

namespace Vora.Api.Tests;

public class VoiceEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IVoiceManager _voices = Substitute.For<IVoiceManager>();
    private readonly IVoiceChoiceManager _choices = Substitute.For<IVoiceChoiceManager>();
    private readonly IModelPacks _packs = Substitute.For<IModelPacks>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(bool canReadAlong = true, bool isAdmin = false)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_voices).Replace(_choices).Replace(_packs)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin, extraClaims: canReadAlong ? [] : [new("canUseReadAlong", "False")]));
        return client;
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Forbidden)]
    public async Task Speaking_follows_the_read_along_permission(bool isAllowed, HttpStatusCode expected)
    {
        _choices.InUseAsync(Arg.Any<Guid?>()).Returns(VoiceChoices.BuiltIn);
        _voices.List(isAllowed, VoiceChoices.BuiltIn).Returns(new VoicesVM(isAllowed, "heart", [], VoiceChoices.BuiltIn));
        _voices.SpeakAsync("Hello", "heart", 1, Arg.Any<CancellationToken>()).Returns(new SpeechAnswer(new SpokenTextVM("/clip", 1, [], DateTime.UtcNow), null));
        using var client = CreateClient(isAllowed);

        (await client.GetFromJsonAsync<VoicesVM>("/api/voices", Token))?.AreReady.Should().Be(isAllowed);
        using var spoken = await client.PostAsJsonAsync("/api/voices/speech", new { text = "Hello", voice = "heart" }, Token);

        spoken.StatusCode.Should().Be(expected);
        if (!isAllowed) await _voices.DidNotReceiveWithAnyArgs().SpeakAsync(null, null, 1, Token);
    }

    [Fact]
    public async Task A_profile_picks_its_own_voices_and_only_an_admin_picks_for_others()
    {
        var picked = new VoiceChoices(null, "emma", null);
        _choices.SaveForProfileAsync(Arg.Any<Guid>(), picked).Returns(new VoiceChoicesVM(picked, VoiceChoices.BuiltIn));
        _choices.SaveDefaultsAsync(picked).Returns(new VoiceChoicesVM(picked, VoiceChoices.BuiltIn));
        using var viewer = CreateClient();
        using var admin = CreateClient(isAdmin: true);
        var other = $"/api/voices/profiles/{Guid.NewGuid()}";

        (await viewer.PutAsJsonAsync("/api/voices/mine", picked, Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.PutAsJsonAsync("/api/voices/defaults", picked, Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PutAsJsonAsync(other, picked, Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync(other, Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync("/api/voices/defaults", picked, Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PutAsJsonAsync(other, picked, Token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_an_admin_downloads_and_removes_the_files()
    {
        _packs.Download("voices").Returns(true);
        _packs.Remove("voices").Returns(ModelPackRemoval.Downloading);
        _packs.Remove("other").Returns(ModelPackRemoval.NotFound);
        using var viewer = CreateClient();
        using var admin = CreateClient(isAdmin: true);

        (await viewer.PostAsync("/api/read-along/packs/voices/download", null, Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync("/api/read-along/packs/voices", Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PostAsync("/api/read-along/packs/voices/download", null, Token)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await admin.PostAsync("/api/read-along/packs/other/download", null, Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync("/api/read-along/packs/voices", Token)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.DeleteAsync("/api/read-along/packs/other", Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
