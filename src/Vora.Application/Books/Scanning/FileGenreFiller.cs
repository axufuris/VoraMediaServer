using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Logging;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Scanning;

public sealed record TitleAwaitingGenres(Guid Id, string FilePath);

public interface IFileGenreRepository
{
    Task<List<TitleAwaitingGenres>> GetAwaitingAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyDictionary<Guid, IReadOnlyList<string>> genres, CancellationToken cancellationToken = default);
}

public interface IFileGenreFiller
{
    Task FillAsync(Guid libraryId, Func<string, CancellationToken, Task<IReadOnlyList<string>?>> read, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
}

public sealed class FileGenreFiller(IFileGenreRepository titles, ILogger<FileGenreFiller> logger) : IFileGenreFiller
{
    private const int FilesReadAtOnce = 4;
    private const int SavedAtOnce = 200;

    public async Task FillAsync(Guid libraryId, Func<string, CancellationToken, Task<IReadOnlyList<string>?>> read, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { LibraryId = libraryId, Job = ReadingJobs.Genres });
        var awaiting = await titles.GetAwaitingAsync(libraryId, cancellationToken);
        int done = 0, filled = 0;
        foreach (var batch in awaiting.Chunk(SavedAtOnce))
        {
            progress.Report($"Reading genres… ({done + 1}/{awaiting.Count})");
            var found = new ConcurrentDictionary<Guid, IReadOnlyList<string>>();
            await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = FilesReadAtOnce, CancellationToken = cancellationToken }, async (title, ct) =>
            {
                using var inTitle = logger.BeginScope(new LogSubject { Item = Path.GetFileName(title.FilePath), ItemId = title.Id });
                try
                {
                    if (File.Exists(title.FilePath) && await read(title.FilePath, ct) is { } genres) found[title.Id] = genres;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Could not read the genres in {FilePath}; the next scan tries again.", title.FilePath);
                }
            });
            if (!found.IsEmpty) await titles.SaveAsync(found, cancellationToken);
            done += batch.Length;
            filled += found.Values.Count(genres => genres.Count > 0);
        }
        if (awaiting.Count > 0) logger.LogInformation("Looked for genres in the files of {Titles} titles scanned earlier and found some for {Filled}.", awaiting.Count, filled);
    }
}
