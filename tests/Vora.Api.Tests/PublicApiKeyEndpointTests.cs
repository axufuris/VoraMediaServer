using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class PublicApiKeyEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public PublicApiKeyEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private Task<string> SeedKeyAsync(params string[] scopes) => SeedKeyAsync(_factory, true, scopes);

    private static async Task<string> SeedKeyAsync(WebApplicationFactory<Program> host, bool enabled, params string[] scopes)
    {
        var secret = ApiKeyFormat.NewKey();
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var account = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@example.test", DisplayName = "Andy", IsAdmin = true };
        var profile = new UserProfile { Id = Guid.NewGuid(), Name = "Andy", UserId = account.Id, IsAdmin = true };
        db.Users.Add(account);
        db.Add(profile);
        db.ApiKeys.Add(new ApiKey
        {
            Name = "Home Assistant",
            Prefix = ApiKeyFormat.PrefixOf(secret),
            KeyHash = ApiKeyFormat.Hash(secret),
            Scopes = scopes.ToList(),
            ProfileId = profile.Id,
            IsEnabled = enabled
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return secret;
    }

    private HttpClient KeyClient(string key)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    private HttpClient JwtClient(bool isAdmin)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin));
        return client;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return json.RootElement.GetProperty("error").GetString() ?? string.Empty;
    }

    [Fact]
    public async Task No_key_is_answered_401_with_what_to_send()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/activity", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorAsync(response)).Should().Contain("X-Api-Key");
    }

    [Fact]
    public async Task An_unknown_key_is_answered_401()
    {
        using var client = KeyClient(ApiKeyFormat.NewKey());

        using var response = await client.GetAsync("/api/v1/activity", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorAsync(response)).Should().Be("That isn't an API key this server knows.");
    }

    [Fact]
    public async Task A_key_without_the_scope_is_answered_403_naming_where_to_give_it()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.LibraryRead));

        using var response = await client.GetAsync("/api/v1/activity", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorAsync(response)).Should().Contain("API Keys");
    }

    [Theory]
    [InlineData("/api/libraries")]
    [InlineData("/api/integrations/api-keys")]
    [InlineData("/api/users")]
    [InlineData("/api/settings/system")]
    public async Task A_key_is_never_read_outside_the_public_api(string path)
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.All.Select(s => s.Id).ToArray()));

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_signed_in_token_is_not_a_key_on_the_public_api()
    {
        using var client = JwtClient(isAdmin: true);

        using var response = await client.GetAsync("/api/v1/activity", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_api_description_lists_only_the_public_routes_and_needs_a_key_or_an_admin()
    {
        using var anonymous = _factory.CreateClient();
        using (var refused = await anonymous.GetAsync("/api/v1/openapi.json", TestContext.Current.CancellationToken))
        {
            refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var viewer = JwtClient(isAdmin: false);
        using (var forbidden = await viewer.GetAsync("/api/v1/openapi.json", TestContext.Current.CancellationToken))
        {
            forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using var admin = JwtClient(isAdmin: true);
        using var fromAdmin = await admin.GetAsync("/api/v1/openapi.json", TestContext.Current.CancellationToken);
        fromAdmin.StatusCode.Should().Be(HttpStatusCode.OK);

        using var keyed = KeyClient(await SeedKeyAsync(ApiScopes.LibraryRead));
        using var fromKey = await keyed.GetAsync("/api/v1/openapi.json", TestContext.Current.CancellationToken);
        fromKey.StatusCode.Should().Be(HttpStatusCode.OK);

        using var json = JsonDocument.Parse(await fromKey.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var paths = json.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain(["/api/v1/server", "/api/v1/activity", "/api/v1/requests"]);
        paths.Should().OnlyContain(p => p.StartsWith("/api/v1/", StringComparison.Ordinal));
        paths.Should().NotContain("/api/v1/openapi.json");
        json.RootElement.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("ApiKey", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Only_an_admin_manages_keys_and_webhooks()
    {
        using var viewer = JwtClient(isAdmin: false);

        using var keys = await viewer.GetAsync("/api/integrations/api-keys", TestContext.Current.CancellationToken);
        using var hooks = await viewer.GetAsync("/api/integrations/webhooks", TestContext.Current.CancellationToken);

        keys.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        hooks.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_paused_key_is_answered_401_saying_it_is_paused()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", await SeedKeyAsync(_factory, false, ApiScopes.LibraryRead));

        using var response = await client.GetAsync("/api/v1/server", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorAsync(response)).Should().Contain("paused");
    }

    [Fact]
    public async Task Unknown_keys_from_an_address_do_not_lock_out_a_real_key_from_it()
    {
        using var host = _factory.WithWebHostBuilder(_ => { });
        var real = await SeedKeyAsync(host, true, ApiScopes.LibraryRead);
        using var guesser = host.CreateClient();
        for (var i = 0; i < Vora.Api.Authentication.ApiKeyAttempts.PermitLimit; i++)
        {
            using var guessRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/server");
            guessRequest.Headers.Add("X-Api-Key", ApiKeyFormat.NewKey());
            using var guessed = await guesser.SendAsync(guessRequest, TestContext.Current.CancellationToken);
        }

        using var blockedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/server");
        blockedRequest.Headers.Add("X-Api-Key", ApiKeyFormat.NewKey());
        using var blocked = await guesser.SendAsync(blockedRequest, TestContext.Current.CancellationToken);
        using var realRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/server");
        realRequest.Headers.Add("X-Api-Key", real);
        using var accepted = await guesser.SendAsync(realRequest, TestContext.Current.CancellationToken);

        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Profiles_are_listed_for_a_key_that_may_read_activity()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.ActivityRead));

        using var response = await client.GetAsync("/api/v1/profiles", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        json.RootElement.EnumerateArray().Should().Contain(p => p.GetProperty("accountName").GetString() == "Andy");
        json.RootElement.EnumerateArray().Select(p => p.TryGetProperty("accountId", out var accountId) ? accountId.ToString() : null).Should().OnlyContain(accountId => accountId == null);
    }

    [Fact]
    public async Task Marking_watched_needs_its_own_scope_and_an_unknown_title_is_not_found()
    {
        var item = Guid.NewGuid();
        using var reader = KeyClient(await SeedKeyAsync(ApiScopes.LibraryRead));
        using var writer = KeyClient(await SeedKeyAsync(ApiScopes.WatchedWrite));

        using var refused = await reader.PostAsync($"/api/v1/items/{item}/watched", null, TestContext.Current.CancellationToken);
        using var missing = await writer.DeleteAsync($"/api/v1/items/{item}/watched", TestContext.Current.CancellationToken);
        using var noLibrary = await reader.GetAsync($"/api/v1/libraries/{item}/items", TestContext.Current.CancellationToken);
        using var noChildren = await reader.GetAsync($"/api/v1/items/{item}/children", TestContext.Current.CancellationToken);

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        noLibrary.StatusCode.Should().Be(HttpStatusCode.NotFound);
        noChildren.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_request_without_a_tmdb_id_is_answered_400_with_its_outcome()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.RequestsWrite));

        using var response = await client.PostAsync("/api/v1/requests", new StringContent("{\"tmdbId\":\"\",\"type\":\"movie\"}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        json.RootElement.GetProperty("outcome").GetString().Should().Be("Invalid");
    }

    [Fact]
    public async Task A_request_may_send_its_tmdb_id_as_a_number()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.RequestsWrite));

        using var response = await client.PostAsync("/api/v1/requests", new StringContent("{\"tmdbId\":438631,\"type\":\"Movie\"}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().NotBe(HttpStatusCode.BadRequest);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        json.RootElement.GetProperty("outcome").GetString().Should().NotBe("Invalid");
    }

    [Fact]
    public async Task A_body_that_cannot_be_read_is_answered_400_with_an_error()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.RequestsWrite));

        using var response = await client.PostAsync("/api/v1/requests", new StringContent("{\"tmdbId\":[438631]}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(response)).Should().Be(Vora.Api.Endpoints.PublicApiProblems.UnreadableRequest);
    }

    [Fact]
    public async Task A_type_is_read_by_any_of_its_names_and_an_unknown_one_is_answered_400()
    {
        using var client = KeyClient(await SeedKeyAsync(ApiScopes.LibraryRead));

        using var show = await client.GetAsync("/api/v1/items/recently-added?type=show", TestContext.Current.CancellationToken);
        using var tvShow = await client.GetAsync("/api/v1/items/recently-added?type=TvShow", TestContext.Current.CancellationToken);
        using var unknown = await client.GetAsync("/api/v1/items/recently-added?type=podcast", TestContext.Current.CancellationToken);

        show.StatusCode.Should().Be(HttpStatusCode.OK);
        tvShow.StatusCode.Should().Be(HttpStatusCode.OK);
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(unknown)).Should().StartWith("type is one of movie");
    }
}
