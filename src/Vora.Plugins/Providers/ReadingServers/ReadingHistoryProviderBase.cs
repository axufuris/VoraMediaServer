using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.ReadingServers;

public abstract class ReadingHistoryProviderBase(IHttpClientFactory clients, IServiceScopeFactory scopes) : IReadingHistoryProvider, IPluginConnectionTest
{
    public const string AddressSetting = "server_address";
    private const int LongestKey = 4096;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public string Version => "1.0.0";
    public abstract string Description { get; }
    public bool IsSystemPlugin => true;
    public string Type => "ReadingImport";
    public string DeveloperName => "Andy Xufuris";
    public abstract string DocumentationUrl { get; }
    public abstract IEnumerable<LibraryKind> SupportedLibraryKinds { get; }
    public abstract string WhereToFindTheKey { get; }

    protected abstract string ExampleAddress { get; }
    protected abstract string OpenPath { get; }
    protected abstract bool IsThisServer(JsonElement answer);
    protected abstract Task<RequestAnswer<ReadingHistory>> ReadAsync(ReadingServer server, CancellationToken cancellationToken);

    protected virtual void AddKey(HttpRequestHeaders headers, string key) => headers.TryAddWithoutValidation("X-API-Key", key);

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new PluginSettingDefinitionDto
        {
            Key = AddressSetting,
            Label = "Server address",
            Placeholder = ExampleAddress,
            Description = $"Where Vora reaches {Name}, with the port and any base path. Once it is set, everyone can bring their own reading history over in Settings → Account with a key of their own.",
        },
    ];

    public async Task<bool> IsConfiguredAsync() => await AddressAsync() != null;

    public async Task<RequestAnswer<ReadingHistory>> ReadHistoryAsync(string key, CancellationToken cancellationToken = default)
    {
        if (await AddressAsync() is not { } address) return Failed<ReadingHistory>(RequestProblem.NotFound, $"An admin hasn't set the address of {Name} yet.");
        var secret = key.Trim();
        if (secret.Length is 0 or > LongestKey || secret.Any(character => character is < '!' or > '~')) return Failed<ReadingHistory>(RequestProblem.KeyRefused, $"That isn't a key from {Name}.");
        return await ReadAsync(new ReadingServer((method, path, body) => SendAsync(address, secret, method, path, body, cancellationToken)), cancellationToken);
    }

    public async Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        if (Address(settings.GetValueOrDefault(AddressSetting)) is not { } address) return PluginConnectionTestResult.Fail($"Enter the address of {Name}, such as {ExampleAddress}.");
        var answer = await SendAsync(address, null, HttpMethod.Get, OpenPath, null, cancellationToken);
        if (answer.Value is { } reply) return IsThisServer(reply.Body) ? PluginConnectionTestResult.Ok($"{Name} answered.") : PluginConnectionTestResult.Fail($"The answer didn't come from {Name}. Check the address.");
        return PluginConnectionTestResult.Fail(answer.Message ?? string.Empty);
    }

    protected static RequestAnswer<T> Failed<T>(RequestProblem problem, string message) where T : class => RequestAnswer<T>.Failed(problem, message);

    protected static DateTime? Moment(JsonElement element, string name) =>
        DateTimeOffset.TryParse(element.Text(name), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var moment) && moment.Year >= 1970
            ? moment.UtcDateTime
            : null;

    private Task<RequestAnswer<RequestServerReply>> SendAsync(string address, string? key, HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken) =>
        RequestServerHttp.SendWithHeadersAsync(clients, Name, method, $"{address}/{path}", headers => { if (key != null) AddKey(headers, key); }, body, Judge, cancellationToken);

    private (RequestProblem, string)? Judge(HttpStatusCode status, JsonElement answer) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => (RequestProblem.KeyRefused, $"{Name} refused the key. Check that it was copied whole and hasn't expired."),
        HttpStatusCode.NotFound => (RequestProblem.UnexpectedAnswer, $"{Name} has no such page. Its address in Vora may be wrong, or its version too old."),
        _ => null
    };

    private async Task<string?> AddressAsync()
    {
        using var scope = scopes.CreateScope();
        return Address(await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetSettingAsync(Id, AddressSetting));
    }

    private static string? Address(string? text) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var address) && address.Scheme is "http" or "https" && address.Query.Length == 0 && address.Fragment.Length == 0
            ? address.AbsoluteUri.TrimEnd('/')
            : null;
}

public sealed class ReadingServer
{
    private readonly Func<HttpMethod, string, JsonNode?, Task<RequestAnswer<RequestServerReply>>> _send;

    internal ReadingServer(Func<HttpMethod, string, JsonNode?, Task<RequestAnswer<RequestServerReply>>> send) => _send = send;

    public async Task<RequestAnswer<JsonAnswer>> GetAsync(string path) => Read(await _send(HttpMethod.Get, path, null));

    public async Task<RequestAnswer<JsonAnswer>> PostAsync(string path, JsonNode body) => Read(await _send(HttpMethod.Post, path, body));

    private static RequestAnswer<JsonAnswer> Read(RequestAnswer<RequestServerReply> answer) =>
        answer.Value == null ? answer.Without<JsonAnswer>() : RequestAnswer<JsonAnswer>.Of(new JsonAnswer(answer.Value.Body));
}

public sealed record JsonAnswer(JsonElement Body);
