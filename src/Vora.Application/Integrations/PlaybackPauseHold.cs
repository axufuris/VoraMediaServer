using System.Collections.Concurrent;

namespace Vora.Application.Integrations;

public interface IPlaybackPauseHold
{
    void Hold(Guid sessionId, Action announce);

    bool Release(Guid sessionId);
}

public sealed class PlaybackPauseHold(TimeProvider clock) : IPlaybackPauseHold, IDisposable
{
    public static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(2.5);

    private readonly ConcurrentDictionary<Guid, HeldPause> _held = new();

    public void Hold(Guid sessionId, Action announce)
    {
        var pause = new HeldPause(announce);
        pause.Timer = clock.CreateTimer(_ => Announce(sessionId, pause), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (_held.TryRemove(sessionId, out var earlier)) earlier.Timer?.Dispose();
        _held[sessionId] = pause;
        pause.Timer.Change(HoldFor, Timeout.InfiniteTimeSpan);
    }

    public bool Release(Guid sessionId)
    {
        if (!_held.TryRemove(sessionId, out var pause)) return false;
        pause.Timer?.Dispose();
        return true;
    }

    public void Dispose()
    {
        foreach (var pause in _held.Values) pause.Timer?.Dispose();
        _held.Clear();
    }

    private void Announce(Guid sessionId, HeldPause pause)
    {
        if (!_held.TryRemove(new KeyValuePair<Guid, HeldPause>(sessionId, pause))) return;
        pause.Timer?.Dispose();
        pause.Announce();
    }

    private sealed class HeldPause(Action announce)
    {
        public Action Announce { get; } = announce;

        public ITimer? Timer { get; set; }
    }
}
