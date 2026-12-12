using System.Collections.Concurrent;

namespace Vora.Api.Extensions;

public sealed class HostRequestPacer
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MusicBrainzInterval = TimeSpan.FromMilliseconds(1100);

    private readonly ConcurrentDictionary<string, HostGate> _gates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, TimeSpan> _intervalFor;

    public HostRequestPacer() : this(IntervalFor)
    {
    }

    public HostRequestPacer(Func<string, TimeSpan> intervalFor)
    {
        _intervalFor = intervalFor;
    }

    public static TimeSpan IntervalFor(string host) =>
        host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".musicbrainz.org", StringComparison.OrdinalIgnoreCase)
            ? MusicBrainzInterval
            : DefaultInterval;

    public async Task<T> RunAsync<T>(string host, Func<Task<T>> send, CancellationToken cancellationToken)
    {
        var gate = _gates.GetOrAdd(host, h => new HostGate(_intervalFor(h)));
        await gate.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var sinceLast = DateTimeOffset.UtcNow - gate.LastFinishedAt;
            if (sinceLast < gate.Interval)
            {
                await Task.Delay(gate.Interval - sinceLast, cancellationToken);
            }
            return await send();
        }
        finally
        {
            gate.LastFinishedAt = DateTimeOffset.UtcNow;
            gate.Semaphore.Release();
        }
    }

    private sealed class HostGate(TimeSpan interval)
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public TimeSpan Interval { get; } = interval;
        public DateTimeOffset LastFinishedAt { get; set; } = DateTimeOffset.MinValue;
    }
}

public sealed class HostPacingHandler(HostRequestPacer pacer) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri?.Host;
        if (string.IsNullOrEmpty(host)) return base.SendAsync(request, cancellationToken);
        return pacer.RunAsync(host, () => base.SendAsync(request, cancellationToken), cancellationToken);
    }
}
