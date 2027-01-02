using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.RequestServers;

internal sealed record RequestServerReply(HttpStatusCode Status, JsonElement Body);

internal static class RequestServerHttp
{
    public const string ClientName = "BookRequestServers";
    private const int LongestMessage = 300;

    public static Task<RequestAnswer<RequestServerReply>> SendAsync(IHttpClientFactory clients, string serverName, HttpMethod method, string address, string? apiKeyHeader, JsonNode? body, Func<HttpStatusCode, JsonElement, (RequestProblem Problem, string Message)?> judge, CancellationToken cancellationToken, bool readsText = false) =>
        SendWithHeadersAsync(clients, serverName, method, address, headers => { if (apiKeyHeader != null) headers.TryAddWithoutValidation("X-Api-Key", apiKeyHeader); }, body, judge, cancellationToken, readsText);

    public static async Task<RequestAnswer<RequestServerReply>> SendWithHeadersAsync(IHttpClientFactory clients, string serverName, HttpMethod method, string address, Action<HttpRequestHeaders> addKey, JsonNode? body, Func<HttpStatusCode, JsonElement, (RequestProblem Problem, string Message)?> judge, CancellationToken cancellationToken, bool readsText = false)
    {
        try
        {
            using var message = new HttpRequestMessage(method, address);
            addKey(message.Headers);
            if (body != null) message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var client = clients.CreateClient(ClientName);
            using var response = await client.SendAsync(message, cancellationToken);
            var json = Parse(await response.Content.ReadAsStringAsync(cancellationToken), readsText);
            if (RequestServerRedirect.Of(response) is { } redirect) return Failed(RequestProblem.UnexpectedAnswer, redirect.Explain(serverName));
            if ((int)response.StatusCode is >= 300 and < 400)
                return Failed(RequestProblem.UnexpectedAnswer, $"{serverName} sent Vora to another address. Check the port, SSL and URL base.");
            if (judge(response.StatusCode, json) is { } problem) return Failed(problem.Problem, problem.Message);
            if (!response.IsSuccessStatusCode) return Failed(ProblemFor(response.StatusCode), Explain(serverName, response.StatusCode, json));
            return json.ValueKind == JsonValueKind.Undefined
                ? Failed(RequestProblem.UnexpectedAnswer, $"The answer didn't come from {serverName}. Check the address and URL base.")
                : RequestAnswer<RequestServerReply>.Of(new RequestServerReply(response.StatusCode, json));
        }
        catch (Exception exception) when (exception is HttpRequestException or UriFormatException or InvalidOperationException)
        {
            return Failed(RequestProblem.Unreachable, $"Vora couldn't reach {serverName}. Check the host, port and SSL.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(RequestProblem.Unreachable, $"{serverName} took too long to answer.");
        }
    }

    public static string Shorten(string text) => text.Length <= LongestMessage ? text : $"{text[..LongestMessage]}…";

    private static RequestAnswer<RequestServerReply> Failed(RequestProblem problem, string message) => RequestAnswer<RequestServerReply>.Failed(problem, message);

    private static RequestProblem ProblemFor(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => RequestProblem.KeyRefused,
        HttpStatusCode.NotFound => RequestProblem.NotFound,
        HttpStatusCode.Conflict => RequestProblem.Ambiguous,
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => RequestProblem.Refused,
        HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => RequestProblem.Busy,
        _ => RequestProblem.UnexpectedAnswer,
    };

    private static string Explain(string serverName, HttpStatusCode status, JsonElement json)
    {
        if (ProblemFor(status) == RequestProblem.KeyRefused) return $"{serverName} refused the API key.";
        var reason = Reason(json);
        return reason == null ? $"{serverName} answered with error {(int)status}." : $"{serverName}: {Shorten(reason)}";
    }

    private static string? Reason(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.String => json.AsText(),
        JsonValueKind.Array => string.Join(" ", json.EnumerateArray().Select(item => item.Text("errorMessage")).OfType<string>()) is { Length: > 0 } reasons ? reasons : null,
        JsonValueKind.Object => json.Text("message") ?? json.Text("error"),
        _ => null,
    };

    private static JsonElement Parse(string text, bool readsText)
    {
        if (string.IsNullOrWhiteSpace(text)) return default;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return readsText && !text.TrimStart().StartsWith('<') ? JsonSerializer.SerializeToElement(text) : default;
        }
    }
}
