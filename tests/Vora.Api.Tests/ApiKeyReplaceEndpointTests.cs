using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Integrations;

namespace Vora.Api.Tests;

public class ApiKeyReplaceEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IApiKeyManager _keys = Substitute.For<IApiKeyManager>();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IApiKeyManager>();
        services.AddSingleton(_keys);
    }));

    private static HttpClient AdminClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));
        return client;
    }

    [Fact]
    public async Task Replace_takes_no_body_or_a_new_expiry()
    {
        var id = Guid.NewGuid();
        var expiry = new DateTime(2027, 2, 1, 23, 59, 59, DateTimeKind.Utc);
        _keys.ReplaceSecretAsync(id, Arg.Any<ReplaceApiKeyRequest?>())
            .Returns(IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = new ApiKeyVM { Id = id }, Secret = ApiKeyFormat.NewKey() }));
        using var host = Host();
        using var client = AdminClient(host);

        using var bare = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", null, TestContext.Current.CancellationToken);
        using var empty = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new StringContent("", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        using var dated = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new StringContent("{\"expiresAt\":\"2027-02-01T23:59:59Z\"}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        bare.StatusCode.Should().Be(HttpStatusCode.OK);
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
        dated.StatusCode.Should().Be(HttpStatusCode.OK);
        Received.InOrder(() =>
        {
            _keys.ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r == null));
            _keys.ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r == null));
            _keys.ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r != null && r.ExpiresAt == expiry));
        });
    }

    [Fact]
    public async Task A_refused_replace_is_answered_400_with_why()
    {
        var id = Guid.NewGuid();
        _keys.ReplaceSecretAsync(id, Arg.Any<ReplaceApiKeyRequest?>()).Returns(IntegrationResult<CreatedApiKeyVM>.Invalid(ApiKeyManager.ExpiredReplaceError));
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("has expired");
    }

    [Theory]
    [InlineData("2027-02-01", "text/plain")]
    [InlineData("{\"expiresAt\":", "application/json")]
    public async Task A_body_that_is_not_json_is_refused_and_replaces_nothing(string body, string contentType)
    {
        var id = Guid.NewGuid();
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new StringContent(body, System.Text.Encoding.UTF8, contentType), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await _keys.DidNotReceiveWithAnyArgs().ReplaceSecretAsync(default, default);
    }

    [Theory]
    [InlineData("2027-02-01", "text/plain")]
    [InlineData("2027-02-01", null)]
    public async Task A_chunked_body_that_is_not_json_is_refused_and_replaces_nothing(string body, string? contentType)
    {
        var id = Guid.NewGuid();
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new ChunkedContent(body, contentType), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await _keys.DidNotReceiveWithAnyArgs().ReplaceSecretAsync(default, default);
    }

    [Fact]
    public async Task A_chunked_json_body_is_read()
    {
        var id = Guid.NewGuid();
        var expiry = new DateTime(2027, 2, 1, 23, 59, 59, DateTimeKind.Utc);
        _keys.ReplaceSecretAsync(id, Arg.Any<ReplaceApiKeyRequest?>())
            .Returns(IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = new ApiKeyVM { Id = id }, Secret = ApiKeyFormat.NewKey() }));
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new ChunkedContent("{\"expiresAt\":\"2027-02-01T23:59:59Z\"}", "application/json"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _keys.Received(1).ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r != null && r.ExpiresAt == expiry));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task A_chunked_body_of_no_bytes_reads_as_no_body(string? contentType)
    {
        var id = Guid.NewGuid();
        _keys.ReplaceSecretAsync(id, Arg.Any<ReplaceApiKeyRequest?>())
            .Returns(IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = new ApiKeyVM { Id = id }, Secret = ApiKeyFormat.NewKey() }));
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new ChunkedContent("", contentType), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _keys.Received(1).ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r == null));
    }

    [Fact]
    public async Task A_type_named_with_an_empty_body_still_reads_as_no_body()
    {
        var id = Guid.NewGuid();
        _keys.ReplaceSecretAsync(id, Arg.Any<ReplaceApiKeyRequest?>())
            .Returns(IntegrationResult<CreatedApiKeyVM>.Ok(new CreatedApiKeyVM { Key = new ApiKeyVM { Id = id }, Secret = ApiKeyFormat.NewKey() }));
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync($"/api/integrations/api-keys/{id}/replace", new StringContent("", System.Text.Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _keys.Received(1).ReplaceSecretAsync(id, Arg.Is<ReplaceApiKeyRequest?>(r => r == null));
    }
}
