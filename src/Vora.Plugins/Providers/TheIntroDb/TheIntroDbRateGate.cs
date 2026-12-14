using System.Net.Http.Headers;

namespace Vora.Plugins.Providers.TheIntroDb;

public static class TheIntroDbRateGate
{
    private static readonly TimeSpan AnonymousSpacing = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan AuthenticatedSpacing = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan DefaultPark = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LongestPark = TimeSpan.FromHours(24);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static DateTime _lastSentUtc = DateTime.MinValue;
    private static DateTime _parkedUntilUtc = DateTime.MinValue;

    public static bool IsParked(DateTime nowUtc) => nowUtc < _parkedUntilUtc;

    public static async Task WaitTurnAsync(bool authenticated, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var spacing = authenticated ? AuthenticatedSpacing : AnonymousSpacing;
            var wait = _lastSentUtc + spacing - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
            _lastSentUtc = DateTime.UtcNow;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static DateTime Park(HttpResponseHeaders headers, DateTime nowUtc)
    {
        var wait = ParkFor(headers);
        _parkedUntilUtc = nowUtc + wait;
        return _parkedUntilUtc;
    }

    public static TimeSpan ParkFor(HttpResponseHeaders headers)
    {
        var seconds = Seconds(headers, "X-UsageLimit-Reset") ?? Seconds(headers, "X-RateLimit-Reset");
        if (seconds is { } s && s > 0) return Clamp(TimeSpan.FromSeconds(s));
        if (headers.RetryAfter?.Delta is { } delta) return Clamp(delta);
        if (headers.RetryAfter?.Date is { } date) return Clamp(date.UtcDateTime - DateTime.UtcNow);
        return DefaultPark;
    }

    public static void Reset()
    {
        _lastSentUtc = DateTime.MinValue;
        _parkedUntilUtc = DateTime.MinValue;
    }

    private static int? Seconds(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) && int.TryParse(values.FirstOrDefault(), out var parsed) ? parsed : null;

    private static TimeSpan Clamp(TimeSpan value) =>
        value < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : value > LongestPark ? LongestPark : value;
}
