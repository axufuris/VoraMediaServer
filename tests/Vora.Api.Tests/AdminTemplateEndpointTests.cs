using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Api.Tests.Infra;
using Vora.Application.Backups;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class AdminTemplateEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly WebApplicationFactory<Program> _server;

    public AdminTemplateEndpointTests(VoraApiTestFactory factory)
    {
        var folder = Path.Combine(factory.Folder, Guid.NewGuid().ToString("N"));
        _server = factory.WithWebHostBuilder(builder => builder.UseSetting("StoragePaths:Templates", folder));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Client(Guid accountId, Guid profileId, bool isAdmin)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId, isAdmin: isAdmin));
        return client;
    }

    private HttpClient Admin() => Client(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true);

    private async Task<(HttpClient Client, Guid ProfileId)> ViewerAsync()
    {
        var account = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Viewer" };
        var profile = new UserProfile { Name = "Viewer", User = account, UserId = account.Id };
        using var scope = _server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync(Ct);
        return (Client(account.Id, profile.Id, isAdmin: false), profile.Id);
    }

    private static object NewTemplate(string name) => new { manifest = new { name, tokens = new { colors = new { accent500 = "#3366ff" } } } };

    private static MultipartFormDataContent File(byte[] content, string name) => new() { { new ByteArrayContent(content), "file", name } };

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    [Fact]
    public async Task Only_admins_reach_the_editor()
    {
        using var viewer = Client(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false);

        (await viewer.GetAsync("/api/admin/templates", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsJsonAsync("/api/admin/templates", NewTemplate("Mine"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync("/api/admin/templates/mine/export", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsync("/api/admin/templates/import", File([1], "a.zip"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_new_template_reaches_a_profile_only_once_it_is_shared_with_it()
    {
        using var admin = Admin();
        var (viewer, profileId) = await ViewerAsync();
        await ReadAsync(await admin.PostAsJsonAsync("/api/admin/templates", NewTemplate("Beach"), Ct));

        (await viewer.GetStringAsync("/api/templates", Ct)).Should().NotContain("beach");
        (await viewer.GetAsync("/api/templates/beach/manifest", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await viewer.PutAsJsonAsync("/api/templates/active", new { templateId = "beach" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await ReadAsync(await admin.PutAsJsonAsync("/api/admin/templates/beach/sharing", new { everyone = false, profileIds = new[] { profileId } }, Ct));

        (await viewer.GetStringAsync("/api/templates", Ct)).Should().Contain("beach");
        (await ReadAsync(await viewer.GetAsync("/api/templates/beach/manifest", Ct)))["name"]!.GetValue<string>().Should().Be("Beach");
    }

    [Fact]
    public async Task A_template_with_a_picture_can_be_exported_imported_and_backed_up()
    {
        using var admin = Admin();
        using var picture = new MemoryStream();
        using (var image = new Image<Rgba32>(30, 20, new Rgba32(9, 9, 9))) await image.SaveAsPngAsync(picture, Ct);
        var created = await ReadAsync(await admin.PostAsJsonAsync("/api/admin/templates", NewTemplate("Beach"), Ct));

        var name = (await ReadAsync(await admin.PostAsync("/api/admin/templates/beach/pictures", File(picture.ToArray(), "sand.png"), Ct)))["name"]!.GetValue<string>();
        (await _server.CreateClient().GetAsync($"/api/templates/beach/assets/{name}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var opened = created["template"]!["revision"]!.GetValue<string>();
        var manifest = created["manifest"]!;
        manifest["backgrounds"] = new JsonObject { ["canvas"] = new JsonObject { ["image"] = name } };
        await ReadAsync(await admin.PutAsJsonAsync("/api/admin/templates/beach", new { manifest, revision = opened }, Ct));

        var zip = await admin.GetByteArrayAsync("/api/admin/templates/beach/export", Ct);
        var imported = await ReadAsync(await admin.PostAsync("/api/admin/templates/import", File(zip, "beach.zip"), Ct));
        imported["template"]!["id"]!.GetValue<string>().Should().Be("beach-2");

        using var scope = _server.Services.CreateScope();
        var section = scope.ServiceProvider.GetServices<IBackupSection>().Single(s => s.Key == "templates.client-templates");
        using var backup = new MemoryStream();
        using (var writer = new ZipBackupWriter(backup)) await section.WriteAsync(writer, Ct);

        (await admin.DeleteAsync("/api/admin/templates/beach", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        backup.Position = 0;
        using (var reader = new ZipBackupReader(backup)) await section.ReadAsync(reader, Ct);

        var restored = await ReadAsync(await admin.GetAsync("/api/admin/templates/beach", Ct));
        restored["sharing"]!["everyone"]!.GetValue<bool>().Should().BeFalse();
        (await admin.GetAsync($"/api/templates/beach/assets/{name}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_wrong_setting_and_an_edit_of_an_old_copy_say_why()
    {
        using var admin = Admin();
        var created = await ReadAsync(await admin.PostAsJsonAsync("/api/admin/templates", NewTemplate("Beach"), Ct));
        var revision = created["template"]!["revision"]!.GetValue<string>();
        var manifest = created["manifest"]!;

        var check = await ReadAsync(await admin.PostAsJsonAsync("/api/admin/templates/check",
            JsonNode.Parse("""{"name":"x","version":"1","tokens":{"colors":{"textPrimary":"#111111","bgCanvas":"#000000"}}}"""), Ct));
        check["problem"].Should().BeNull();
        check["warnings"]!.AsArray().Should().NotBeEmpty();

        manifest["tokens"]!["colors"]!["accent500"] = "tomato";
        var refused = await admin.PutAsJsonAsync("/api/admin/templates/beach", new { manifest, revision }, Ct);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(Ct)).Should().Contain("accent500");

        manifest["tokens"]!["colors"]!["accent500"] = "#ffffff";
        await ReadAsync(await admin.PutAsJsonAsync("/api/admin/templates/beach", new { manifest, revision }, Ct));
        (await admin.PutAsJsonAsync("/api/admin/templates/beach", new { manifest, revision }, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_holiday_template_reaches_every_profile_once_an_admin_adds_it()
    {
        using var admin = Admin();
        var (viewer, _) = await ViewerAsync();
        (await viewer.GetAsync("/api/templates/halloween/manifest", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var holidays = await ReadAsync(await admin.GetAsync("/api/admin/templates/holidays", Ct));
        holidays.AsArray().Should().HaveCount(8);
        (await viewer.PostAsync("/api/admin/templates/holidays/halloween", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await ReadAsync(await admin.PostAsync("/api/admin/templates/holidays/halloween", null, Ct));

        var manifest = await ReadAsync(await viewer.GetAsync("/api/templates/halloween/manifest", Ct));
        var picture = manifest["backgrounds"]!["canvas"]!["image"]!.GetValue<string>();
        picture.Should().MatchRegex("^v-[0-9a-f]{12}/");
        var sent = await viewer.GetAsync($"/api/templates/halloween/assets/{picture}", Ct);
        sent.StatusCode.Should().Be(HttpStatusCode.OK);
        sent.Headers.CacheControl!.MaxAge.Should().Be(TimeSpan.FromDays(365));
        var plain = await viewer.GetAsync($"/api/templates/halloween/assets/{picture[(picture.IndexOf('/') + 1)..]}", Ct);
        plain.Headers.CacheControl!.NoCache.Should().BeTrue();
        (await admin.PostAsync("/api/admin/templates/holidays/arbor-day", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
