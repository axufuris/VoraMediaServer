using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ViewModels;
using Vora.Application.Logging;
using Vora.Application.ModelFiles;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Updates;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.ReadAlong;

public enum ReadAlongRequestOutcome
{
    Queued = 0,
    NotFound = 1,
    TurnedOff = 2,
    TurnedOffForLibrary = 3
}

public interface IReadAlongManager
{
    Task<bool> SaveSettingsAsync(bool isOn, string? model, CancellationToken cancellationToken = default);
    Task<int> QueueMissingAsync(CancellationToken cancellationToken = default);
    Task<ReadAlongRequestOutcome> RequestAsync(Guid ebookId, Guid audiobookId, CancellationToken cancellationToken = default);
    Task<int> RetryFailedAsync(CancellationToken cancellationToken = default);
    Task MakeAsync(Guid ebookId, Guid audiobookId, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task DescribeAsync(BookDetailsVM book, bool isAdmin, CancellationToken cancellationToken = default);
    Task<ReadAlongMap?> FindMapAsync(Guid ebookId, Guid fileId, Guid audiobookId, CancellationToken cancellationToken = default);
    Task<ReadAlongOverviewVM> GetOverviewAsync(CancellationToken cancellationToken = default);
    bool RemoveModel(string modelId);
    Task<int?> RemoveFilesBesideBooksAsync(Guid libraryId, CancellationToken cancellationToken = default);
}

public sealed class ReadAlongManager(
    IReadAlongRepository pairs,
    IBookRepository books,
    IEbookOpener opener,
    IReadAlongMaker maker,
    IReadAlongStore store,
    ISpeechReader speech,
    IModelFileStore models,
    IReadAlongMeter meter,
    ITaskQueueManager tasks,
    IServerActivity activity,
    ISystemSettingsRepository settings,
    IAdminNotificationManager notices,
    IClientNotifier notifier,
    IOptions<StoragePathsOptions> paths,
    TimeProvider clock,
    ILogger<ReadAlongManager> logger) : IReadAlongManager
{
    public const int MostAttempts = 3;
    public const double LeastForAMatch = 0.25;
    private const int LongestError = 500;
    private const int MostProblems = 200;

    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromSeconds(30);

    private string ReadAlongFolder => StorageRoots.ReadAlong(paths.Value);
    private string ModelsFolder => StorageRoots.Models(paths.Value);

    public async Task<bool> SaveSettingsAsync(bool isOn, string? model, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrEmpty(model) && SpeechModels.All.All(known => known.Id != model)) return false;

        var current = await settings.GetSettingsForUpdateAsync();
        var turnedOn = isOn && !current.EnableReadAlong;
        current.EnableReadAlong = isOn;
        if (!string.IsNullOrEmpty(model)) current.ReadAlongModel = model;
        await settings.SaveChangesAsync();
        if (turnedOn) tasks.QueueFindReadAlong();
        return true;
    }

    public async Task<int> QueueMissingAsync(CancellationToken cancellationToken = default)
    {
        if (!(await settings.GetSettingsAsync()).EnableReadAlong) return 0;

        var missing = (await pairs.ListAsync(cancellationToken: cancellationToken)).Where(NeedsMaking).ToList();
        foreach (var pair in missing) tasks.QueueMakeReadAlong(pair.EbookId, pair.AudiobookId, pair.Title);
        return missing.Count;
    }

    internal static bool NeedsMaking(ReadAlongPair pair)
    {
        if (!pair.IsAllowed) return false;
        if (pair.Asset is not { } made) return !pair.IsAbridged;
        if (pair.HasChanged || made.MapVersion != ReadAlongMap.CurrentVersion) return true;
        return made.Status switch
        {
            ReadAlongStatus.Ready => pair.SaveBesideBook && !made.IsBesideBook && made.LastError == null,
            ReadAlongStatus.NoMatch => false,
            _ => made.Attempts < MostAttempts
        };
    }

    public async Task<ReadAlongRequestOutcome> RequestAsync(Guid ebookId, Guid audiobookId, CancellationToken cancellationToken = default)
    {
        if (await pairs.FindAsync(ebookId, audiobookId, cancellationToken) is not { } pair) return ReadAlongRequestOutcome.NotFound;
        if (!(await settings.GetSettingsAsync()).EnableReadAlong) return ReadAlongRequestOutcome.TurnedOff;
        if (!pair.IsAllowed) return ReadAlongRequestOutcome.TurnedOffForLibrary;

        await pairs.ForgetAttemptsAsync(ebookId, audiobookId, cancellationToken);
        tasks.QueueMakeReadAlong(ebookId, audiobookId, pair.Title);
        return ReadAlongRequestOutcome.Queued;
    }

    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken = default)
    {
        await pairs.ForgetAttemptsAsync(cancellationToken: cancellationToken);
        return await QueueMissingAsync(cancellationToken);
    }

    public async Task MakeAsync(Guid ebookId, Guid audiobookId, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await IsWantedAsync(ebookId, audiobookId, cancellationToken)
                || await pairs.FindAsync(ebookId, audiobookId, cancellationToken) is not { } pair) return;

            meter.Report(ebookId, audiobookId, 0);
            await TellAsync(ebookId, audiobookId);
            await MakeAsync(pair, progress, cancellationToken);
        }
        finally
        {
            meter.Clear(ebookId, audiobookId);
        }
        await TellAsync(ebookId, audiobookId);
    }

    private async Task MakeAsync(ReadAlongPair pair, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        using var inBook = logger.BeginScope(new LogSubject { Item = pair.Title, ItemId = pair.EbookId, Job = ReadingJobs.ReadAlong });
        var asset = pair.Asset ?? new ReadAlongAsset { EbookId = pair.EbookId, AudiobookId = pair.AudiobookId };
        if (pair.HasChanged) asset.Attempts = 0;
        asset.BookBytes = pair.BookBytes;
        asset.AudioBytes = pair.AudioBytes;
        asset.MapVersion = ReadAlongMap.CurrentVersion;

        using var turnedOff = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var opening = await opener.FindReadableFileAsync(pair.EbookId, cancellationToken);
            var ebook = (await books.GetFilesAsync(pair.EbookId, cancellationToken)).FirstOrDefault(file => file.Id == opening.FileId);
            if (ebook is null) throw new BooksNotThereException(opening.WhyNot ?? EbookOpener.FileIsGone);
            var audio = await books.GetFilesAsync(pair.AudiobookId, cancellationToken);
            if (audio.Count == 0 || audio.Any(file => !File.Exists(file.Path))) throw new BooksNotThereException("The audiobook's files can't be found. They may have been moved or their drive may be offline.");

            asset.BookFingerprint = await Task.Run(() => BookFingerprint.Of(ebook.Path), cancellationToken);
            asset.AudioFingerprint = await Task.Run(() => BookFingerprint.Of(audio), cancellationToken);
            await pairs.SaveAsync(asset, cancellationToken);

            var request = new ReadAlongRequest(ebook.Path, audio, StorageRoots.ConvertedBooks(paths.Value), ReadAlongFolder, ModelsFolder, (await settings.GetSettingsAsync()).ReadAlongModel)
            {
                BeforeListening = () => WaitForQuietAsync(pair, progress, turnedOff)
            };
            var shown = new Relay(step => Show(pair, step, progress));
            var map = await Task.Run(() => maker.MakeAsync(request, shown, turnedOff.Token), turnedOff.Token);

            asset.Status = map.TextCovered < LeastForAMatch ? ReadAlongStatus.NoMatch : ReadAlongStatus.Ready;
            asset.Coverage = map.TextCovered;
            asset.Model = map.Model;
            asset.Attempts = 0;
            asset.LastError = null;
            asset.IsBesideBook = false;
            if (pair.SaveBesideBook && asset.Status == ReadAlongStatus.Ready) SaveBeside(asset, ebook.Path, map);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Stopped getting read-along ready for {Book}, because it was turned off.", pair.Title);
            return;
        }
        catch (Exception ex) when (ex is ModelFileException)
        {
            logger.LogError(ex, "Could not get the speech model for {Book}.", pair.Title);
            Fail(asset, ex.Message, countsAsAttempt: false);
            await notices.RaiseAsync(AdminNotificationSeverity.Warning, "Read-along needs its speech model", ex.Message, JsonSerializer.Serialize(new { kind = "read-along-model" }), deduplicateByContext: true);
        }
        catch (Exception ex) when (ex is BooksNotThereException or BookFileException or SpeechReaderException)
        {
            logger.LogWarning(ex, "Could not get read-along ready for {Book}.", pair.Title);
            Fail(asset, ex.Message, countsAsAttempt: speech.IsAvailable && ex is not BooksNotThereException);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Could not get read-along ready for {Book}.", pair.Title);
            Fail(asset, "A file could not be read or written. The server's log says which one.", countsAsAttempt: true);
        }
        asset.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await pairs.SaveAsync(asset, cancellationToken);
    }

    private static void Fail(ReadAlongAsset asset, string reason, bool countsAsAttempt)
    {
        asset.Status = ReadAlongStatus.Failed;
        asset.LastError = reason.Length <= LongestError ? reason : reason[..LongestError];
        if (countsAsAttempt) asset.Attempts++;
    }

    private void SaveBeside(ReadAlongAsset asset, string ebookPath, ReadAlongMap map)
    {
        try
        {
            store.SaveBeside(ebookPath, map);
            asset.IsBesideBook = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the read-along file beside {Path}.", ebookPath);
            asset.LastError = "Vora can't write in this book's folder, so its read-along file is kept in Vora's own folder.";
        }
    }

    private async Task<bool> IsWantedAsync(Guid ebookId, Guid audiobookId, CancellationToken cancellationToken) =>
        (await settings.GetSettingsAsync()).EnableReadAlong && await pairs.FindAsync(ebookId, audiobookId, cancellationToken) is { IsAllowed: true };

    private async Task WaitForQuietAsync(ReadAlongPair pair, ITaskProgressReporter progress, CancellationTokenSource stop)
    {
        while (true)
        {
            if (!await IsWantedAsync(pair.EbookId, pair.AudiobookId, stop.Token)) await stop.CancelAsync();
            stop.Token.ThrowIfCancellationRequested();
            if (!await activity.IsAnyonePlayingAsync()) return;

            progress.Report("Waiting while someone is watching");
            await Task.Delay(LookAgainAfter, clock, stop.Token);
        }
    }

    private void Show(ReadAlongPair pair, ReadAlongProgress step, ITaskProgressReporter progress)
    {
        switch (step.Step)
        {
            case ReadAlongStep.GettingModel:
                progress.Report($"Getting the speech model: {step.Done:P0}");
                break;
            case ReadAlongStep.Listening:
                meter.Report(pair.EbookId, pair.AudiobookId, step.Done);
                progress.Report($"Listening: {step.Done:P0}");
                break;
            case ReadAlongStep.Matching:
                progress.Report("Matching the words");
                break;
        }
    }

    private async Task TellAsync(Guid ebookId, Guid audiobookId)
    {
        await notifier.NotifyMediaItemUpdatedAsync(ebookId);
        await notifier.NotifyMediaItemUpdatedAsync(audiobookId);
    }

    public async Task DescribeAsync(BookDetailsVM book, bool isAdmin, CancellationToken cancellationToken = default)
    {
        if (book.OtherEditions.All(edition => edition.Format == book.Format)) return;

        var isOn = (await settings.GetSettingsAsync()).EnableReadAlong;
        foreach (var pair in await pairs.ListAsync(book.Id, cancellationToken))
        {
            var otherId = pair.EbookId == book.Id ? pair.AudiobookId : pair.EbookId;
            if (book.OtherEditions.FirstOrDefault(edition => edition.Id == otherId) is not { } edition) continue;

            var state = Describe(pair);
            if (!isAdmin && state.Status is not (ReadAlongStatus.Ready or ReadAlongStatus.Waiting or ReadAlongStatus.Making)) continue;
            if (isAdmin)
            {
                state.Error = pair.Asset?.LastError;
                state.CanBeMade = isOn && pair.IsAllowed;
                state.IsOffForLibrary = isOn && !pair.IsAllowed;
            }
            edition.ReadAlong = state;
        }
    }

    private BookReadAlongVM Describe(ReadAlongPair pair)
    {
        var made = pair.Asset is { } asset && asset.MapVersion == ReadAlongMap.CurrentVersion && !pair.HasChanged ? asset : null;
        var status = made?.Status ?? ReadAlongStatus.NotMade;
        if (status != ReadAlongStatus.Ready && tasks.IsReadAlongRunning(pair.EbookId, pair.AudiobookId) is { } isRunning)
        {
            status = isRunning ? ReadAlongStatus.Making : ReadAlongStatus.Waiting;
        }
        return new BookReadAlongVM
        {
            Status = status,
            Progress = status == ReadAlongStatus.Making ? meter.Read(pair.EbookId, pair.AudiobookId) : null,
            Coverage = status is ReadAlongStatus.Ready or ReadAlongStatus.NoMatch ? made?.Coverage : null,
            MayBeAnotherEdition = status is ReadAlongStatus.Ready or ReadAlongStatus.NoMatch && made?.Coverage < ReadAlongMap.LeastCovered
        };
    }

    public async Task<ReadAlongMap?> FindMapAsync(Guid ebookId, Guid fileId, Guid audiobookId, CancellationToken cancellationToken = default)
    {
        if (await pairs.FindAsync(ebookId, audiobookId, cancellationToken) is not { HasChanged: false, Asset: { Status: ReadAlongStatus.Ready, AudioFingerprint: { } audio } made }
            || (await books.GetFilesAsync(ebookId, cancellationToken)).FirstOrDefault(file => file.Id == fileId) is not { } ebook) return null;
        using var inBook = logger.BeginScope(new LogSubject { Item = Path.GetFileName(ebook.Path), ItemId = ebookId, Job = ReadingJobs.ReadAlong });
        try
        {
            return await Task.Run(() => BookFingerprint.Of(ebook.Path) is var book && book == made.BookFingerprint ? store.Find(ebook.Path, book, audio, ReadAlongFolder) : null, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read the read-along of {Path}.", ebook.Path);
            return null;
        }
    }

    public async Task<ReadAlongOverviewVM> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var current = await settings.GetSettingsAsync();
        var all = (await pairs.ListAsync(cancellationToken: cancellationToken)).Select(pair => (Pair: pair, State: Describe(pair))).ToList();
        int Count(ReadAlongStatus status) => all.Count(book => book.State.Status == status);

        return new ReadAlongOverviewVM
        {
            IsOn = current.EnableReadAlong,
            CanListen = speech.IsAvailable,
            Model = SpeechModels.Find(current.ReadAlongModel).Id,
            ModelsFolder = ModelsFolder,
            Models = SpeechModels.All.Select(model => new SpeechModelVM
            {
                Id = model.Id,
                FileName = model.FileName,
                SizeBytes = model.SizeBytes,
                Sha256 = model.Sha256,
                Address = model.Address.ToString(),
                IsDownloaded = models.IsReady(model, ModelsFolder)
            }).ToList(),
            Books = all.Count,
            Ready = Count(ReadAlongStatus.Ready),
            Waiting = Count(ReadAlongStatus.Waiting) + Count(ReadAlongStatus.Making),
            Failed = Count(ReadAlongStatus.Failed),
            Problems = all
                .Where(book => book.State.Status is ReadAlongStatus.Failed or ReadAlongStatus.NoMatch || book.State.MayBeAnotherEdition || book.Pair.Asset?.LastError != null)
                .OrderBy(book => book.Pair.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(MostProblems)
                .Select(book => new ReadAlongProblemVM
                {
                    EbookId = book.Pair.EbookId,
                    AudiobookId = book.Pair.AudiobookId,
                    Title = book.Pair.Title,
                    Narrators = book.Pair.Narrators,
                    Status = book.State.Status,
                    Coverage = book.State.Coverage,
                    Error = book.Pair.Asset?.LastError
                })
                .ToList()
        };
    }

    public bool RemoveModel(string modelId) =>
        SpeechModels.All.FirstOrDefault(model => model.Id == modelId) is { } known && models.Remove(known, ModelsFolder);

    public async Task<int?> RemoveFilesBesideBooksAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await pairs.GetEbookPathsAsync(libraryId, cancellationToken) is not { } files) return null;

        var removed = 0;
        foreach (var path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (store.RemoveBeside(path)) removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not remove the read-along file beside {Path}.", path);
            }
        }
        await pairs.ForgetFilesBesideBooksAsync(libraryId, cancellationToken);
        logger.LogInformation("Removed {Count} read-along file(s) from the folders of a library.", removed);
        return removed;
    }

    private sealed class BooksNotThereException(string message) : Exception(message);

    private sealed class Relay(Action<ReadAlongProgress> report) : IProgress<ReadAlongProgress>
    {
        public void Report(ReadAlongProgress value) => report(value);
    }
}
