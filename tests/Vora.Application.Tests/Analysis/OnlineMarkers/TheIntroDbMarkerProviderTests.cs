using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.TheIntroDb;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

[Collection(nameof(TheIntroDbRateGate))]
public sealed class TheIntroDbMarkerProviderTests : IDisposable
{
    private readonly StubHandler _handler = new();
    private readonly IPluginSettingsProvider _settings = Substitute.For<IPluginSettingsProvider>();
    private readonly TheIntroDbMarkerProvider _provider;

    private static readonly MarkerLookupQuery Movie = new() { ExternalIds = new RemoteExternalIdsDto { TmdbId = "329865" }, Duration = TimeSpan.FromMinutes(116) };

    public TheIntroDbMarkerProviderTests()
    {
        TheIntroDbRateGate.Reset();
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(TheIntroDbMarkerProvider.HttpClientName).Returns(_ => new HttpClient(_handler, disposeHandler: false));

        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(_settings);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopes = Substitute.For<IServiceScopeFactory>();
        scopes.CreateScope().Returns(scope);

        _provider = new TheIntroDbMarkerProvider(clients, scopes, NullLogger<TheIntroDbMarkerProvider>.Instance);
    }

    public void Dispose() => TheIntroDbRateGate.Reset();

    private void Key(string? key) => _settings.GetSettingAsync(TheIntroDbMarkerProvider.PluginId, TheIntroDbMarkerProvider.ApiKeySetting).Returns(key);

    [Fact]
    public async Task A_refused_key_stops_lookups_until_the_key_is_changed()
    {
        Key("old-key");
        _handler.Status = HttpStatusCode.Unauthorized;

        (await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken)).Status.Should().Be(MarkerLookupStatus.Unavailable);
        _provider.IsPaused.Should().BeTrue();
        (await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken)).Status.Should().Be(MarkerLookupStatus.Unavailable);
        _handler.Requests.Should().Be(1);

        Key("new-key");
        _handler.Status = HttpStatusCode.NotFound;
        (await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken)).Status.Should().Be(MarkerLookupStatus.NotFound);
        _handler.Requests.Should().Be(2);
        _provider.IsPaused.Should().BeFalse();
    }

    [Fact]
    public async Task Five_failures_in_a_row_pause_lookups_and_an_answer_in_between_starts_the_count_again()
    {
        Key("key");
        _handler.Status = HttpStatusCode.BadGateway;
        for (var i = 0; i < TheIntroDbRateGate.FailuresBeforePark - 1; i++) await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken);
        _handler.Status = HttpStatusCode.NotFound;
        await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken);
        _handler.Status = HttpStatusCode.BadGateway;
        await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken);
        _provider.IsPaused.Should().BeFalse();

        for (var i = 0; i < TheIntroDbRateGate.FailuresBeforePark - 1; i++) await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken);
        _provider.IsPaused.Should().BeTrue();
        var sent = _handler.Requests;
        (await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken)).Status.Should().Be(MarkerLookupStatus.Unavailable);
        _handler.Requests.Should().Be(sent);
    }

    [Fact]
    public async Task A_connection_that_throws_counts_as_a_failure_not_an_answer()
    {
        Key("key");
        _handler.Throw = true;
        for (var i = 0; i < TheIntroDbRateGate.FailuresBeforePark; i++)
        {
            (await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken)).Status.Should().Be(MarkerLookupStatus.Unavailable);
        }

        _provider.IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task The_connection_test_counts_a_title_it_does_not_know_as_an_answer_and_lifts_a_failure_pause()
    {
        _handler.Status = HttpStatusCode.BadGateway;
        Key("key");
        for (var i = 0; i < TheIntroDbRateGate.FailuresBeforePark; i++) await _provider.FindMarkersAsync(Movie, TestContext.Current.CancellationToken);
        _provider.IsPaused.Should().BeTrue();

        _handler.Status = HttpStatusCode.NotFound;
        var result = await _provider.TestConnectionAsync(new Dictionary<string, string> { [TheIntroDbMarkerProvider.ApiKeySetting] = "key" }, TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        _provider.IsPaused.Should().BeFalse();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.NotFound;
        public bool Throw { get; set; }
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (Throw) throw new HttpRequestException("Connection refused");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent("{}") });
        }
    }
}
