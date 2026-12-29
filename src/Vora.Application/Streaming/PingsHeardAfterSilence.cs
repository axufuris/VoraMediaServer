using System.Collections.Concurrent;

namespace Vora.Application.Streaming;

public sealed class PingsHeardAfterSilence
{
    public const int Remembered = 10_000;
    public static readonly TimeSpan PrunedAtMostEvery = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<Guid, StreamPing> _pings = new();
    private readonly Lock _pruning = new();
    private DateTime _prunedAt = DateTime.MinValue;

    public int Count => _pings.Count;

    public StreamPing? LastFor(Guid sessionId) => _pings.TryGetValue(sessionId, out var ping) ? ping : null;

    public void Remember(StreamPing ping)
    {
        _pings[ping.SessionId] = ping;
        lock (_pruning)
        {
            var due = ping.At < _prunedAt || ping.At - _prunedAt >= PrunedAtMostEvery;
            if (!due && _pings.Count <= Remembered) return;
            _prunedAt = ping.At;

            var tooOld = ping.At - StreamManager.SweptSessionsComeBackWithin;
            foreach (var entry in _pings)
            {
                if (entry.Value.At < tooOld) _pings.TryRemove(entry);
            }
            while (_pings.Count > Remembered)
            {
                _pings.TryRemove(_pings.MinBy(entry => entry.Value.At));
            }
        }
    }

    public void Forget(Guid sessionId) => _pings.TryRemove(sessionId, out _);
}
