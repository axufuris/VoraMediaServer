using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Comics.Names;
using Vora.Application.Comics.Scanning;
using Vora.Application.Libraries;
using Vora.Application.Libraries.Requests;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins;

namespace Vora.Application.Books.Scanning;

public interface IBookNamePreviewer
{
    Task<BookNamePreviewVM> PreviewAsync(PreviewBookFileNamesRequest request, CancellationToken cancellationToken = default);
}

public sealed class BookNamePreviewer(ISystemSettingsRepository settings, ILogger<BookNamePreviewer> logger) : IBookNamePreviewer
{
    private const int MostFiles = 50_000;
    private const int Sample = 150;

    private sealed record Name(string Root, string Path, Func<string?, BookNamePreviewFileVM> Read);

    public async Task<BookNamePreviewVM> PreviewAsync(PreviewBookFileNamesRequest request, CancellationToken cancellationToken = default)
    {
        if (!request.Type.HoldsBooks()) throw new ArgumentException("Only e-book, audiobook and comic libraries have book names.");
        var folders = LibraryFolders.Normalize(request.FolderPaths.Where(path => !string.IsNullOrWhiteSpace(path)));
        if (folders.Count == 0) throw new ArgumentException("Add a folder to the library to check its file names.");

        var exclude = LibraryFileFilter.Combine(request.ExcludeFilters, (await settings.GetSettingsAsync()).ScanIgnoredFolders);
        var problem = BookNamePatterns.ProblemWith(request.Type, request.ScannerRegex);
        var pattern = problem == null && !string.IsNullOrWhiteSpace(request.ScannerRegex) ? request.ScannerRegex : null;
        return await Task.Run(() => Preview(request.Type, folders, exclude, pattern, problem, cancellationToken), cancellationToken);
    }

    private BookNamePreviewVM Preview(LibraryType type, List<string> folders, List<string> exclude, string? pattern, string? problem, CancellationToken cancellationToken)
    {
        var found = folders
            .Where(LibraryFolders.CanOpen)
            .SelectMany(root => ResilientDirectory
                .EnumerateFiles(root, (skipped, ex) => logger.LogWarning(ex, "Could not read {Folder} while checking file names; skipping it.", skipped))
                .Where(path => LibraryMediaFiles.IsBookFile(root, path, type, exclude))
                .Select(path => (Root: root, Path: path)))
            .Take(MostFiles + 1)
            .ToList();
        var names = found.Take(MostFiles).GroupBy(file => file.Root).SelectMany(root => NamesIn(type, root.Key, root.Select(file => file.Path).ToList())).DistinctBy(name => name.Path).ToList();

        var read = new List<BookNamePreviewFileVM>();
        var differs = 0;
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = name.Read(pattern);
            file.Path = Path.GetRelativePath(name.Root, name.Path).Replace('\\', '/');
            if (file.Outcome == BookNameOutcome.Pattern && !SameReading(file, name.Read(null))) differs++;
            read.Add(file);
        }

        return new BookNamePreviewVM
        {
            PatternProblem = problem,
            TitlesFound = read.Count,
            MoreFilesThanChecked = found.Count > MostFiles,
            ReadByPattern = read.Count(file => file.Outcome == BookNameOutcome.Pattern),
            ReadAutomatically = read.Count(file => file.Outcome == BookNameOutcome.Automatic),
            TitleOnly = read.Count(file => file.Outcome == BookNameOutcome.TitleOnly),
            AutomaticReadsDifferently = pattern == null ? null : differs,
            Files = read.OrderByDescending(file => file.Outcome).ThenBy(file => file.Path, NaturalNameComparer.Instance).Take(Sample).ToList()
        };
    }

    private static IEnumerable<Name> NamesIn(LibraryType type, string root, List<string> paths)
    {
        if (type == LibraryType.Comic) return paths.Select(path => new Name(root, path, pattern => Comic(Path.GetRelativePath(root, path), pattern)));
        if (type == LibraryType.EBook) return EbookScanManager.WithNeighbours(root, paths).Select(file => new Name(root, file.Path, pattern => Ebook(file, pattern)));

        var units = AudiobookFolders.Group(root, paths);
        var shared = units.GroupBy(unit => unit.Folder, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return units.Select(unit => new Name(root, unit.Files[0], pattern => Audiobook(unit, shared.Contains(unit.Folder), pattern)));
    }

    private static BookNamePreviewFileVM Ebook(EbookFile file, string? pattern)
    {
        var byPattern = EbookPathNames.ReadCustom(file.Root, file.Path, file.SharesFolder, pattern);
        return Describe(byPattern != null, EbookIdentities.Resolve(byPattern ?? EbookPathNames.Read(file.Root, file.Path, file.SharesFolder), BookMetadata.Empty, Path.GetFileNameWithoutExtension(file.Path)));
    }

    private static BookNamePreviewFileVM Audiobook(AudiobookUnit unit, bool standsAlone, string? pattern)
    {
        var byPattern = AudiobookPathNames.ReadCustom(unit, standsAlone, pattern);
        return Describe(byPattern != null, AudiobookIdentities.Resolve(unit, byPattern ?? AudiobookPathNames.Read(unit, standsAlone), AudiobookTags.None));
    }

    private static BookNamePreviewFileVM Describe(bool byPattern, BookIdentity book) => new()
    {
        Path = string.Empty,
        Outcome = byPattern ? BookNameOutcome.Pattern : book.Authors.Count == 0 && book.Series == null ? BookNameOutcome.TitleOnly : BookNameOutcome.Automatic,
        Title = book.Title,
        Author = Joined(book.Authors),
        Narrator = Joined(book.Narrators),
        Series = book.Series,
        Number = book.SeriesPosition?.ToString("0.##", CultureInfo.InvariantCulture),
        Year = book.Year
    };

    private static BookNamePreviewFileVM Comic(string relativePath, string? pattern)
    {
        var byPattern = ComicPatternNames.Read(relativePath, pattern) != null;
        var comic = ComicIdentities.Resolve(relativePath, null, pattern);
        return new BookNamePreviewFileVM
        {
            Path = string.Empty,
            Outcome = byPattern ? BookNameOutcome.Pattern : comic.Number == null && comic.VolumeNumber == null && comic.Kind == ComicIssueKind.OneShot ? BookNameOutcome.TitleOnly : BookNameOutcome.Automatic,
            Title = comic.Title,
            Series = comic.Series,
            Number = comic.Number ?? (comic.VolumeNumber is { } volume ? $"Vol. {volume}" : null),
            Year = comic.Year ?? comic.RunYear
        };
    }

    private static string? Joined(IReadOnlyList<string> people) => people.Count == 0 ? null : string.Join(", ", people);

    private static bool SameReading(BookNamePreviewFileVM one, BookNamePreviewFileVM other) =>
        (one.Title, one.Author, one.Narrator, one.Series, one.Number, one.Year) == (other.Title, other.Author, other.Narrator, other.Series, other.Number, other.Year);
}
