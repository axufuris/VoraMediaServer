using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Tests.Plugins.Catalog;

internal sealed class CatalogTestHost : HttpMessageHandler, IHttpClientFactory, IServiceScopeFactory, IServiceScope, IServiceProvider, IPluginSettingsProvider
{
    private readonly List<(string Part, Func<HttpResponseMessage> Answer)> _answers = [];

    public Dictionary<string, string> Settings { get; } = new();
    public List<Uri> Requests { get; } = [];
    public List<string?> Authorizations { get; } = [];
    public List<string> UserAgents { get; } = [];
    public LogLines Log { get; } = new();
    public ManualTime Time { get; } = new();

    public CatalogGate Gate(TimeSpan? spacing = null, int? perResource = null) =>
        new(new CatalogGateOptions(spacing ?? TimeSpan.Zero) { RequestsPerResource = perResource }, Time);

    public CatalogTestHost Answer(string addressPart, string json, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers)
    {
        _answers.Insert(0, (addressPart, () =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(json) };
            foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
            return response;
        }));
        return this;
    }

    public CatalogTestHost Throw(string addressPart)
    {
        _answers.Insert(0, (addressPart, () => throw new HttpRequestException("Connection refused")));
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        Authorizations.Add(request.Headers.Authorization?.ToString());
        UserAgents.Add(request.Headers.UserAgent.ToString());
        var address = request.RequestUri!.AbsoluteUri;
        var answer = _answers.FirstOrDefault(a => address.Contains(a.Part, StringComparison.Ordinal)).Answer;
        return Task.FromResult(answer?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { DefaultRequestHeaders = { { "User-Agent", "Vora/1.2" } } };
    public IServiceScope CreateScope() => this;
    public IServiceProvider ServiceProvider => this;
    public object? GetService(Type serviceType) => serviceType == typeof(IPluginSettingsProvider) ? this : null;
    public Task<string?> GetSettingAsync(string pluginId, string key) => Task.FromResult(Settings.GetValueOrDefault(key));
    public Task SetSettingAsync(string pluginId, string key, string value) => Task.CompletedTask;
    public Task<string> GetMetadataLanguageAsync() => Task.FromResult("eng");

    public ILogger<T> Logger<T>() => new Lines<T>(Log);

    public sealed class LogLines : List<(LogLevel Level, string Text)>;

    private sealed class Lines<T>(LogLines lines) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add((logLevel, $"{formatter(state, exception)} {exception}"));
    }

    public sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        public List<TimeSpan> Waits { get; } = [];
        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime > TimeSpan.Zero)
            {
                Waits.Add(dueTime);
                Now += dueTime;
            }
            return System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan);
        }
    }
}
