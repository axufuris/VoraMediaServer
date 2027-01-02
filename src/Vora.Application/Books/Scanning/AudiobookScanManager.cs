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

public interface IAudiobookScanManager
{
    Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<BookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
}

public sealed class AudiobookScanManager(
    ILibraryRepository libraries,
    ISystemSettingsRepository settings,
    IBookScanRepository books,
    IMediaRepository media,
    ISeriesMultiAudioCanvases canvases,
    IAudiobookReader reader,
    IClientNotifier notifier,
    IBookArrivals arrivals,
    IFileGenreFiller genres,
    IReadingRulesHistory rules,
    ILogger<AudiobookScanManager> logger) : IAudiobookScanManager
{
    private const int FilesReadAtOnce = 4;
    private const int FilesReadAgainAtOnce = 2;


    private sealed record ScanTarget(string Name, LibraryType Type, List<string> Folders, string? Pattern, List<string> Exclude);

    public async Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return BookScanResult.Nothing;

        var folders = target.Folders.Where(LibraryFolders.CanOpen).ToList();
        var units = folders.SelectMany(root => AudiobookFolders.Group(root, AudioFilesIn(root, root, target))).ToList();
        var result = await ScanAsync(libraryId, target, folders, units, force, progress, cancellationToken);
        await genres.FillAsync(libraryId, (path, _) => Task.FromResult<IReadOnlyList<string>?>(reader.ReadGenres(path)), progress, cancellationToken);
        return result;
    }

    public async Task<BookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return BookScanResult.Nothing;
        if (target.Folders.Where(folder => LibraryFolders.Contains(folder, filePath)).MaxBy(folder => folder.Length) is not { } root || !LibraryFolders.CanOpen(root))
        {
            return BookScanResult.Nothing;
        }

        var folder = AudiobookFolders.BookFolder(root, filePath);
        var files = Directory.Exists(folder)
            ? AudioFilesIn(root, folder, target).Where(file => string.Equals(AudiobookFolders.BookFolder(root, file), folder, StringComparison.Ordinal))
            : [];
        return await ScanAsync(libraryId, target, [folder], AudiobookFolders.Group(root, files), force: false, new NullTaskProgressReporter(), cancellationToken);
    }

    private async Task<ScanTarget?> GetTargetAsync(Guid libraryId)
    {
        var library = await libraries.GetProjectedByIdAsync(libraryId, l => new { l.Name, l.Type, l.FolderPaths, l.ScannerRegex, l.ExcludeFilters });
        if (library is not { Type: LibraryType.Audiobook }) return null;
        var ignored = (await settings.GetSettingsAsync()).ScanIgnoredFolders;
        return new ScanTarget(library.Name, library.Type, library.FolderPaths, library.ScannerRegex, LibraryFileFilter.Combine(library.ExcludeFilters, ignored));
    }

    private IEnumerable<string> AudioFilesIn(string root, string folder, ScanTarget target) =>
        ResilientDirectory.EnumerateFiles(folder, (skipped, ex) => logger.LogWarning(ex, "Could not read {Folder} in audiobook library {Library}; skipping it.", skipped, target.Name))
            .Where(file => LibraryMediaFiles.IsBookFile(root, file, target.Type, target.Exclude));

    private async Task<BookScanResult> ScanAsync(
        Guid libraryId, ScanTarget target, IReadOnlyList<string> reachable, List<AudiobookUnit> units, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { Library = target.Name, LibraryId = libraryId, Job = ReadingJobs.Scan });
        var hidden = await HiddenBookFiles.LeaveOutAsync(media, canvases, (await books.GetKnownFilesAsync(libraryId)).Select(file => file.FilePath), target.Folders, cancellationToken);
        var known = await books.GetKnownFilesAsync(libraryId);
        var bookOf = known.GroupBy(file => file.FilePath, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().BookId, StringComparer.Ordinal);
        var due = force ? units : WithChanges(units, known, await rules.InUseSinceAsync(ReadingRules.Books));
        var sharedFolders = units.GroupBy(unit => unit.Folder, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        var knownPaths = known.Select(file => file.FilePath).ToHashSet(StringComparer.Ordinal);
        var atOnce = due.Exists(unit => !unit.Files.All(knownPaths.Contains)) ? FilesReadAtOnce : FilesReadAgainAtOnce;
        int added = 0, updated = 0, failed = 0, done = 0;
        var changed = new ConcurrentBag<Guid>();
        using var saving = new SemaphoreSlim(1, 1);

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = atOnce, CancellationToken = cancellationToken }, async (unit, ct) =>
        {
            using var inBook = logger.BeginScope(new LogSubject { Item = unit.Label, ItemId = unit.Files.Select(file => bookOf.TryGetValue(file, out var id) ? id : (Guid?)null).FirstOrDefault(id => id != null) });
            progress.Report($"Reading {unit.Label}… ({Volatile.Read(ref done) + 1}/{due.Count})");
            try
            {
                if (await reader.ReadAsync(libraryId, unit, sharedFolders.Contains(unit.Folder), target.Pattern, ct) is not { } record)
                {
                    Interlocked.Increment(ref failed);
                    return;
                }

                await saving.WaitAsync(ct);
                try
                {
                    var saved = await books.SaveAsync(record, ct);
                    changed.Add(saved.Id);
                    if (saved.IsNew) added++;
                    else updated++;
                }
                finally
                {
                    saving.Release();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref failed);
                logger.LogError(ex, "Could not add the audiobook in {Folder}.", unit.Folder);
            }
            finally
            {
                Interlocked.Increment(ref done);
            }
        });

        var missing = hidden.Count + await RemoveMissingFilesAsync(libraryId, reachable, cancellationToken);
        var result = new BookScanResult(added, updated, missing, failed, changed.ToList());
        if (result.ChangedAnything) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        await arrivals.ArrivedAsync(libraryId, result.ChangedBookIds, cancellationToken);

        logger.LogInformation(
            "Scanned audiobook library {Library}: {Books} books on disk, {Added} added, {Updated} updated, {Missing} files gone, {Failed} could not be read.",
            target.Name, units.Count, added, updated, missing, failed);
        return result;
    }

    internal static List<AudiobookUnit> WithChanges(List<AudiobookUnit> units, List<KnownBookFile> known, DateTime readThisWaySince)
    {
        var byPath = known.ToLookup(file => file.FilePath, StringComparer.Ordinal);
        var onDisk = units.SelectMany(unit => unit.Files).ToHashSet(StringComparer.Ordinal);
        var ofBook = known.ToLookup(file => file.BookId);

        return units.Where(unit =>
        {
            var owners = unit.Files.Select(file => byPath[file].FirstOrDefault()).ToList();
            if (owners.Any(owner => owner?.LastAnalyzedAt is not { } analyzed || analyzed < readThisWaySince)) return true;
            if (owners.Select(owner => owner?.BookId).Distinct().Count() != 1) return true;
            if (owners.Any(owner => owner != null && LinkedFiles.SizeOnDisk(owner.FilePath) is { } size && size != owner.SizeBytes)) return true;

            var mine = unit.Files.ToHashSet(StringComparer.Ordinal);
            return owners[0] is { } book && ofBook[book.BookId].Any(file => !mine.Contains(file.FilePath) && (onDisk.Contains(file.FilePath) || !File.Exists(file.FilePath)));
        }).ToList();
    }

    private async Task<int> RemoveMissingFilesAsync(Guid libraryId, IReadOnlyList<string> reachable, CancellationToken cancellationToken)
    {
        var gone = (await books.GetKnownFilesAsync(libraryId))
            .Select(file => file.FilePath)
            .Where(path => reachable.Any(folder => LibraryFolders.Contains(folder, path)) && !File.Exists(path))
            .ToList();

        foreach (var path in gone)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await media.MarkMediaMissingByFilePathAsync(path, canvases);
        }
        return gone.Count;
    }
}
