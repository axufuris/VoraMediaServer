namespace Vora.Transcoding;

public static class MuxerPath
{
    public static string For(string path) => For(path, OperatingSystem.IsWindows());

    internal static string For(string path, bool windows) => windows ? path.Replace('\\', '/') : path;
}
