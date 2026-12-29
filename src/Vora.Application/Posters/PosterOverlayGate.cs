using System.Collections.Concurrent;

namespace Vora.Application.Posters;

public sealed class PosterOverlayGate
{
    private readonly ConcurrentDictionary<Guid, Library> _libraries = new();

    public async Task<IDisposable> EnterAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var library = LibraryOf(libraryId);
        await library.Drawing.WaitAsync(cancellationToken);
        return new Held(library);
    }

    public IDisposable? EnterOrRunWhenFree(Guid libraryId, Action whenFree)
    {
        var library = LibraryOf(libraryId);
        while (true)
        {
            if (library.Drawing.Wait(0)) return new Held(library);

            lock (library.WhenFree)
            {
                if (library.Drawing.CurrentCount == 0)
                {
                    library.WhenFree.Add(whenFree);
                    return null;
                }
            }
        }
    }

    private Library LibraryOf(Guid libraryId) => _libraries.GetOrAdd(libraryId, _ => new Library());

    private sealed class Library
    {
        public SemaphoreSlim Drawing { get; } = new(1, 1);
        public List<Action> WhenFree { get; } = [];
    }

    private sealed class Held : IDisposable
    {
        private Library? _library;

        public Held(Library library) => _library = library;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _library, null) is not Library library) return;

            List<Action> waiting;
            lock (library.WhenFree)
            {
                waiting = [.. library.WhenFree];
                library.WhenFree.Clear();
                library.Drawing.Release();
            }

            foreach (var action in waiting) action();
        }
    }
}
