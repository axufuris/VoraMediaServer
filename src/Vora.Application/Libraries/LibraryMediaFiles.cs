using Vora.Domain.Enums;
using Vora.Plugins;

namespace Vora.Application.Libraries;

public static class LibraryMediaFiles
{
    public static IReadOnlyList<string> ExtensionsFor(LibraryType libraryType) => libraryType switch
    {
        LibraryType.Music => MediaFileExtensions.Audio,
        LibraryType.Audiobook => MediaFileExtensions.Audiobook,
        LibraryType.EBook => MediaFileExtensions.Ebook,
        LibraryType.Comic => MediaFileExtensions.Comic,
        LibraryType.HomeVideo => MediaFileExtensions.HomeVideo,
        _ => MediaFileExtensions.Video
    };

    public static bool IsBookFile(string root, string filePath, LibraryType libraryType, IReadOnlyList<string> exclude) =>
        IsSupportedFor(filePath, libraryType)
        && (libraryType == LibraryType.Audiobook || !Path.GetFileName(filePath).StartsWith('.'))
        && !LibraryFileFilter.IsHidden(filePath, [root])
        && !LibraryFileFilter.IsExcluded(Path.GetRelativePath(root, filePath), exclude)
        && !LibraryFileFilter.IsInExcludedFolder(filePath, exclude);

    public static bool IsSupportedFor(string filePath, LibraryType libraryType) =>
        ExtensionsFor(libraryType).Contains(Path.GetExtension(filePath).ToLowerInvariant());
}
