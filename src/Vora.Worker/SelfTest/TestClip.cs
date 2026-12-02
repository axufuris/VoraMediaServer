using System.Globalization;

namespace Vora.Worker.SelfTest;

internal sealed record TestClip(string FilePath, double DurationSeconds, string? Failure)
{
    public const string FileName = "source.mkv";
    public const int Width = 1920;
    public const int Height = 1080;
    public const int FrameRate = 30;
    public const int Seconds = 10;
    public const int VideoStreamIndex = 0;
    public const int AudioStreamIndex = 1;

    public static TestClip Failed(string filePath, string failure) => new(filePath, 0, failure);

    public static List<string> Arguments(string filePath) =>
    [
        "-hide_banner", "-nostdin", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"testsrc2=size={Width}x{Height}:rate={FrameRate}"),
        "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000",
        "-t", Seconds.ToString(CultureInfo.InvariantCulture),
        "-map", "0:v:0", "-map", "1:a:0",
        "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-ac", "2", "-b:a", "128k",
        filePath
    ];
}
