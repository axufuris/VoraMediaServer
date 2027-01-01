using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Settings;
using Vora.Application.Updates;
using Vora.Application.Updates.ViewModels;

namespace Vora.Api.Tests;

public sealed class ServerUpdateEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-update-endpoint-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private WebApplicationFactory<Program> Updatable() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<ServerInstall>();
        services.AddSingleton(new ServerInstall(true, true, _folder, ServerInstall.DefaultLatestRelease, ServerInstall.DefaultSource, string.Empty));
    }));

    private static HttpClient Client(WebApplicationFactory<Program> host, bool isAdmin = true)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin));
        return client;
    }

    private static AutomaticUpdateSettingsRequest Window(bool enabled, string start, string end) =>
        new() { Enabled = enabled, WindowStart = start, WindowEnd = end };

    [Fact]
    public async Task A_server_that_cannot_update_itself_has_no_automatic_updates_either()
    {
        using var client = Client(factory);

        using var put = await client.PutAsJsonAsync("/api/system/update/automatic", Window(true, "03:00", "05:00"), Json, TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_an_admin_turns_automatic_updates_on()
    {
        using var host = Updatable();
        using var client = Client(host, isAdmin: false);

        using var put = await client.PutAsJsonAsync("/api/system/update/automatic", Window(true, "03:00", "05:00"), Json, TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Automatic_updates_start_off_with_a_three_to_five_window_and_are_saved_in_the_server_settings()
    {
        using var host = Updatable();
        using var client = Client(host);
        var cancellationToken = TestContext.Current.CancellationToken;
        using (var scope = host.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();
            var row = await repository.GetSettingsForUpdateAsync();
            row.AutomaticUpdatesEnabled = false;
            row.AutomaticUpdateWindowStart = TimeSpan.FromHours(3);
            row.AutomaticUpdateWindowEnd = TimeSpan.FromHours(5);
            row.ScheduleTimeZone = "America/Chicago";
            await repository.SaveChangesAsync();
        }

        var before = await client.GetFromJsonAsync<ServerUpdateStatusVM>("/api/system/update", Json, cancellationToken)
            ?? throw new InvalidOperationException("No status.");
        before.Automatic.Should().BeEquivalentTo(new AutomaticUpdateVM { Enabled = false, WindowStart = "03:00", WindowEnd = "05:00", TimeZone = "America/Chicago" });

        using var put = await client.PutAsJsonAsync("/api/system/update/automatic", Window(true, "23:30", "01:00"), Json, cancellationToken);
        put.StatusCode.Should().Be(HttpStatusCode.OK);
        (await put.Content.ReadFromJsonAsync<ServerUpdateStatusVM>(Json, cancellationToken))?.Automatic.Enabled.Should().BeTrue();

        var after = await client.GetFromJsonAsync<ServerUpdateStatusVM>("/api/system/update", Json, cancellationToken)
            ?? throw new InvalidOperationException("No status.");
        after.Automatic.Should().BeEquivalentTo(new AutomaticUpdateVM { Enabled = true, WindowStart = "23:30", WindowEnd = "01:00", TimeZone = "America/Chicago" });
        using var verify = host.Services.CreateScope();
        var saved = await verify.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        (saved.AutomaticUpdatesEnabled, saved.AutomaticUpdateWindowStart, saved.AutomaticUpdateWindowEnd)
            .Should().Be((true, new TimeSpan(23, 30, 0), TimeSpan.FromHours(1)));
    }

    [Theory]
    [InlineData("04:00", "04:00")]
    [InlineData("4am", "05:00")]
    [InlineData("03:00", "24:00")]
    public async Task A_window_that_is_empty_or_not_a_time_is_refused(string start, string end)
    {
        using var host = Updatable();
        using var client = Client(host);

        using var put = await client.PutAsJsonAsync("/api/system/update/automatic", Window(true, start, end), Json, TestContext.Current.CancellationToken);

        put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
