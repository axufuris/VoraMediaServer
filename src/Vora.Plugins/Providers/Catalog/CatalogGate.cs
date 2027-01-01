using System.Globalization;
using System.Net.Http.Headers;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal sealed record CatalogGateOptions(TimeSpan Spacing)
{
    public int? RequestsPerResource { get; init; }
    public TimeSpan ResourceWindow { get; init; } = TimeSpan.FromHours(1);
    public TimeSpan DefaultPause { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan LongestWait { get; init; } = CatalogGate.LongestWait;
}

internal sealed record CatalogBlock(CatalogProblem Problem, DateTime? UntilUtc);

internal sealed class CatalogGate(CatalogGateOptions options, TimeProvider? time = null)
{
    public const int FailuresBeforePause = 5;
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan FailurePause = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LongestPause = TimeSpan.FromHours(25);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly object _lock = new();
    private readonly Dictionary<string, Queue<DateTime>> _sent = new(StringComparer.Ordinal);
    private DateTime _lastSentUtc = DateTime.MinValue;
    private CatalogBlock? _pause;
    private int _failuresInARow;
    private string? _refusedCredential;

    private DateTime NowUtc => _time.GetUtcNow().UtcDateTime;

    public async Task<CatalogBlock?> WaitTurnAsync(string resource, string? credential, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                TimeSpan wait;
                lock (_lock)
                {
                    var now = NowUtc;
                    if (credential != null && credential == _refusedCredential) return new CatalogBlock(CatalogProblem.CredentialsRefused, null);
                    if (_pause?.UntilUtc <= now) _pause = null;
                    if (_pause?.UntilUtc is { } until && until - now > options.LongestWait) return _pause;
                    if (ResourceSpent(resource, now) is { } spent) return spent;

                    var spacingEnds = _lastSentUtc == DateTime.MinValue ? now : _lastSentUtc + options.Spacing;
                    var pauseEnds = _pause?.UntilUtc ?? now;
                    wait = (spacingEnds > pauseEnds ? spacingEnds : pauseEnds) - now;
                    if (wait <= TimeSpan.Zero)
                    {
                        _lastSentUtc = now;
                        if (options.RequestsPerResource != null) SentTo(resource).Enqueue(now);
                        return null;
                    }
                }
                await Task.Delay(wait, _time, cancellationToken);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    public CatalogBlock Pause(TimeSpan? wait, CatalogProblem problem)
    {
        lock (_lock)
        {
            var length = wait ?? options.DefaultPause;
            if (length < TimeSpan.FromSeconds(1)) length = TimeSpan.FromSeconds(1);
            if (length > LongestPause) length = LongestPause;
            var until = NowUtc + length;
            if (_pause?.UntilUtc is not { } current || until > current) _pause = new CatalogBlock(problem, until);
            return _pause;
        }
    }

    public CatalogBlock? Failed()
    {
        lock (_lock)
        {
            _failuresInARow++;
            if (_failuresInARow < FailuresBeforePause) return null;
            _failuresInARow = 0;
        }
        return Pause(FailurePause, CatalogProblem.Unreachable);
    }

    public void Answered()
    {
        lock (_lock) _failuresInARow = 0;
    }

    public void Refuse(string? credential)
    {
        lock (_lock) _refusedCredential = credential;
    }

    public void Recovered()
    {
        lock (_lock)
        {
            _failuresInARow = 0;
            _refusedCredential = null;
            if (_pause?.Problem == CatalogProblem.Unreachable) _pause = null;
        }
    }

    public void ReadLimits(HttpResponseHeaders headers)
    {
        PauseWhenSpent(headers, "X-RateLimit-Sustained", CatalogProblem.DailyLimit);
        PauseWhenSpent(headers, "X-RateLimit-Burst", CatalogProblem.RateLimited);
        PauseWhenSpent(headers, "X-RateLimit", CatalogProblem.RateLimited);
    }

    public TimeSpan? RetryAfter(HttpResponseHeaders headers)
    {
        if (headers.RetryAfter?.Delta is { } delta) return delta;
        if (headers.RetryAfter?.Date is { } date) return date.UtcDateTime - NowUtc;
        return null;
    }

    private void PauseWhenSpent(HttpResponseHeaders headers, string limit, CatalogProblem problem)
    {
        if (Number(headers, limit + "-Remaining") is not <= 0) return;
        if (Number(headers, limit + "-Reset") is not { } reset) return;
        var untilReset = reset > 1_000_000_000
            ? DateTimeOffset.FromUnixTimeSeconds(Math.Min(reset, 4_102_444_800)).UtcDateTime - NowUtc
            : TimeSpan.FromSeconds(Math.Max(reset, 0));
        if (untilReset > TimeSpan.Zero) Pause(untilReset, problem);
    }

    private CatalogBlock? ResourceSpent(string resource, DateTime now)
    {
        if (options.RequestsPerResource is not { } limit) return null;
        var sent = SentTo(resource);
        while (sent.TryPeek(out var oldest) && oldest + options.ResourceWindow <= now) sent.Dequeue();
        return sent.Count < limit ? null : new CatalogBlock(CatalogProblem.RateLimited, sent.Peek() + options.ResourceWindow);
    }

    private Queue<DateTime> SentTo(string resource)
    {
        if (!_sent.TryGetValue(resource, out var sent)) _sent[resource] = sent = new Queue<DateTime>();
        return sent;
    }

    private static long? Number(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
}
