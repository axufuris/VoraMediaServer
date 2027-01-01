using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Books.Recaps;

public sealed record RecapNote(string Happens, IReadOnlyList<RecapPerson> People);

public interface IRecapNotes
{
    IReadOnlyDictionary<int, RecapNote> Find(string folder, string book);
    void Save(string folder, string book, int part, RecapNote notes);
    Task<IDisposable> WaitForTurnAsync(string book, CancellationToken cancellationToken = default);
}

public sealed class RecapNotes : IRecapNotes
{
    public const string Ending = ".notes.json.gz";
    public const int MostBooks = 500;

    private static readonly string Version = $"{RecapPrompts.Version}.{SentenceMarker.Version}.{RecapPassages.PartLength}";

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim[] _turns = [.. Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1))];

    public async Task<IDisposable> WaitForTurnAsync(string book, CancellationToken cancellationToken = default)
    {
        var turn = _turns[(uint)book.GetHashCode() % (uint)_turns.Length];
        await turn.WaitAsync(cancellationToken);
        return new Turn(turn);
    }

    public IReadOnlyDictionary<int, RecapNote> Find(string folder, string book)
    {
        lock (_gate) return Read(folder, book);
    }

    public void Save(string folder, string book, int part, RecapNote notes)
    {
        lock (_gate)
        {
            var parts = Read(folder, book);
            parts[part] = notes;
            ReadAlongFiles.Write(PathOf(folder, book), new KeptNotes(Version, parts));
            RemoveOldest(folder);
        }
    }

    private static Dictionary<int, RecapNote> Read(string folder, string book) =>
        ReadAlongFiles.Read<KeptNotes>(PathOf(folder, book)) is { Parts: { } parts } kept && kept.Version == Version ? parts : [];

    private static string PathOf(string folder, string book) => Path.Combine(folder, book + Ending);

    private static void RemoveOldest(string folder)
    {
        foreach (var old in new DirectoryInfo(folder).EnumerateFiles("*" + Ending).OrderByDescending(file => file.LastWriteTimeUtc).Skip(MostBooks).ToList())
        {
            try
            {
                old.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed record KeptNotes(string? Version, Dictionary<int, RecapNote>? Parts);

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        private SemaphoreSlim? _turn = turn;

        public void Dispose() => Interlocked.Exchange(ref _turn, null)?.Release();
    }
}
