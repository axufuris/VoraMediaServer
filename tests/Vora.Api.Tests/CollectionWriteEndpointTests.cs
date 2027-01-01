using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Vora.Api.Tests.Infra;

namespace Vora.Api.Tests;

public class CollectionWriteEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public CollectionWriteEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient Client(bool isAdmin)
    {
        var client = _factory.CreateClient();
        var token = JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static readonly Guid CollectionId = Guid.NewGuid();
    private static readonly Guid MediaId = Guid.NewGuid();

    public static TheoryData<string, string, string?> WriteRoutes() => new()
    {
        { "POST", "/api/collections", "{\"title\":\"Space Adventures\"}" },
        { "PUT", $"/api/collections/{CollectionId}", "{\"title\":\"Space Adventures\"}" },
        { "DELETE", $"/api/collections/{CollectionId}", null },
        { "POST", $"/api/collections/{CollectionId}/items/{MediaId}", null },
        { "DELETE", $"/api/collections/{CollectionId}/items/{MediaId}", null },
        { "PUT", $"/api/collections/{CollectionId}/items/reorder", $"{{\"mediaItemIds\":[\"{MediaId}\"]}}" },
        { "PUT", $"/api/collections/{CollectionId}/items/{MediaId}/chronology", "{\"inUniverseYear\":1954,\"locked\":true}" },
        { "POST", $"/api/collections/{CollectionId}/sync-chronology", null },
        { "GET", $"/api/collections/holding/{MediaId}", null },
    };

    private static HttpRequestMessage Request(string method, string path, string? body) =>
        new(new HttpMethod(method), path)
        {
            Content = body == null ? null : new StringContent(body, Encoding.UTF8, "application/json"),
        };

    [Theory]
    [MemberData(nameof(WriteRoutes))]
    public async Task A_viewer_cannot_change_collections(string method, string path, string? body)
    {
        using var client = Client(isAdmin: false);
        using var request = Request(method, path, body);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(WriteRoutes))]
    public async Task An_admin_gets_past_the_permission_check(string method, string path, string? body)
    {
        using var client = Client(isAdmin: true);
        using var request = Request(method, path, body);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("POST", "Books")]
    [InlineData("POST", "Comics")]
    [InlineData("PUT", "Audiobooks")]
    public async Task A_collection_refuses_smart_rules_for_books_and_comics(string method, string mediaType)
    {
        using var client = Client(isAdmin: true);
        var path = method == "POST" ? "/api/collections" : $"/api/collections/{CollectionId}";
        using var request = Request(method, path, $"{{\"title\":\"To read\",\"smartMediaType\":\"{mediaType}\"}}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_viewer_still_reads_collections()
    {
        using var client = Client(isAdmin: false);

        using var response = await client.GetAsync("/api/collections", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
