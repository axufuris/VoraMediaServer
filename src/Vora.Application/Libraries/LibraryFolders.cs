namespace Vora.Application.Libraries;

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
}
