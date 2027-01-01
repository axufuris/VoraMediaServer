using Vora.Plugins.Dtos;

namespace Vora.Application.Books.UpNext;

public sealed class BookSeriesCache(TimeProvider? time = null)
{
    public const int MostEntries = 2000;
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Provider, string Series), (BookSeriesFacts? Facts, DateTimeOffset Until)> _entries = [];
    private readonly Queue<(string Provider, string Series)> _oldestFirst = new();

    public bool TryGet(string providerId, string seriesKey, out BookSeriesFacts? facts)
    {
        lock (_lock)
        {
            var known = _entries.TryGetValue((providerId, seriesKey), out var kept) && kept.Until > _time.GetUtcNow();
            facts = known ? kept.Facts : null;
            return known;
        }
    }

    public void Keep(string providerId, string seriesKey, BookSeriesFacts? facts)
    {
        var key = (providerId, seriesKey);
        lock (_lock)
        {
            if (!_entries.ContainsKey(key)) _oldestFirst.Enqueue(key);
            _entries[key] = (facts, _time.GetUtcNow() + KeptFor);
            while (_entries.Count > MostEntries) _entries.Remove(_oldestFirst.Dequeue());
        }
    }
}
