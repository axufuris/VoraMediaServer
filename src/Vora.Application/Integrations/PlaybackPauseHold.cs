namespace Vora.Application.Integrations;

public interface IPlaybackPauseHold
{
    HeldPause Reserve(Guid sessionId);

    void Arm(HeldPause pause, Action announce);

    bool Release(Guid sessionId);

    void Forget(HeldPause pause);
}

public sealed class HeldPause
{
    internal HeldPause(Guid sessionId)
    {
        SessionId = sessionId;
    }

    public Guid SessionId { get; }

    internal Action? Announce { get; set; }

    internal ITimer? Timer { get; set; }
}

public sealed class PlaybackPauseHold(TimeProvider clock) : IPlaybackPauseHold, IDisposable
{
    public static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(2.5);

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, HeldPause> _held = new();

    public HeldPause Reserve(Guid sessionId)
    {
        var pause = new HeldPause(sessionId);
        HeldPause? earlier;
        lock (_gate)
        {
            _held.TryGetValue(sessionId, out earlier);
            _held[sessionId] = pause;
        }
        earlier?.Timer?.Dispose();
        return pause;
    }

    public void Arm(HeldPause pause, Action announce)
    {
        lock (_gate)
        {
            if (!IsHeld(pause)) return;
            pause.Announce = announce;
            pause.Timer = clock.CreateTimer(_ => Announce(pause), null, HoldFor, Timeout.InfiniteTimeSpan);
        }
    }

    public bool Release(Guid sessionId)
    {
        HeldPause? pause;
        lock (_gate)
        {
            if (!_held.Remove(sessionId, out pause)) return false;
        }
        pause.Timer?.Dispose();
        return true;
    }

    public void Forget(HeldPause pause)
    {
        lock (_gate)
        {
            if (!IsHeld(pause)) return;
            _held.Remove(pause.SessionId);
        }
        pause.Timer?.Dispose();
    }

    public void Dispose()
    {
        List<HeldPause> held;
        lock (_gate)
        {
            held = _held.Values.ToList();
            _held.Clear();
        }
        foreach (var pause in held) pause.Timer?.Dispose();
    }

    private bool IsHeld(HeldPause pause) => _held.TryGetValue(pause.SessionId, out var current) && ReferenceEquals(current, pause);

    private void Announce(HeldPause pause)
    {
        Action? announce;
        lock (_gate)
        {
            if (!IsHeld(pause)) return;
            _held.Remove(pause.SessionId);
            announce = pause.Announce;
        }
        pause.Timer?.Dispose();
        announce?.Invoke();
    }
}
