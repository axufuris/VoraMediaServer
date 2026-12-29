namespace Vora.Application.Integrations;

public interface IPlaybackPauseHold
{
    HeldPause Reserve(Guid sessionId);

    bool Arm(HeldPause pause, Action announce);

    bool Release(Guid sessionId);

    void Cancel(Guid sessionId);

    void Forget(HeldPause pause);

    void Announced(Guid sessionId, DateTime pausedAt);

    DateTime? TakeAnnounced(Guid sessionId);
}

public sealed class HeldPause
{
    internal HeldPause(Guid sessionId)
    {
        SessionId = sessionId;
    }

    public Guid SessionId { get; }

    internal int Claims { get; set; } = 1;

    internal Action? Announce { get; set; }

    internal ITimer? Timer { get; set; }
}

public sealed class PlaybackPauseHold(TimeProvider clock) : IPlaybackPauseHold, IDisposable
{
    public static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(2.5);
    public static readonly TimeSpan AnnouncedPausesKeptFor = TimeSpan.FromDays(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, HeldPause> _held = new();
    private readonly Dictionary<Guid, DateTime> _announced = new();

    public HeldPause Reserve(Guid sessionId)
    {
        lock (_gate)
        {
            if (_held.TryGetValue(sessionId, out var earlier))
            {
                earlier.Claims++;
                return earlier;
            }
            var pause = new HeldPause(sessionId);
            _held[sessionId] = pause;
            return pause;
        }
    }

    public bool Arm(HeldPause pause, Action announce)
    {
        lock (_gate)
        {
            if (!IsHeld(pause)) return false;
            if (pause.Timer != null) return true;
            pause.Announce = announce;
            pause.Timer = clock.CreateTimer(_ => Announce(pause), null, HoldFor, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    public bool Release(Guid sessionId)
    {
        ITimer? timer;
        lock (_gate)
        {
            if (!_held.TryGetValue(sessionId, out var pause) || pause.Timer == null) return false;
            _held.Remove(sessionId);
            timer = pause.Timer;
        }
        timer.Dispose();
        return true;
    }

    public void Cancel(Guid sessionId)
    {
        HeldPause? pause;
        lock (_gate)
        {
            _announced.Remove(sessionId);
            if (!_held.Remove(sessionId, out pause)) return;
        }
        pause.Timer?.Dispose();
    }

    public void Announced(Guid sessionId, DateTime pausedAt)
    {
        var forgetBefore = clock.GetUtcNow().UtcDateTime - AnnouncedPausesKeptFor;
        lock (_gate)
        {
            foreach (var stale in _announced.Where(entry => entry.Value < forgetBefore).Select(entry => entry.Key).ToList()) _announced.Remove(stale);
            _announced[sessionId] = pausedAt;
        }
    }

    public DateTime? TakeAnnounced(Guid sessionId)
    {
        lock (_gate)
        {
            return _announced.Remove(sessionId, out var pausedAt) ? pausedAt : null;
        }
    }

    public void Forget(HeldPause pause)
    {
        lock (_gate)
        {
            if (!IsHeld(pause)) return;
            pause.Claims--;
            if (pause.Claims > 0 || pause.Timer != null) return;
            _held.Remove(pause.SessionId);
        }
    }

    public void Dispose()
    {
        List<HeldPause> held;
        lock (_gate)
        {
            held = _held.Values.ToList();
            _held.Clear();
            _announced.Clear();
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
