using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public sealed record ComicTextFile(Guid Id, string Path, long Bytes, ComicTextRead? Read)
{
    public const int MostAttempts = 3;

    private ComicTextRead? Current => Read is { Version: ComicTextStore.Version } read && read.FileBytes == Bytes ? read : null;

    public bool IsReady => Current is { Pages: > 0 } read && read.PagesRead >= read.Pages;
    public int Attempts => Current?.Attempts ?? 0;
    public bool CanBeTried => !IsReady && Attempts < MostAttempts;
}

public sealed record ComicTextIssue(Guid Id, IReadOnlyList<ComicTextFile> Files)
{
    public bool IsReady => Files.Any(file => file.IsReady);
    public bool NeedsReading => !IsReady && Files.Any(file => file.CanBeTried);
    public bool CouldNotBeRead => !IsReady && !NeedsReading;
}

public sealed record ComicTextLibrary(Guid Id, string Name, bool ReadsAhead);

public interface IComicTextRepository
{
    Task<List<ComicTextLibrary>> ListLibrariesAsync(CancellationToken cancellationToken = default);
    Task<ComicTextLibrary?> FindLibraryAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<List<ComicTextIssue>> ListAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task SaveAsync(ComicTextRead read, long? fileBytes = null, CancellationToken cancellationToken = default);
    Task ForgetAttemptsAsync(Guid libraryId, CancellationToken cancellationToken = default);
}
