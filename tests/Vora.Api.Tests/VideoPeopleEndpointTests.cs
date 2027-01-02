using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Vora.Api.Tests.Infra;
using Vora.Application.Media;
using Vora.Application.VideoPeople;
using Vora.Application.VideoPeople.Requests;
using Vora.Application.VideoPeople.ViewModels;

namespace Vora.Api.Tests;

public sealed class VideoPeopleEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IVideoPeopleManager _people = Substitute.For<IVideoPeopleManager>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient Client(bool admin)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_people)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: admin));
        return client;
    }

    [Fact]
    public async Task Everyone_can_look_and_only_admins_can_change()
    {
        var id = Guid.NewGuid();
        _people.ListAsync(Arg.Any<MediaAccessFilter>(), null, false, Arg.Any<CancellationToken>()).Returns([new VideoPersonVM { Name = "Ada" }]);
        var viewer = Client(admin: false);

        (await viewer.GetAsync("/api/people", Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.GetAsync($"/api/people/{id}", Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        HttpResponseMessage[] refused =
        [
            await viewer.PostAsJsonAsync("/api/people", new { name = "Ben" }, Token),
            await viewer.PutAsJsonAsync($"/api/people/{id}", new { name = "Ben" }, Token),
            await viewer.DeleteAsync($"/api/people/{id}", Token),
            await viewer.PostAsJsonAsync($"/api/people/{id}/merge", new { duplicateId = id }, Token),
            await viewer.PutAsJsonAsync("/api/people/tags", new { }, Token),
            await viewer.PostAsync($"/api/people/{id}/photo", new MultipartFormDataContent(), Token),
            await viewer.PostAsJsonAsync($"/api/people/{id}/photo/frame", new { }, Token),
            await viewer.DeleteAsync($"/api/people/{id}/photo", Token),
            await viewer.GetAsync($"/api/people/frames/{id}", Token)
        ];
        refused.Select(r => r.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_name_in_use_is_a_conflict_and_a_new_one_is_created()
    {
        _people.CreateAsync(Arg.Is<CreateVideoPersonRequest>(r => r.Name == "Ada"), Arg.Any<CancellationToken>()).Returns(new VideoPersonResult(VideoPersonOutcome.NameTaken));
        _people.CreateAsync(Arg.Is<CreateVideoPersonRequest>(r => r.Name == "Ben"), Arg.Any<CancellationToken>()).Returns(new VideoPersonResult(VideoPersonOutcome.Saved, new VideoPersonVM { Name = "Ben" }));
        var admin = Client(admin: true);

        (await admin.PostAsJsonAsync("/api/people", new { name = "Ada" }, Token)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsJsonAsync("/api/people", new { name = "Ben" }, Token)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_part_of_an_uploaded_photo_to_keep_comes_with_it()
    {
        var id = Guid.NewGuid();
        _people.UploadPhotoAsync(id, Arg.Any<Vora.Application.FileSystem.UploadedFile>(), new PictureCrop(0.1, 0.2, 0.3, 0.4), Arg.Any<CancellationToken>()).Returns("/photo.jpg");
        using var form = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.jpg" } };

        var answer = await Client(admin: true).PostAsync($"/api/people/{id}/photo?x=0.1&y=0.2&width=0.3&height=0.4", form, Token);

        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        (await answer.Content.ReadAsStringAsync(Token)).Should().Contain("/photo.jpg");
    }
}
