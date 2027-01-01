using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Plugins.RequestServers;

internal sealed class RequestServerTestHost : HttpMessageHandler, IHttpClientFactory, IServiceScopeFactory, IServiceScope, IServiceProvider, IRequestServerLookup, IPluginSettingsProvider
{
    private readonly List<(string Call, Func<HttpResponseMessage> Answer)> _answers = [];
    private readonly Lock _lock = new();

    public static readonly RequestServerConnection Server = new("http://books.test:1234/base", "made-up-key");
    public List<SentRequest> Sent { get; } = [];
    public string? Address { get; set; } = "http://books.test:1234/base/";
    public List<string> Warnings { get; } = [];
    public List<RequestServerCredentialsDto> CalendarServers { get; } = [];

    public IEnumerable<SentRequest> Changes => Sent.Where(request => request.Method != "GET");

    public RequestServerTestHost Answer(string call, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _answers.Insert(0, (call, () => new HttpResponseMessage(status) { Content = new StringContent(json) }));
        return this;
    }

    public RequestServerTestHost Answer(string call, Func<string> json)
    {
        _answers.Insert(0, (call, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json()) }));
        return this;
    }

    public RequestServerTestHost Throw(string call, Exception exception)
    {
        _answers.Insert(0, (call, () => throw exception));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var sent = new SentRequest(request.Method.Method, request.RequestUri!, body, request.Headers.TryGetValues("X-Api-Key", out var keys) ? keys.Single() : request.Headers.Authorization?.ToString());
        Func<HttpResponseMessage>? answer;
        lock (_lock)
        {
            Sent.Add(sent);
            answer = _answers.FirstOrDefault(a => $"{sent.Method} {sent.Address.AbsoluteUri}".Contains(a.Call, StringComparison.Ordinal) || Uri.UnescapeDataString($"{sent.Method} {sent.Address.AbsolutePath}{sent.Address.Query}").Contains(a.Call, StringComparison.Ordinal)).Answer;
        }
        return answer?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>nothing here</html>") };
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
    public IServiceScope CreateScope() => this;
    public IServiceProvider ServiceProvider => this;
    public object? GetService(Type serviceType) => serviceType == typeof(IRequestServerLookup) || serviceType == typeof(IPluginSettingsProvider) ? this : null;
    public Task<IReadOnlyList<RequestServerCredentialsDto>> GetCalendarServersAsync(string providerId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<RequestServerCredentialsDto>>(CalendarServers);
    public Task<string?> GetSettingAsync(string pluginId, string key) => Task.FromResult(key == "server_address" ? Address : null);
    public Task SetSettingAsync(string pluginId, string key, string value) => Task.CompletedTask;
    public Task<string> GetMetadataLanguageAsync() => Task.FromResult("eng");
    public ILogger<T> Logger<T>() => new Lines<T>(Warnings);

    public sealed record SentRequest(string Method, Uri Address, string? Body, string? Key)
    {
        public JsonElement Json => JsonSerializer.Deserialize<JsonElement>(Body ?? "{}");
    }

    private sealed class Lines<T>(List<string> lines) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => lines.Add($"{formatter(state, exception)} {exception}");
    }
}
