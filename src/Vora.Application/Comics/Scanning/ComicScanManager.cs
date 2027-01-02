using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Names;
using Vora.Application.Libraries;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Comics.Scanning;

public interface IComicScanManager
{
    Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<BookScanResult> ScanFolderOfAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
}

public sealed class ComicScanManager(
    ILibraryRepository libraries,
    ISystemSettingsRepository settings,
    IComicScanRepository comics,
    IBookScanRepository refusals,
    IMediaRepository media,
    ISeriesMultiAudioCanvases canvases,
    IComicFileReader reader,
    ComicTwins twins,
    ComicPageCache pages,
    IClientNotifier notifier,
    IBookArrivals arrivals,
    IFileGenreFiller genres,
    IReadingRulesHistory rules,
    ILogger<ComicScanManager> logger) : IComicScanManager
{
    private const int FilesReadAtOnce = 4;
    private const int FilesReadAgainAtOnce = 2;
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(1);

    private sealed record ScanTarget(string Name, List<string> Folders, string? Pattern, List<string> Exclude);

    private sealed record ComicFile(string Root, string Path);

    public async Task<BookScanResult> ScanLibraryAsync(Guid libraryId, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        if (await GetTargetAsync(libraryId) is not { } target) return BookScanResult.Nothing;

        var folders = target.Folders.Where(LibraryFolders.CanOpen).ToList();
        var files = folders
            .SelectMany(root => ComicsIn(root, ResilientDirectory.EnumerateFiles(root, (skipped, ex) => logger.LogWarning(ex, "Could not read {Folder} in comic library {Library}; skipping it.", skipped, target.Name)), target))
            .DistinctBy(file => file.Path)
            .ToList();
        var result = await ScanAsync(libraryId, target, files, path => folders.Any(folder => LibraryFolders.Contains(folder, path)), force, progress, cancellationToken);
        await genres.FillAsync(libraryId, reader.ReadGenresAsync, progress, cancellationToken);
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
        var files = Directory.Exists(folder) ? ComicsIn(root, Directory.EnumerateFiles(folder), target).ToList() : [];
        return await ScanAsync(libraryId, target, files, path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.Ordinal), force: false, new NullTaskProgressReporter(), cancellationToken);
    }

    private async Task<ScanTarget?> GetTargetAsync(Guid libraryId)
    {
        var library = await libraries.GetProjectedByIdAsync(libraryId, l => new { l.Name, l.Type, l.FolderPaths, l.ScannerRegex, l.ExcludeFilters });
        if (library is not { Type: LibraryType.Comic }) return null;
        return new ScanTarget(library.Name, library.FolderPaths, library.ScannerRegex, LibraryFileFilter.Combine(library.ExcludeFilters, (await settings.GetSettingsAsync()).ScanIgnoredFolders));
    }

    private static IEnumerable<ComicFile> ComicsIn(string root, IEnumerable<string> paths, ScanTarget target) =>
        paths
            .Where(path => LibraryMediaFiles.IsBookFile(root, path, LibraryType.Comic, target.Exclude))
            .Select(path => new ComicFile(root, path));

    private async Task<BookScanResult> ScanAsync(
        Guid libraryId, ScanTarget target, IReadOnlyList<ComicFile> files, Func<string, bool> covers, bool force, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { Library = target.Name, LibraryId = libraryId, Job = ReadingJobs.Scan });
        var hidden = await HiddenBookFiles.LeaveOutAsync(media, canvases, (await comics.GetKnownFilesAsync(libraryId)).Select(file => file.FilePath), target.Folders, cancellationToken);
        foreach (var path in hidden) ForgetPages(path);
        var known = (await comics.GetKnownFilesAsync(libraryId)).GroupBy(f => f.FilePath, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var refused = (await refusals.GetUnreadableFilesAsync(libraryId, cancellationToken)).ToDictionary(f => f.FilePath, StringComparer.Ordinal);
        var readThisWaySince = await rules.InUseSinceAsync(ReadingRules.Comics);
        var due = files
            .Where(file => force || IsDue(file.Path, known.GetValueOrDefault(file.Path), refused.GetValueOrDefault(file.Path), readThisWaySince))
            .OrderBy(file => file.Path, NaturalPathComparer.Instance)
            .ToList();

        var volumes = due.Count == 0 ? ComicVolumesOnDisk.None : VolumesOnDisk(target, files.Select(file => file.Path).Concat(known.Keys));

        var atOnce = due.Exists(file => !known.ContainsKey(file.Path)) ? FilesReadAtOnce : FilesReadAgainAtOnce;
        int added = 0, updated = 0, failed = 0, done = 0;
        var changed = new ConcurrentBag<Guid>();
        var series = new ConcurrentDictionary<Guid, bool>();
        var nowFirst = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        using var saving = new SemaphoreSlim(1, 1);

        try
        {
            foreach (var round in due.GroupBy(file => ComicFileNames.CopyNumberOf(file.Path)).OrderBy(copies => copies.Key))
            {
                await Parallel.ForEachAsync(round, new ParallelOptions { MaxDegreeOfParallelism = atOnce, CancellationToken = cancellationToken }, async (file, ct) =>
                {
                    using var inFile = logger.BeginScope(new LogSubject { Item = Path.GetFileName(file.Path), ItemId = known.GetValueOrDefault(file.Path)?.BookId });
                    progress.Report($"Reading {Path.GetFileName(file.Path)}… ({Volatile.Read(ref done) + 1}/{due.Count})");
                    try
                    {
                        var onlyReadAgain = !force && known.TryGetValue(file.Path, out var before) && !HasChanged(file.Path, before);
                        var reading = await reader.ReadAsync(libraryId, file.Root, file.Path, volumes, target.Pattern, withCover: !onlyReadAgain, ct);
                        await saving.WaitAsync(ct);
                        try
                        {
                            if (reading.Record is { } record)
                            {
                                var saved = await comics.SaveAsync(await twins.PlaceAsync(record, ct), ct);
                                if (saved.NeedsCover && await reader.ReadCoverAsync(file.Path, ct) is { } cover) await comics.SetCoverAsync(saved.Id, cover, ct);
                                if (saved.NowFirst is { } first) nowFirst.TryAdd(first, true);
                                changed.Add(saved.Id);
                                foreach (var id in saved.ChangedSeriesIds) series.TryAdd(id, true);
                                if (saved.IsNew) added++;
                                else updated++;
                                if (refused.ContainsKey(file.Path)) await refusals.ForgetUnreadableFilesAsync(libraryId, [file.Path], ct);
                            }
                            else
                            {
                                Interlocked.Increment(ref failed);
                                await RefuseAsync(libraryId, file.Path, reading.WhyNot ?? "The file could not be read.", ct);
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
                        logger.LogError(ex, "Could not add the comic {FilePath}.", file.Path);
                    }
                    finally
                    {
                        Interlocked.Increment(ref done);
                    }
                });
            }
            await ReadFirstFilesAsync(libraryId, target, nowFirst.Keys, volumes, cancellationToken);
        }
        finally
        {
            foreach (var id in series.Keys) await comics.RefreshSeriesAsync(id, CancellationToken.None);
        }

        var missing = hidden.Count + await RemoveMissingFilesAsync(libraryId, covers, cancellationToken);
        var noLongerThere = refused.Keys.Where(path => covers(path) && !File.Exists(path)).ToList();
        if (noLongerThere.Count > 0) await refusals.ForgetUnreadableFilesAsync(libraryId, noLongerThere, cancellationToken);

        var result = new BookScanResult(added, updated, missing, failed, changed.Distinct().ToList());
        if (result.ChangedAnything) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        await arrivals.ArrivedAsync(libraryId, result.ChangedBookIds, cancellationToken);

        logger.LogInformation(
            "Scanned comic library {Library}: {Files} files on disk, {Added} comics added, {Updated} files updated, {Missing} files gone, {Failed} could not be read.",
            target.Name, files.Count, added, updated, missing, failed);
        return result;
    }

    private async Task ReadFirstFilesAsync(Guid libraryId, ScanTarget target, IEnumerable<string> paths, ComicVolumesOnDisk volumes, CancellationToken cancellationToken)
    {
        foreach (var path in paths)
        {
            if (target.Folders.Where(folder => LibraryFolders.Contains(folder, path)).MaxBy(folder => folder.Length) is not { } root || !ComicsIn(root, [path], target).Any()) continue;
            try
            {
                var reading = await reader.ReadAsync(libraryId, root, path, volumes, target.Pattern, cancellationToken: cancellationToken);
                if (reading.Record is { } record) await comics.SaveAsync(await twins.PlaceAsync(record, cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not read the comic {FilePath} again after another file left it.", path);
            }
        }
    }

    private static ComicVolumesOnDisk VolumesOnDisk(ScanTarget target, IEnumerable<string> paths) =>
        new(paths.Distinct(StringComparer.Ordinal)
            .Select(path => target.Folders.Where(folder => LibraryFolders.Contains(folder, path)).MaxBy(folder => folder.Length) is { } root && ComicsIn(root, [path], target).Any() ? Path.GetRelativePath(root, path) : null)
            .OfType<string>(), target.Pattern);

    private async Task RefuseAsync(Guid libraryId, string path, string reason, CancellationToken cancellationToken)
    {
        logger.LogWarning("Left {FilePath} out of its comic library: {Reason}", path, reason);
        await refusals.SaveUnreadableFileAsync(libraryId, new UnreadableBookFile(path, LinkedFiles.SizeOnDisk(path) ?? 0, File.GetLastWriteTimeUtc(path), reason, DateTime.UtcNow), cancellationToken);
    }

    private static bool IsDue(string path, KnownBookFile? known, UnreadableBookFile? refused, DateTime readThisWaySince)
    {
        if (refused != null)
        {
            return refused.SizeBytes != (LinkedFiles.SizeOnDisk(path) ?? 0) || (refused.ModifiedAt - File.GetLastWriteTimeUtc(path)).Duration() > SameMoment;
        }
        return known is not { LastAnalyzedAt: { } analyzed } || analyzed < readThisWaySince || HasChanged(path, known);
    }

    private static bool HasChanged(string path, KnownBookFile known)
    {
        var size = LinkedFiles.SizeOnDisk(path);
        var written = File.GetLastWriteTimeUtc(path);
        return known.LastAnalyzedAt is not { } analyzed || (size != null && size != known.SizeBytes) || (written > analyzed && written <= DateTime.UtcNow);
    }

    private async Task<int> RemoveMissingFilesAsync(Guid libraryId, Func<string, bool> covers, CancellationToken cancellationToken)
    {
        var gone = (await comics.GetKnownFilesAsync(libraryId)).Where(file => covers(file.FilePath) && !File.Exists(file.FilePath)).ToList();
        foreach (var file in gone)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await media.MarkMediaMissingByFilePathAsync(file.FilePath, canvases);
            ForgetPages(file.FilePath);
        }
        return gone.Count;
    }

    private void ForgetPages(string path)
    {
        try
        {
            pages.Remove(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not remove the kept pages of {FilePath}.", path);
        }
    }
}
