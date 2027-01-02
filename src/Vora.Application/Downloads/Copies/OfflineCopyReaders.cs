using System.Collections.Concurrent;

namespace Vora.Application.Downloads.Copies;

public sealed class OfflineCopyReaders
{
    private readonly ConcurrentDictionary<Guid, int> _open = new();

    public bool IsOpen(Guid copyId) => _open.TryGetValue(copyId, out var readers) && readers > 0;

    public IDisposable Begin(Guid copyId)
    {
        _open.AddOrUpdate(copyId, 1, (_, readers) => readers + 1);
        return new Reading(this, copyId);
    }

    private void End(Guid copyId)
    {
        if (_open.AddOrUpdate(copyId, 0, (_, readers) => readers - 1) <= 0) _open.TryRemove(new KeyValuePair<Guid, int>(copyId, 0));
    }

    private sealed class Reading(OfflineCopyReaders owner, Guid copyId) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0) owner.End(copyId);
        }
    }
}
