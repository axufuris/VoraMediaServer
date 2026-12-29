using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Posters;

public sealed class PosterOverlayGate(TimeProvider clock, IServiceScopeFactory scopes, ILogger<PosterOverlayGate> logger) : IDisposable
{
    private readonly ConcurrentDictionary<Guid, Library> _libraries = new();
    private volatile bool _disposed;

    public async Task<IDisposable> EnterAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var library = LibraryOf(libraryId);
        await library.Drawing.WaitAsync(cancellationToken);
        return new Held(library, cancellationToken);
    }

    public IDisposable? EnterOrRunWhenFree(Guid libraryId, Action whenFree, CancellationToken cancellationToken)
    {
        var library = LibraryOf(libraryId);
        while (true)
        {
            if (library.Drawing.Wait(0)) return new Held(library, cancellationToken);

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

    public bool RunLater(Guid libraryId, TimeSpan delay, Action<IServiceProvider> run)
    {
        var library = LibraryOf(libraryId);
        lock (library.WhenFree)
        {
            if (_disposed || library.Later is not null) return false;

            library.Later = clock.CreateTimer(_ => RunDue(libraryId, library, run), null, delay, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var library in _libraries.Values)
        {
            lock (library.WhenFree)
            {
                library.Later?.Dispose();
                library.Later = null;
            }
        }
    }

    private void RunDue(Guid libraryId, Library library, Action<IServiceProvider> run)
    {
        ITimer? due;
        lock (library.WhenFree)
        {
            due = library.Later;
            library.Later = null;
        }
        due?.Dispose();
        if (_disposed) return;

        try
        {
            using var scope = scopes.CreateScope();
            run(scope.ServiceProvider);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The later overlay pass of library {LibraryId} could not be started.", libraryId);
        }
    }

    private Library LibraryOf(Guid libraryId) => _libraries.GetOrAdd(libraryId, _ => new Library());

    private sealed class Library
    {
        public SemaphoreSlim Drawing { get; } = new(1, 1);
        public List<Action> WhenFree { get; } = [];
        public ITimer? Later { get; set; }
    }

    private sealed class Held : IDisposable
    {
        private Library? _library;
        private readonly CancellationToken _cancellationToken;

        public Held(Library library, CancellationToken cancellationToken)
        {
            _library = library;
            _cancellationToken = cancellationToken;
        }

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

            if (_cancellationToken.IsCancellationRequested) return;

            foreach (var action in waiting) action();
        }
    }
}
