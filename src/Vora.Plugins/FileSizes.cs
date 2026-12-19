namespace Vora.Plugins;

public static class FileSizes
{
    public static long? OnDisk(FileInfo info)
    {
        try
        {
            if (info.LinkTarget == null) return info.Exists ? info.Length : null;
            return info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true } target ? target.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static long? OnDisk(string path) => OnDisk(new FileInfo(path));
}
