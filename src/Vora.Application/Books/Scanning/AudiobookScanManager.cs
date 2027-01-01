using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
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
    Task<AudiobookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<AudiobookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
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
    ILogger<AudiobookScanManager> logger) : IAudiobookScanManager
{
    private const int FilesReadAtOnce = 4;

    private sealed record ScanTarget(string Name, LibraryType Type, List<string> Folders, string? Pattern, List<string> Exclude);

    public async Task<AudiobookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return AudiobookScanResult.Nothing;

        var folders = target.Folders.Where(LibraryFolders.CanOpen).ToList();
        var units = folders.SelectMany(root => AudiobookFolders.Group(root, AudioFilesIn(root, root, target))).ToList();
        return await ScanAsync(libraryId, target, folders, units, force, progress, cancellationToken);
    }

    public async Task<AudiobookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return AudiobookScanResult.Nothing;
        if (target.Folders.Where(folder => IsInside(folder, filePath)).MaxBy(folder => folder.Length) is not { } root || !LibraryFolders.CanOpen(root))
        {
            return AudiobookScanResult.Nothing;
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
            .Where(file => LibraryMediaFiles.IsSupportedFor(file, target.Type) && !LibraryFileFilter.IsExcluded(Path.GetRelativePath(root, file), target.Exclude));

    private async Task<AudiobookScanResult> ScanAsync(
        Guid libraryId, ScanTarget target, IReadOnlyList<string> reachable, List<AudiobookUnit> units, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        var known = await books.GetKnownFilesAsync(libraryId);
        var due = force ? units : WithChanges(units, known);
        var sharedFolders = units.GroupBy(unit => unit.Folder, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        int added = 0, updated = 0, failed = 0, done = 0;
        var changed = new ConcurrentBag<Guid>();
        using var saving = new SemaphoreSlim(1, 1);

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = FilesReadAtOnce, CancellationToken = cancellationToken }, async (unit, ct) =>
        {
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

        var missing = await RemoveMissingFilesAsync(libraryId, reachable, cancellationToken);
        var result = new AudiobookScanResult(added, updated, missing, failed, changed.ToList());
        if (result.ChangedAnything) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        await arrivals.ArrivedAsync(libraryId, result.ChangedBookIds, cancellationToken);

        logger.LogInformation(
            "Scanned audiobook library {Library}: {Books} books on disk, {Added} added, {Updated} updated, {Missing} files gone, {Failed} could not be read.",
            target.Name, units.Count, added, updated, missing, failed);
        return result;
    }

    internal static List<AudiobookUnit> WithChanges(List<AudiobookUnit> units, List<KnownBookFile> known)
    {
        var byPath = known.ToLookup(file => file.FilePath, StringComparer.Ordinal);
        var onDisk = units.SelectMany(unit => unit.Files).ToHashSet(StringComparer.Ordinal);
        var ofBook = known.ToLookup(file => file.BookId);

        return units.Where(unit =>
        {
            var owners = unit.Files.Select(file => byPath[file].FirstOrDefault()).ToList();
            if (owners.Any(owner => owner is not { LastAnalyzedAt: not null })) return true;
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
            .Where(path => reachable.Any(folder => IsInside(folder, path)) && !File.Exists(path))
            .ToList();

        foreach (var path in gone)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await media.MarkMediaMissingByFilePathAsync(path, canvases);
        }
        return gone.Count;
    }

    private static bool IsInside(string folder, string path)
    {
        var trimmed = folder.TrimEnd('/', '\\');
        return path.Length > trimmed.Length
            && path.StartsWith(trimmed, StringComparison.Ordinal)
            && path[trimmed.Length] is '/' or '\\';
    }
}
