namespace Vora.Transcoding;

public static class ToolPaths
{
    public const string ToolsFolderName = "tools";

    private static readonly Lazy<string> FfmpegPath = new(() => Find("ffmpeg"));
    private static readonly Lazy<string> FfprobePath = new(() => Find("ffprobe"));
    private static readonly Lazy<string> ComskipPath = new(() => Find("comskip"));
    private static readonly Lazy<string> FpcalcPath = new(() => Find("fpcalc"));
    private static readonly Lazy<string> DoviToolPath = new(() => Find("dovi_tool"));
    private static readonly Lazy<string> WhisperPath = new(() => Find("whisper/whisper-cli"));
    private static readonly Lazy<string> EspeakPath = new(() => Find("espeak-ng/espeak-ng"));

    public static string Ffmpeg => FfmpegPath.Value;

    public static string Ffprobe => FfprobePath.Value;

    public static string Comskip => ComskipPath.Value;

    public static string Fpcalc => FpcalcPath.Value;

    public static string DoviTool => DoviToolPath.Value;

    public static string Whisper => WhisperPath.Value;

    public static string Espeak => EspeakPath.Value;

    public static bool Exists(string tool) =>
        Path.IsPathRooted(tool)
            ? File.Exists(tool)
            : (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Any(folder => File.Exists(Path.Combine(folder, OperatingSystem.IsWindows() ? tool + ".exe" : tool)));

    internal static string Find(string tool, bool windows, string appFolder, Func<string, bool> fileExists)
    {
        var name = Path.GetFileName(tool);
        if (!windows) return name;
        var bundled = Path.Combine(appFolder, ToolsFolderName, tool.Replace('/', Path.DirectorySeparatorChar) + ".exe");
        return fileExists(bundled) ? bundled : name;
    }

    private static string Find(string tool) => Find(tool, OperatingSystem.IsWindows(), AppContext.BaseDirectory, File.Exists);
}
