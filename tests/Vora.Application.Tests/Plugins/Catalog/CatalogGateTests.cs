using System.Net;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class CatalogGateTests
{
    private readonly CatalogTestHost _host = new();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private CatalogClient Client(CatalogGate gate) => new("plugin", "Service", "client", _host, _host, _host.Logger<CatalogGateTests>(), gate);

    private static CatalogRequest Request(string resource = "things", string? credential = "secret-one") =>
        new($"https://service.test/{resource}?api_key=secret-one", resource) { Credential = credential };

    [Fact]
    public async Task Requests_are_spaced()
    {
        _host.Answer("things", "{}");
        var client = Client(_host.Gate(TimeSpan.FromSeconds(3)));

        for (var i = 0; i < 3; i++) await client.GetAsync(Request(), Token);

        _host.Time.Waits.Should().Equal(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task A_plugin_switched_off_makes_no_call()
    {
        _host.Settings["is_enabled"] = "false";

        var answer = await Client(_host.Gate()).GetAsync(Request(), Token);

        answer.Problem.Should().Be(CatalogProblem.SwitchedOff);
        _host.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_short_rate_limit_is_waited_out_and_the_lookup_asked_again_once()
    {
        _host.Answer("things", "{}", HttpStatusCode.TooManyRequests, ("Retry-After", "42"));

        var answer = await Client(_host.Gate()).GetAsync(Request(), Token);

        _host.Requests.Should().HaveCount(2);
        _host.Time.Waits.Should().Equal(TimeSpan.FromSeconds(42));
        answer.Status.Should().Be(CatalogStatus.Unavailable);
        answer.Problem.Should().Be(CatalogProblem.RateLimited);
        answer.RetryAtUtc.Should().Be(_host.Time.Now.UtcDateTime.AddSeconds(42));
    }

    [Fact]
    public async Task A_long_rate_limit_answers_at_once_and_stops_further_calls_until_it_ends()
    {
        _host.Answer("things", "{}", HttpStatusCode.TooManyRequests, ("Retry-After", "3600"));
        var client = Client(_host.Gate());

        (await client.GetAsync(Request(), Token)).RetryAtUtc.Should().Be(_host.Time.Now.UtcDateTime.AddHours(1));
        await client.GetAsync(Request(), Token);
        _host.Requests.Should().HaveCount(1);

        _host.Time.Now += TimeSpan.FromHours(1);
        _host.Answer("things", "{}");
        (await client.GetAsync(Request(), Token)).Status.Should().Be(CatalogStatus.Found);
    }

    [Fact]
    public async Task A_spent_daily_limit_in_the_headers_stops_calls_before_they_are_refused()
    {
        var reset = _host.Time.Now.AddHours(5).ToUnixTimeSeconds().ToString();
        _host.Answer("things", "{}", HttpStatusCode.OK, ("X-RateLimit-Sustained-Remaining", "0"), ("X-RateLimit-Sustained-Reset", reset));
        var client = Client(_host.Gate());

        (await client.GetAsync(Request(), Token)).Status.Should().Be(CatalogStatus.Found);
        var second = await client.GetAsync(Request(), Token);

        second.Problem.Should().Be(CatalogProblem.DailyLimit);
        second.RetryAtUtc.Should().Be(_host.Time.Now.UtcDateTime.AddHours(5));
        _host.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task Each_resource_has_its_own_hourly_allowance()
    {
        _host.Answer("service.test", "{}");
        var client = Client(_host.Gate(perResource: 2));
        for (var i = 0; i < 2; i++) await client.GetAsync(Request("issue"), Token);

        (await client.GetAsync(Request("issue"), Token)).Problem.Should().Be(CatalogProblem.RateLimited);
        (await client.GetAsync(Request("volume"), Token)).Status.Should().Be(CatalogStatus.Found);

        _host.Time.Now += TimeSpan.FromHours(1);
        (await client.GetAsync(Request("issue"), Token)).Status.Should().Be(CatalogStatus.Found);
    }

    [Fact]
    public async Task A_refused_credential_is_not_sent_again_until_it_changes()
    {
        _host.Answer("things", "{}", HttpStatusCode.Unauthorized);
        var client = Client(_host.Gate());

        (await client.GetAsync(Request(), Token)).Problem.Should().Be(CatalogProblem.CredentialsRefused);
        (await client.GetAsync(Request(), Token)).Problem.Should().Be(CatalogProblem.CredentialsRefused);
        _host.Requests.Should().HaveCount(1);
        _host.Log.Count(line => line.Level == LogLevel.Warning).Should().Be(1);

        _host.Answer("things", "{}");
        (await client.GetAsync(Request(credential: "secret-two"), Token)).Status.Should().Be(CatalogStatus.Found);
    }

    [Fact]
    public async Task Five_failures_in_a_row_pause_lookups_and_a_passing_connection_test_resumes_them()
    {
        _host.Throw("things");
        var client = Client(_host.Gate());
        for (var i = 0; i < CatalogGate.FailuresBeforePause; i++) await client.GetAsync(Request(), Token);

        (await client.GetAsync(Request(), Token)).RetryAtUtc.Should().NotBeNull();
        _host.Requests.Should().HaveCount(CatalogGate.FailuresBeforePause);

        _host.Answer("things", "{}");
        (await client.TestAsync(Request(), Token)).Success.Should().BeTrue();
        (await client.GetAsync(Request(), Token)).Status.Should().Be(CatalogStatus.Found);
    }

    [Fact]
    public async Task A_web_page_in_place_of_data_counts_as_a_failure()
    {
        _host.Answer("things", "<html>Checking your browser</html>");

        (await Client(_host.Gate()).GetAsync(Request(), Token)).Problem.Should().Be(CatalogProblem.Unreachable);
    }

    [Fact]
    public async Task Credentials_never_reach_the_log()
    {
        var client = Client(_host.Gate());
        foreach (var status in new[] { HttpStatusCode.BadGateway, HttpStatusCode.TooManyRequests, HttpStatusCode.Unauthorized })
        {
            _host.Answer("things", "{}", status);
            await client.GetAsync(Request(), Token);
        }
        _host.Throw("things");
        for (var i = 0; i < CatalogGate.FailuresBeforePause; i++) await client.GetAsync(Request(credential: "other"), Token);

        _host.Log.Should().NotBeEmpty();
        _host.Log.Should().NotContain(line => line.Text.Contains("secret-one"));
    }
}
