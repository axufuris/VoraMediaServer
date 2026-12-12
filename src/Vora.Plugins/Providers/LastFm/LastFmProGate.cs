namespace Vora.Plugins.Providers.LastFm;

public sealed class LastFmProGate
{
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(24);

    private readonly object _lock = new();
    private DateTime _closedUntil = DateTime.MinValue;

    public bool IsClosed(DateTime now)
    {
        lock (_lock) return now < _closedUntil;
    }

    public bool Close(DateTime now)
    {
        lock (_lock)
        {
            var wasOpen = now >= _closedUntil;
            _closedUntil = now + RetryAfter;
            return wasOpen;
        }
    }
}
