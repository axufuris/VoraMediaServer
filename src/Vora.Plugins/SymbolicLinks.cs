namespace Vora.Plugins;

public static class SymbolicLinks
{
    public static string FinalPath(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget == null) return path;
            return info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true } target ? target.FullName : path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }
}
