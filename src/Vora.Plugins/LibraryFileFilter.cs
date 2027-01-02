using System.Text.RegularExpressions;

namespace Vora.Plugins;

// The single rule for which files in a library folder are left alone. The
// scanner and the folder watcher both read it. They used to keep their own
// copies, and the watcher's only checked the file name and never saw the
// server-wide ignored folders. So every song in an excluded folder, or in the
// .recycle bin, was skipped by the scan but looked new to the watcher's startup
// check, and once there were more than a few dozen, every restart queued a full
// library scan that skipped them again.
public static partial class LibraryFileFilter
{
    // A library's own filters plus the server-wide ignored folders.
    public static List<string> Combine(IEnumerable<string>? libraryFilters, IEnumerable<string>? ignoredFolders) =>
        (libraryFilters ?? Enumerable.Empty<string>())
            .Concat(ignoredFolders ?? Enumerable.Empty<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Excluded when the file name contains a filter (".TDARR" for a copy still
    // transcoding), when any folder on its path is one (".recycle"), or when it
    // is a macOS resource fork.
    public static bool IsExcluded(string filePath, IReadOnlyList<string>? excludeFilters)
    {
        if (IsMacResourceFork(filePath) || IsPlexOptimizedCopy(filePath)) return true;
        if (excludeFilters == null || excludeFilters.Count == 0) return false;
        if (IsInExcludedFolder(filePath, excludeFilters)) return true;

        var name = Path.GetFileName(filePath);
        var directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        var segments = directory.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var raw in excludeFilters)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var filter = raw.Trim();
            if (name.Contains(filter, StringComparison.OrdinalIgnoreCase)) return true;
            if (segments.Any(s => s.Equals(filter, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    public static bool IsHidden(string filePath, IEnumerable<string> libraryFolders)
    {
        var path = filePath.Replace('\\', '/');
        var root = libraryFolders
            .Select(folder => folder.Trim().Replace('\\', '/').TrimEnd('/') + "/")
            .Where(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            .MaxBy(folder => folder.Length);
        if (root == null) return false;

        var names = path[root.Length..].Split('/');
        return names.SkipLast(1).Any(IsHiddenFolder) || IsHiddenFile(names[^1]);
    }

    public static bool IsHiddenFolder(string name) =>
        HiddenName().IsMatch(name) && !name.StartsWith(".hack", StringComparison.OrdinalIgnoreCase);

    public static bool IsHiddenFile(string name) => IsHiddenFolder(Path.GetFileNameWithoutExtension(name));

    public static bool IsInExcludedFolder(string filePath, IReadOnlyList<string>? excludeFilters)
    {
        var folders = (excludeFilters ?? []).Where(IsFolderPath).ToList();
        if (folders.Count == 0) return false;
        var path = filePath.Replace('\\', '/');
        return folders.Any(folder => path.StartsWith(folder.Trim().Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsFolderPath(string? filter) =>
        filter?.Trim() is { Length: > 1 } text && text.AsSpan().TrimEnd("/\\").IndexOfAny('/', '\\') >= 0;

    // Finder writes "._Song.mp3" beside "Song.mp3" on shares that don't store
    // extended attributes. It carries the media extension but is a few-kilobyte
    // metadata stub, so the music scanner's tag read fails on it every time.
    public static bool IsPlexOptimizedCopy(string filePath) =>
        (Path.GetDirectoryName(filePath) ?? string.Empty)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("Plex Versions", StringComparison.OrdinalIgnoreCase));

    public static bool IsMacResourceFork(string filePath) =>
        Path.GetFileName(filePath).StartsWith("._", StringComparison.Ordinal);

    [GeneratedRegex(@"^\.[A-Za-z_@][\w@-]*$")]
    private static partial Regex HiddenName();
}
