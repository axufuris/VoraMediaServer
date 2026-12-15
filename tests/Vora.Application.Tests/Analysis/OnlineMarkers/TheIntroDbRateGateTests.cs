using System.Net.Http.Headers;
using Vora.Plugins.Providers.TheIntroDb;

namespace Vora.Application.Tests.Analysis.OnlineMarkers;

public class TheIntroDbRateGateTests
{
    private static HttpResponseHeaders Headers(params (string Name, string Value)[] values)
    {
        var headers = new HttpResponseMessage().Headers;
        foreach (var (name, value) in values) headers.TryAddWithoutValidation(name, value);
        return headers;
    }

    private static readonly (string, string)[] DailyLimitsLeft =
    [
        ("X-UsageLimit-Limit", "5000"), ("X-UsageLimit-Remaining", "4200"), ("X-UsageLimit-Reset", "0"),
        ("X-UsageLimit-SpecificMedia-Limit", "2000"), ("X-UsageLimit-SpecificMedia-Remaining", "1500"), ("X-UsageLimit-SpecificMedia-Reset", "0"),
    ];

    [Fact]
    public void A_burst_waits_for_the_ten_second_window_even_though_the_daily_reset_reads_zero()
    {
        var headers = Headers([.. DailyLimitsLeft, ("X-RateLimit-Limit", "30"), ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", "10")]);

        TheIntroDbRateGate.ParkFor(headers).Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void A_spent_daily_lookup_limit_waits_for_its_reset_or_an_hour_when_it_gives_none()
    {
        TheIntroDbRateGate.ParkFor(Headers(("X-UsageLimit-SpecificMedia-Remaining", "0"), ("X-UsageLimit-SpecificMedia-Reset", "0"), ("X-RateLimit-Remaining", "12")))
            .Should().Be(TimeSpan.FromHours(1));
        TheIntroDbRateGate.ParkFor(Headers(("X-UsageLimit-Remaining", "0"), ("X-UsageLimit-Reset", "5400")))
            .Should().Be(TimeSpan.FromMinutes(90));
    }

    [Fact]
    public void Retry_after_wins_and_an_unexplained_429_waits_a_minute()
    {
        var withRetry = new HttpResponseMessage().Headers;
        withRetry.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
        withRetry.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
        withRetry.TryAddWithoutValidation("X-RateLimit-Reset", "10");

        TheIntroDbRateGate.ParkFor(withRetry).Should().Be(TimeSpan.FromSeconds(42));
        TheIntroDbRateGate.ParkFor(Headers(DailyLimitsLeft)).Should().Be(TimeSpan.FromMinutes(1));
    }
}
