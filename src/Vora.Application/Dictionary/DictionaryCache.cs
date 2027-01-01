using Vora.Plugins.Dtos;

namespace Vora.Application.Dictionary;

public sealed class DictionaryCache(TimeProvider? time = null)
{
    public const int MostEntries = 2000;
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Provider, string Word, string Language), (DictionaryEntry? Entry, DateTimeOffset Until)> _entries = [];
    private readonly Queue<(string Provider, string Word, string Language)> _oldestFirst = new();

    public bool TryGet(string providerId, string word, string language, out DictionaryEntry? entry)
    {
        lock (_lock)
        {
            var known = _entries.TryGetValue((providerId, word, language), out var kept) && kept.Until > _time.GetUtcNow();
            entry = known ? kept.Entry : null;
            return known;
        }
    }

    public void Keep(string providerId, string word, string language, DictionaryEntry? entry)
    {
        var key = (providerId, word, language);
        lock (_lock)
        {
            if (!_entries.ContainsKey(key)) _oldestFirst.Enqueue(key);
            _entries[key] = (entry, _time.GetUtcNow() + KeptFor);
            while (_entries.Count > MostEntries) _entries.Remove(_oldestFirst.Dequeue());
        }
    }
}
