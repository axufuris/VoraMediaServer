namespace Vora.Application.Libraries;

public sealed record LibraryFolderList(string Name, List<string> FolderPaths);

public enum FolderOverlap
{
    Same,
    Inside,
    Around
}

public static class LibraryFolders
{
    public static List<string> Normalize(IEnumerable<string> folders) => Normalize(folders, OperatingSystem.IsWindows());

    internal static List<string> Normalize(IEnumerable<string> folders, bool windows) =>
        windows ? folders.Select(WindowsFolder).ToList() : folders.ToList();

    internal static string WindowsFolder(string folder)
    {
        var path = folder.Trim().Replace('/', '\\');
        if (path.Length == 0)
        {
            return path;
        }

        var unc = path.StartsWith(@"\\", StringComparison.Ordinal);
        var rest = unc ? path[2..] : path;
        while (rest.Contains(@"\\", StringComparison.Ordinal))
        {
            rest = rest.Replace(@"\\", @"\", StringComparison.Ordinal);
        }

        path = (unc ? @"\\" : string.Empty) + rest;
        if (path.Length == 2 && path[1] == ':')
        {
            return path + '\\';
        }

        return path.Length > 3 ? path.TrimEnd('\\') : path;
    }

    public static FolderOverlap? Overlap(string folder, string other)
    {
        var (one, two) = (Comparable(folder), Comparable(other));
        if (string.Equals(one, two, StringComparison.OrdinalIgnoreCase)) return FolderOverlap.Same;
        if (one.StartsWith(two + "/", StringComparison.OrdinalIgnoreCase)) return FolderOverlap.Inside;
        return two.StartsWith(one + "/", StringComparison.OrdinalIgnoreCase) ? FolderOverlap.Around : null;
    }

    private static string Comparable(string folder) => folder.Trim().Replace('\\', '/').TrimEnd('/');

    public static List<string> Unreachable(IEnumerable<string> folders, Func<string, bool> canOpen) =>
        folders.Where(folder => !string.IsNullOrWhiteSpace(folder) && !canOpen(folder)).ToList();

    public static bool Contains(string folder, string path)
    {
        var trimmed = folder.TrimEnd('/', '\\');
        return path.Length > trimmed.Length
            && path.StartsWith(trimmed, StringComparison.Ordinal)
            && path[trimmed.Length] is '/' or '\\';
    }

    public static bool CanOpen(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public static string UnreachableMessage(string libraryName, IReadOnlyList<string> folders, bool windows)
    {
        var listed = string.Join(", ", folders.Select(folder => $"\"{folder}\""));
        var opening = folders.Count == 1
            ? $"Vora can't open {listed}, a folder of {libraryName}, so the scan found nothing in it."
            : $"Vora can't open {folders.Count} folders of {libraryName}, so the scan found nothing in them: {listed}.";

        var hints = new List<string>();
        if (!windows)
        {
            hints.Add("Check that the folder is mounted into the container (a volume in docker-compose.yml or the Unraid template) and that the server's user can read it.");
        }
        else
        {
            if (folders.Any(IsUncPath))
            {
                hints.Add(@"Vora runs as a Windows service, and the built-in account NT SERVICE\Vora can't sign in to another computer. Run the Vora installer again and, under Run as, choose a Windows user that can open the share.");
            }
            if (folders.FirstOrDefault(IsDriveLetterPath) is { } lettered)
            {
                hints.Add($@"If {lettered[..2]} is a mapped network drive, a service can't see it: use the share's network path instead, like \\nas\media\movies.");
            }
            if (hints.Count == 0)
            {
                hints.Add("Check that the folder exists and that the account Vora runs as can read it.");
            }
        }

        return string.Join(" ", [opening, .. hints]);
    }

    private static bool IsUncPath(string folder) => folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal);

    private static bool IsDriveLetterPath(string folder) => folder.Length >= 2 && char.IsAsciiLetter(folder[0]) && folder[1] == ':';
}
