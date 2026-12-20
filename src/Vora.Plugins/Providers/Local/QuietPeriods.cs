namespace Vora.Plugins.Providers.Local;

public sealed class QuietPeriods : IDisposable
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _quiet;
    private readonly Func<string, Task> _onQuiet;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, DateTimeOffset> _lastChanged = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly ITimer _timer;

    public QuietPeriods(TimeSpan quiet, Func<string, Task> onQuiet, TimeProvider? time = null)
    {
        _quiet = quiet;
        _onQuiet = onQuiet;
        _time = time ?? TimeProvider.System;
        _timer = _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);
    }

    public void Touch(string path)
    {
        lock (_lock) _lastChanged[path] = _time.GetUtcNow();
    }

    public List<string> TakeQuiet()
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            var quiet = _lastChanged.Where(entry => now - entry.Value >= _quiet).Select(entry => entry.Key).ToList();
            foreach (var path in quiet) _lastChanged.Remove(path);
            return quiet;
        }
    }

    private void Tick()
    {
        foreach (var path in TakeQuiet()) _ = _onQuiet(path);
    }

    public void Dispose() => _timer.Dispose();
}
