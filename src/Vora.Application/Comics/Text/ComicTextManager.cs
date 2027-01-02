using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Files;
using Vora.Application.Comics.Pdf;
using Vora.Application.Logging;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Updates;
using Vora.Plugins.Interfaces;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public enum ComicTextRequestOutcome
{
    Queued = 0,
    NotFound = 1,
    FilesMissing = 2
}

public sealed record ComicTextCoverageVM
{
    public int Total { get; init; }
    public int Ready { get; init; }
    public int CouldNotBeRead { get; init; }
    public bool IsWaiting { get; init; }
    public bool IsRunning { get; init; }
    public bool HasFiles { get; init; }
}

public interface IComicTextManager
{
    Task QueueWantedAsync(CancellationToken cancellationToken = default);
    Task QueueIfWantedAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<ComicTextRequestOutcome> RequestAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task ReadLibraryAsync(Guid libraryId, bool asked, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<ComicTextCoverageVM?> GetCoverageAsync(Guid libraryId, CancellationToken cancellationToken = default);
}

public sealed class ComicTextManager(
    IComicTextRepository comics,
    IComicTexts texts,
    IPdfPages pdf,
    IAvifDecoder avif,
    ITaskQueueManager tasks,
    IServerActivity activity,
    IOptions<StoragePathsOptions> paths,
    TimeProvider clock,
    ILoggerFactory loggers) : IComicTextManager
{
    private const int LongestError = 500;
    private const string NothingToRead = "None of its pages could be read.";
    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromSeconds(30);

    private readonly ILogger<ComicTextManager> _logger = loggers.CreateLogger<ComicTextManager>();

    public async Task QueueWantedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var library in await comics.ListLibrariesAsync(cancellationToken))
        {
            if (library.ReadsAhead) tasks.QueueReadComicText(library.Id, library.Name);
        }
    }

    public async Task QueueIfWantedAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await IsWantedAsync(libraryId, asked: false, cancellationToken)) tasks.QueueReadComicText(libraryId);
    }

    public async Task<ComicTextRequestOutcome> RequestAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await comics.FindLibraryAsync(libraryId, cancellationToken) is not { } library) return ComicTextRequestOutcome.NotFound;
        if (!texts.AreOffered) return ComicTextRequestOutcome.FilesMissing;

        await comics.ForgetAttemptsAsync(libraryId, cancellationToken);
        tasks.QueueReadComicText(libraryId, library.Name, asked: true);
        return ComicTextRequestOutcome.Queued;
    }

    public async Task<ComicTextCoverageVM?> GetCoverageAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await comics.FindLibraryAsync(libraryId, cancellationToken) is null) return null;

        var issues = await comics.ListAsync(libraryId, cancellationToken);
        var isRunning = tasks.IsComicTextRunning(libraryId);
        return new ComicTextCoverageVM
        {
            Total = issues.Count,
            Ready = issues.Count(issue => issue.IsReady),
            CouldNotBeRead = issues.Count(issue => issue.CouldNotBeRead),
            IsRunning = isRunning == true,
            IsWaiting = isRunning == false,
            HasFiles = texts.AreOffered
        };
    }

    public async Task ReadLibraryAsync(Guid libraryId, bool asked, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        if (!await IsWantedAsync(libraryId, asked, cancellationToken)) return;
        var due = (await comics.ListAsync(libraryId, cancellationToken)).Where(issue => issue.NeedsReading).ToList();
        if (due.Count == 0) return;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var pictures = new ComicTextPictures(Path.Combine(StorageRoots.ReadAlong(paths.Value), ComicTextPictures.FolderName), pdf, avif, loggers.CreateLogger<ComicPageCache>());
        var read = 0;
        try
        {
            for (var i = 0; i < due.Count; i++)
            {
                if (await ReadIssueAsync(due[i], pictures, new Turn(libraryId, asked, $"{i + 1} of {due.Count}", progress, stop))) read++;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Stopped reading the text of comics ahead of time, because it was turned off.");
        }
        _logger.LogInformation("Read the text of {Count} comic(s) ahead of time.", read);
    }

    private async Task<bool> ReadIssueAsync(ComicTextIssue issue, ComicTextPictures pictures, Turn turn)
    {
        foreach (var file in issue.Files.Where(file => file.CanBeTried && File.Exists(file.Path)))
        {
            using var inComic = _logger.BeginScope(new LogSubject { Item = Path.GetFileName(file.Path), ItemId = issue.Id, Job = ReadingJobs.Text });
            try
            {
                await WaitForQuietAsync(turn);
                await ReadFileAsync(file, pictures.Reader, turn);
                return true;
            }
            catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Could not read the text of {FilePath}: {Reason}", file.Path, ex.Message);
                await SaveAsync(file, null, file.Attempts + 1, ex is BookFileException ? ex.Message : ComicPageManager.CouldNotBeRead, turn.Stop.Token);
            }
            finally
            {
                pictures.Forget(file.Path);
            }
        }
        return false;
    }

    private async Task ReadFileAsync(ComicTextFile file, IComicReader reader, Turn turn)
    {
        var token = turn.Stop.Token;
        var pages = await reader.GetPagesAsync(file.Path, token);
        var wanted = ComicTexts.PagesWithText(pages);
        var before = await texts.GetProgressAsync(file.Path, pages, token);
        await SaveAsync(file, before, file.Attempts, null, token);

        var unreadable = 0;
        for (var i = 0; i < wanted.Count; i++)
        {
            await WaitForQuietAsync(turn);
            turn.Progress.Report($"{Path.GetFileNameWithoutExtension(file.Path)}, page {i + 1} of {wanted.Count} (comic {turn.Place})");
            try
            {
                await texts.ReadAheadAsync(file.Path, wanted[i], reader, token);
            }
            catch (BookFileException ex)
            {
                unreadable++;
                _logger.LogDebug("Left out page {Page} of {FilePath}: {Reason}", wanted[i] + 1, file.Path, ex.Message);
            }
        }
        if (unreadable == wanted.Count) throw new BookFileException(BookFileProblem.Damaged, NothingToRead);

        var after = await texts.GetProgressAsync(file.Path, pages, token);
        await SaveAsync(file, after with { PagesRead = Math.Min(after.Pages, after.PagesRead + unreadable) }, 0, null, token);
    }

    private Task SaveAsync(ComicTextFile file, ComicTextProgress? progress, int attempts, string? error, CancellationToken cancellationToken) =>
        comics.SaveAsync(new ComicTextRead
        {
            MediaPartId = file.Id,
            Fingerprint = progress?.Fingerprint ?? file.Read?.Fingerprint,
            Version = ComicTextStore.Version,
            PagesRead = progress?.PagesRead ?? 0,
            Pages = progress?.Pages ?? 0,
            Attempts = attempts,
            LastError = error is { Length: > LongestError } ? error[..LongestError] : error,
            UpdatedAt = clock.GetUtcNow().UtcDateTime
        }, file.Bytes, cancellationToken);

    private async Task<bool> IsWantedAsync(Guid libraryId, bool asked, CancellationToken cancellationToken) =>
        texts.AreOffered && await comics.FindLibraryAsync(libraryId, cancellationToken) is { } library && (asked || library.ReadsAhead);

    private async Task WaitForQuietAsync(Turn turn)
    {
        while (true)
        {
            if (!await IsWantedAsync(turn.LibraryId, turn.Asked, turn.Stop.Token)) await turn.Stop.CancelAsync();
            turn.Stop.Token.ThrowIfCancellationRequested();

            if (tasks.IsDoingOtherWork()) turn.Progress.Report("Waiting for other tasks to finish");
            else if (await activity.IsAnyonePlayingAsync()) turn.Progress.Report("Waiting while someone is watching");
            else return;
            await Task.Delay(LookAgainAfter, clock, turn.Stop.Token);
        }
    }

    private sealed record Turn(Guid LibraryId, bool Asked, string Place, ITaskProgressReporter Progress, CancellationTokenSource Stop);
}
