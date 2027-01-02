using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.Scanning;

public interface IEbookScanManager
{
    Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<BookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
}

public sealed class EbookScanManager(
    ILibraryRepository libraries,
    ISystemSettingsRepository settings,
    IBookScanRepository books,
    IMediaRepository media,
    ISeriesMultiAudioCanvases canvases,
    IEbookReader reader,
    IClientNotifier notifier,
    IBookArrivals arrivals,
    IFileGenreFiller genres,
    IReadingRulesHistory rules,
    ILogger<EbookScanManager> logger) : IEbookScanManager
{
    private const int FilesReadAtOnce = 4;
    private const int FilesReadAgainAtOnce = 2;

    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(1);

    private sealed record ScanTarget(string Name, LibraryType Type, List<string> Folders, string? Pattern, List<string> Exclude);

    public async Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return BookScanResult.Nothing;

        var folders = target.Folders.Where(LibraryFolders.CanOpen).ToList();
        var files = folders.SelectMany(root => WithNeighbours(root, BookFilesIn(root, root, target, everyFolder: true))).ToList();
        var result = await ScanAsync(libraryId, target, files, path => folders.Any(folder => LibraryFolders.Contains(folder, path)), force, progress, cancellationToken);

        var onDisk = files.DistinctBy(file => file.Path).ToDictionary(file => file.Path, StringComparer.Ordinal);
        await genres.FillAsync(libraryId, (path, _) => Task.FromResult(onDisk.TryGetValue(path, out var file) ? reader.ReadGenres(file) : null), progress, cancellationToken);
        return result;
    }

    public async Task<BookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return BookScanResult.Nothing;
        if (target.Folders.Where(folder => LibraryFolders.Contains(folder, filePath)).MaxBy(folder => folder.Length) is not { } root || !LibraryFolders.CanOpen(root))
        {
            return BookScanResult.Nothing;
        }

        var folder = Path.GetDirectoryName(filePath) ?? root;
        var files = Directory.Exists(folder) ? WithNeighbours(root, BookFilesIn(root, folder, target, everyFolder: false)) : [];
        return await ScanAsync(libraryId, target, files, path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.Ordinal), force: false, new NullTaskProgressReporter(), cancellationToken);
    }

    private async Task<ScanTarget?> GetTargetAsync(Guid libraryId)
    {
        var library = await libraries.GetProjectedByIdAsync(libraryId, l => new { l.Name, l.Type, l.FolderPaths, l.ScannerRegex, l.ExcludeFilters });
        if (library is not { Type: LibraryType.EBook }) return null;
        var ignored = (await settings.GetSettingsAsync()).ScanIgnoredFolders;
        return new ScanTarget(library.Name, library.Type, library.FolderPaths, library.ScannerRegex, LibraryFileFilter.Combine(library.ExcludeFilters, ignored));
    }

    private List<string> BookFilesIn(string root, string folder, ScanTarget target, bool everyFolder)
    {
        var found = everyFolder
            ? ResilientDirectory.EnumerateFiles(folder, (skipped, ex) => logger.LogWarning(ex, "Could not read {Folder} in ebook library {Library}; skipping it.", skipped, target.Name))
            : Directory.EnumerateFiles(folder);
        return found
            .Where(file => LibraryMediaFiles.IsBookFile(root, file, target.Type, target.Exclude))
            .ToList();
    }

    internal static List<EbookFile> WithNeighbours(string root, IReadOnlyList<string> paths) =>
        paths
            .GroupBy(path => Path.GetDirectoryName(path) ?? root, StringComparer.Ordinal)
            .SelectMany(folder =>
            {
                var shares = folder.Select(path => BookNames.Key(EbookPathNames.Stem(path))).Distinct().Count() > 1;
                return folder.OrderBy(EbookFormats.Rank).ThenBy(path => path, StringComparer.Ordinal).Select(path => new EbookFile(root, path, shares));
            })
            .ToList();

    private async Task<BookScanResult> ScanAsync(
        Guid libraryId, ScanTarget target, IReadOnlyList<EbookFile> files, Func<string, bool> covers, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { Library = target.Name, LibraryId = libraryId, Job = ReadingJobs.Scan });
        var hidden = await HiddenBookFiles.LeaveOutAsync(media, canvases, (await books.GetKnownFilesAsync(libraryId)).Select(file => file.FilePath), target.Folders, cancellationToken);
        var known = (await books.GetKnownFilesAsync(libraryId)).GroupBy(f => f.FilePath, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var refused = (await books.GetUnreadableFilesAsync(libraryId, cancellationToken)).ToDictionary(f => f.FilePath, StringComparer.Ordinal);
        var readThisWaySince = await rules.InUseSinceAsync(ReadingRules.Books);
        var due = force ? files : files.Where(file => IsDue(file, known.GetValueOrDefault(file.Path), refused.GetValueOrDefault(file.Path), readThisWaySince)).ToList();

        var atOnce = due.Any(file => !known.ContainsKey(file.Path)) ? FilesReadAtOnce : FilesReadAgainAtOnce;
        int added = 0, updated = 0, failed = 0, done = 0;
        var changed = new ConcurrentBag<Guid>();
        using var saving = new SemaphoreSlim(1, 1);

        foreach (var formats in due.GroupBy(file => EbookFormats.Rank(file.Path)).OrderBy(g => g.Key))
        {
            await Parallel.ForEachAsync(formats, new ParallelOptions { MaxDegreeOfParallelism = atOnce, CancellationToken = cancellationToken }, async (file, ct) =>
            {
                using var inFile = logger.BeginScope(new LogSubject { Item = Path.GetFileName(file.Path), ItemId = known.GetValueOrDefault(file.Path)?.BookId });
                progress.Report($"Reading {Path.GetFileName(file.Path)}… ({Volatile.Read(ref done) + 1}/{due.Count})");
                try
                {
                    var reading = await reader.ReadAsync(libraryId, file, target.Pattern, ct);
                    await saving.WaitAsync(ct);
                    try
                    {
                        if (reading.Record is { } record)
                        {
                            var saved = await books.SaveAsync(record, ct);
                            changed.Add(saved.Id);
                            if (saved.IsNew) added++;
                            else updated++;
                            if (refused.ContainsKey(file.Path)) await books.ForgetUnreadableFilesAsync(libraryId, [file.Path], ct);
                        }
                        else
                        {
                            failed++;
                            await RefuseAsync(libraryId, file, reading.WhyNot ?? "The file could not be read.", ct);
                        }
                    }
                    finally
                    {
                        saving.Release();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Interlocked.Increment(ref failed);
                    logger.LogError(ex, "Could not add the ebook {FilePath}.", file.Path);
                }
                finally
                {
                    Interlocked.Increment(ref done);
                }
            });
        }

        var missing = hidden.Count + await RemoveMissingFilesAsync(libraryId, covers, cancellationToken);
        var noLongerThere = refused.Keys.Where(path => covers(path) && !File.Exists(path)).ToList();
        if (noLongerThere.Count > 0) await books.ForgetUnreadableFilesAsync(libraryId, noLongerThere, cancellationToken);

        var result = new BookScanResult(added, updated, missing, failed, changed.Distinct().ToList());
        if (result.ChangedAnything) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        await arrivals.ArrivedAsync(libraryId, result.ChangedBookIds, cancellationToken);

        logger.LogInformation(
            "Scanned ebook library {Library}: {Files} files on disk, {Added} books added, {Updated} files updated, {Missing} files gone, {Failed} could not be read.",
            target.Name, files.Count, added, updated, missing, failed);
        return result;
    }

    private async Task RefuseAsync(Guid libraryId, EbookFile file, string reason, CancellationToken cancellationToken)
    {
        logger.LogWarning("Left {FilePath} out of its ebook library: {Reason}", file.Path, reason);
        await books.SaveUnreadableFileAsync(libraryId, new UnreadableBookFile(file.Path, LinkedFiles.SizeOnDisk(file.Path) ?? 0, File.GetLastWriteTimeUtc(file.Path), reason, DateTime.UtcNow), cancellationToken);
    }

    private static bool IsDue(EbookFile file, KnownBookFile? known, UnreadableBookFile? refused, DateTime readThisWaySince)
    {
        var size = LinkedFiles.SizeOnDisk(file.Path);
        var written = File.GetLastWriteTimeUtc(file.Path);
        if (refused != null) return refused.SizeBytes != (size ?? 0) || (refused.ModifiedAt - written).Duration() > SameMoment;
        if (known is not { LastAnalyzedAt: { } analyzed } || analyzed < readThisWaySince) return true;
        if (size != null && size != known.SizeBytes) return true;
        return WrittenSince(written, analyzed)
            || WrittenSince(File.GetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(file.Path) ?? file.Root, EbookReader.CalibreDetailsName)), analyzed);
    }

    private static bool WrittenSince(DateTime written, DateTime analyzed) => written > analyzed && written <= DateTime.UtcNow;

    private async Task<int> RemoveMissingFilesAsync(Guid libraryId, Func<string, bool> covers, CancellationToken cancellationToken)
    {
        var gone = (await books.GetKnownFilesAsync(libraryId)).Select(file => file.FilePath).Where(path => covers(path) && !File.Exists(path)).ToList();
        foreach (var path in gone)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await media.MarkMediaMissingByFilePathAsync(path, canvases);
        }
        return gone.Count;
    }
}
