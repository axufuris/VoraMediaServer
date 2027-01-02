namespace Vora.Plugins;

// Directory.GetFiles/EnumerateFiles with SearchOption.AllDirectories throws on
// the first unreadable subdirectory and yields NOTHING for the whole tree — it
// does not return a partial list. Media libraries live on network shares, where
// a single bad folder (a permission, a broken symlink, a transient SMB error) is
// routine, so that overload turns a populated library into an apparently empty
// one. Every walk of a media tree goes through here instead.
//
// Callers must report what was skipped rather than discarding it. A walk that
// quietly returns nothing is indistinguishable from a tree that really is empty,
// which is the failure this exists to prevent.
public static class ResilientDirectory
{
    private const int MaxLinksFollowed = 40;

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    public static IEnumerable<string> EnumerateFiles(string root, Action<string, Exception> onSkipped) =>
        EnumerateFiles(root, Directory.GetDirectories, Directory.GetFiles, LinkTarget, onSkipped);

    public static IEnumerable<FileInfo> EnumerateFileInfos(string root, Action<string, Exception> onSkipped) =>
        Walk(root, Directory.GetDirectories, folder => new DirectoryInfo(folder).GetFiles(), file => file.Name, LinkTarget, onSkipped);

    internal static IEnumerable<string> EnumerateFiles(
        string root,
        Func<string, string[]> getDirectories,
        Func<string, string[]> getFiles,
        Action<string, Exception> onSkipped) =>
        EnumerateFiles(root, getDirectories, getFiles, _ => null, onSkipped);

    internal static IEnumerable<string> EnumerateFiles(
        string root,
        Func<string, string[]> getDirectories,
        Func<string, string[]> getFiles,
        Func<string, string?> linkTarget,
        Action<string, Exception> onSkipped) =>
        Walk(root, getDirectories, getFiles, file => Path.GetFileName(file), linkTarget, onSkipped);

    private static IEnumerable<T> Walk<T>(
        string root,
        Func<string, string[]> getDirectories,
        Func<string, T[]> getFiles,
        Func<T, string> nameOf,
        Func<string, string?> linkTarget,
        Action<string, Exception> onSkipped)
    {
        var pending = new Stack<Branch>();
        pending.Push(new Branch(root, RootRealPath(root, linkTarget), Parent: null));

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            string[] subdirectories;
            try
            {
                subdirectories = getDirectories(current.Folder);
            }
            catch (Exception ex)
            {
                onSkipped(current.Folder, ex);
                subdirectories = Array.Empty<string>();
            }

            foreach (var subdirectory in subdirectories)
            {
                if (LibraryFileFilter.IsHiddenFolder(Path.GetFileName(subdirectory))) continue;

                var realPath = ChildRealPath(subdirectory, current.RealPath, linkTarget);
                if (current.PassesThrough(realPath)) continue;

                pending.Push(new Branch(subdirectory, realPath, current));
            }

            T[] files;
            try
            {
                files = getFiles(current.Folder);
            }
            catch (Exception ex)
            {
                onSkipped(current.Folder, ex);
                continue;
            }

            foreach (var file in files)
            {
                if (LibraryFileFilter.IsHiddenFile(nameOf(file))) continue;

                yield return file;
            }
        }
    }

    private sealed record Branch(string Folder, string RealPath, Branch? Parent)
    {
        public bool PassesThrough(string realPath)
        {
            for (var folder = this; folder is not null; folder = folder.Parent)
            {
                if (string.Equals(folder.RealPath, realPath, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }

    private static string RootRealPath(string path, Func<string, string?> linkTarget) =>
        Resolve(string.Empty, Path.IsPathRooted(path) ? path : Path.GetFullPath(path), linkTarget) ?? Path.GetFullPath(path);

    private static string ChildRealPath(string directory, string parentRealPath, Func<string, string?> linkTarget)
    {
        var plain = Path.Join(parentRealPath, Path.GetFileName(directory));
        var target = linkTarget(directory);
        return target is null ? plain : Resolve(parentRealPath, target, linkTarget) ?? plain;
    }

    private static string? Resolve(string start, string path, Func<string, string?> linkTarget)
    {
        var parts = new Stack<string>();
        var resolved = Push(parts, start, path);
        var followed = 0;

        while (parts.Count > 0)
        {
            var part = parts.Pop();
            if (part is "" or ".") continue;
            if (part == "..")
            {
                resolved = Path.GetDirectoryName(resolved) ?? resolved;
                continue;
            }

            var next = Path.Join(resolved, part);
            var target = linkTarget(next);
            if (target is null)
            {
                resolved = next;
                continue;
            }

            if (++followed > MaxLinksFollowed) return null;
            resolved = Push(parts, resolved, target);
        }

        return resolved;
    }

    private static string Push(Stack<string> parts, string resolved, string path)
    {
        if (Path.IsPathRooted(path))
        {
            var root = Path.GetPathRoot(path) ?? string.Empty;
            resolved = Path.GetFullPath(root);
            path = path[root.Length..];
        }

        var segments = path.Split(Separators);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            parts.Push(segments[i]);
        }

        return resolved;
    }

    private static string? LinkTarget(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
