using System.Collections.Concurrent;

namespace Vora.Application.Posters;

public sealed class PosterOverlayGate
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _libraries = new();

    public async Task<IDisposable> EnterAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var gate = _libraries.GetOrAdd(libraryId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        return new Held(gate);
    }

    private sealed class Held : IDisposable
    {
        private SemaphoreSlim? _gate;

        public Held(SemaphoreSlim gate) => _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
