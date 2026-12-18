namespace Vora.Transcoding;

public static class ToolPaths
{
    public const string ToolsFolderName = "tools";

    private static readonly Lazy<string> FfmpegPath = new(() => Find("ffmpeg"));
    private static readonly Lazy<string> FfprobePath = new(() => Find("ffprobe"));
    private static readonly Lazy<string> ComskipPath = new(() => Find("comskip"));
    private static readonly Lazy<string> FpcalcPath = new(() => Find("fpcalc"));
    private static readonly Lazy<string> DoviToolPath = new(() => Find("dovi_tool"));

    public static string Ffmpeg => FfmpegPath.Value;

    public static string Ffprobe => FfprobePath.Value;

    public static string Comskip => ComskipPath.Value;

    public static string Fpcalc => FpcalcPath.Value;

    public static string DoviTool => DoviToolPath.Value;

    internal static string Find(string tool, bool windows, string appFolder, Func<string, bool> fileExists)
    {
        if (!windows) return tool;
        var bundled = Path.Combine(appFolder, ToolsFolderName, tool + ".exe");
        return fileExists(bundled) ? bundled : tool;
    }

    private static string Find(string tool) => Find(tool, OperatingSystem.IsWindows(), AppContext.BaseDirectory, File.Exists);
}
