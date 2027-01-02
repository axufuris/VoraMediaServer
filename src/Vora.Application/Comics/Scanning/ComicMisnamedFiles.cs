using Vora.Application.Comics.Names;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Libraries;
using Vora.Domain.Enums;

namespace Vora.Application.Comics.Scanning;

public sealed record FiledComic(Guid IssueId, Guid SeriesId, string FilePath, string Title, string IssueKey, ComicIssueKind Kind, string? Number, int? RunNumber, int? RunYear);

public sealed class ComicMisnamedFiles(ILibraryRepository libraries, IComicScanRepository comics)
{
    public async Task<List<MisnamedComicFileVM>> ListAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await libraries.GetProjectedByIdAsync(libraryId, l => new { l.FolderPaths, l.ScannerRegex }) is not { } library) return [];
        return (await comics.GetFiledComicsAsync(libraryId, cancellationToken))
            .Select(file => (File: file, Root: library.FolderPaths.Where(folder => LibraryFolders.Contains(folder, file.FilePath)).MaxBy(folder => folder.Length)))
            .Where(found => found.Root is { } root && SaysSomethingElse(found.File, ComicIdentities.Resolve(Path.GetRelativePath(root, found.File.FilePath), null, library.ScannerRegex)))
            .OrderBy(found => found.File.FilePath, NaturalPathComparer.Instance)
            .Select(found => new MisnamedComicFileVM
            {
                IssueId = found.File.IssueId,
                SeriesId = found.File.SeriesId,
                FilePath = found.File.FilePath,
                FiledAs = found.File.Title,
                VolumeNumber = found.File.RunNumber,
                VolumeYear = found.File.RunYear,
                SharesItsNumber = ComicTwins.IsTwin(found.File.IssueKey)
            })
            .ToList();
    }

    private static bool SaysSomethingElse(FiledComic file, ComicIdentity named) =>
        ComicTwins.IsTwin(file.IssueKey)
        || (file.Kind == ComicIssueKind.Annual) != (named.Kind == ComicIssueKind.Annual)
        || (named.Number != null && file.Number != null && ComicFileNames.OrderOf(named.Number) != ComicFileNames.OrderOf(file.Number))
        || (named.RunNumber != null && file.RunNumber != null && named.RunNumber != file.RunNumber);
}
