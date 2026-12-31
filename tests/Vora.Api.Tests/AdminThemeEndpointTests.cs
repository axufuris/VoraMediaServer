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

namespace Vora.Api.Tests;

public sealed class AdminThemeEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly WebApplicationFactory<Program> _server;

    public AdminThemeEndpointTests(VoraApiTestFactory factory)
    {
        var folder = Path.Combine(factory.Folder, Guid.NewGuid().ToString("N"));
        _server = factory.WithWebHostBuilder(builder => builder.UseSetting("StoragePaths:Themes", folder));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Client(bool isAdmin)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin));
        return client;
    }

    private static object NewTheme(string name) => new { manifest = new { name, tokens = new { colors = new { accent500 = "#3366ff" } } } };

    private static MultipartFormDataContent File(byte[] content, string name) => new() { { new ByteArrayContent(content), "file", name } };

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    [Fact]
    public async Task Only_admins_reach_the_editor()
    {
        using var viewer = Client(isAdmin: false);

        (await viewer.GetAsync("/api/admin/themes", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync("/api/admin/themes/mine", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsJsonAsync("/api/admin/themes", NewTheme("Mine"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PutAsJsonAsync("/api/admin/themes/active", new { themeId = "vora-light" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync("/api/admin/themes/mine/export", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsync("/api/admin/themes/import", File([1], "a.zip"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync("/api/admin/themes/mine", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_custom_theme_becomes_the_admin_theme_and_survives_a_backup()
    {
        using var admin = Client(isAdmin: true);
        using var image = new Image<Rgba32>(8, 8, new Rgba32(1, 2, 3));
        using var png = new MemoryStream();
        await image.SaveAsPngAsync(png, Ct);

        await ReadAsync(await admin.PostAsJsonAsync("/api/admin/themes", NewTheme("Harbor"), Ct));
        var picture = (await ReadAsync(await admin.PostAsync("/api/admin/themes/harbor/pictures", File(png.ToArray(), "a.png"), Ct)))["name"]!.GetValue<string>();
        await ReadAsync(await admin.PutAsJsonAsync("/api/admin/themes/harbor", new
        {
            manifest = new { name = "Harbor", tokens = new { colors = new { accent500 = "#3366ff" } }, backgrounds = new { canvas = new { image = picture } } },
        }, Ct));
        (await admin.PutAsJsonAsync("/api/admin/themes/active", new { themeId = "harbor" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var active = await ReadAsync(await admin.GetAsync("/api/admin/themes/active", Ct));
        active["themeId"]!.GetValue<string>().Should().Be("harbor");
        active["revision"]!.GetValue<string>().Should().NotBeEmpty();
        var shown = (await ReadAsync(await admin.GetAsync("/api/admin/themes/harbor/manifest", Ct)))["backgrounds"]!["canvas"]!["image"]!.GetValue<string>();
        using var anyone = _server.CreateClient();
        var asset = await anyone.GetAsync($"/api/admin/themes/harbor/assets/{shown}", Ct);
        asset.StatusCode.Should().Be(HttpStatusCode.OK);
        asset.Headers.CacheControl!.ToString().Should().Contain("immutable");

        using var scope = _server.Services.CreateScope();
        var section = scope.ServiceProvider.GetServices<IBackupSection>().Single(s => s.Key == "templates.admin-themes");
        using var backup = new MemoryStream();
        using (var writer = new ZipBackupWriter(backup)) await section.WriteAsync(writer, Ct);

        (await admin.DeleteAsync("/api/admin/themes/harbor", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadAsync(await admin.GetAsync("/api/admin/themes/active", Ct)))["themeId"]!.GetValue<string>().Should().Be("vora-dark");

        backup.Position = 0;
        using (var reader = new ZipBackupReader(backup)) await section.ReadAsync(reader, Ct);
        (await ReadAsync(await admin.GetAsync("/api/admin/themes/harbor", Ct)))["theme"]!["name"]!.GetValue<string>().Should().Be("Harbor");
        (await anyone.GetAsync($"/api/admin/themes/harbor/assets/{picture}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
