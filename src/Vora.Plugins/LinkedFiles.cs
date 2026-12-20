namespace Vora.Plugins;

public static class LinkedFiles
{
    public static string FinalPath(string path) => FinalTarget(new FileInfo(path))?.FullName ?? path;

    public static long? SizeOnDisk(FileInfo info)
    {
        try
        {
            if (info.LinkTarget == null) return info.Exists ? info.Length : null;
            return FinalTarget(info)?.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static long? SizeOnDisk(string path) => SizeOnDisk(new FileInfo(path));

    private static FileInfo? FinalTarget(FileInfo info)
    {
        try
        {
            if (info.LinkTarget == null) return null;
            return info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true } target ? target : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
