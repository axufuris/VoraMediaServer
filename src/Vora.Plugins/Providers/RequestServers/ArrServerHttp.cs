using System.Net;
using System.Text.Json;

namespace Vora.Plugins.Providers.RequestServers;

internal static class ArrServerHttp
{
    public static HttpClient CreateClient(IHttpClientFactory clients, string host, int port, bool useSsl, string urlBase, string apiKey)
    {
        var path = urlBase.Trim('/');
        var client = clients.CreateClient(RequestServerRedirectHandler.FollowingClientName);
        client.BaseAddress = new Uri($"{(useSsl ? "https" : "http")}://{host}:{port}/{(path.Length == 0 ? string.Empty : $"{path}/")}");
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    public static async Task<List<JsonElement>> GetListAsync(HttpClient client, string serverName, string path, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(path, cancellationToken);
        if (RequestServerRedirect.Of(response) is { } redirect) throw new InvalidOperationException(redirect.Explain(serverName));
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new InvalidOperationException($"{serverName} refused the API key.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"{serverName} answered with error {(int)response.StatusCode}.");
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind == JsonValueKind.Array) return document.RootElement.Clone().EnumerateArray().ToList();
        }
        catch (JsonException)
        {
        }
        throw new InvalidOperationException($"The answer didn't come from {serverName}. Check the address and URL base.");
    }
}
