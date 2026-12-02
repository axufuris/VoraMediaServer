using System.Globalization;
using Vora.Application.FileSystem;

namespace Vora.Application.Iptv;

public static class DvrRecordingFileName
{
    public const int MaxTitleBytes = 150;

    private const string StampFormat = "yyyyMMdd_HHmmss";
    private const string RecordedExtension = ".ts";
    private const string ConvertedExtension = ".mp4";

    public static string For(string? title, DateTime startedUtc, int copy = 1)
    {
        var stamp = startedUtc.ToString(StampFormat, CultureInfo.InvariantCulture);
        var copySuffix = copy > 1 ? string.Create(CultureInfo.InvariantCulture, $" ({copy})") : string.Empty;
        return $"{SafeFileName.Make(title, MaxTitleBytes)}_{stamp}{copySuffix}{RecordedExtension}";
    }

    public static string PickPath(string folder, string? title, DateTime startedUtc, Func<string, bool> claim)
    {
        for (var copy = 1; ; copy++)
        {
            var path = Path.Combine(folder, For(title, startedUtc, copy));
            if (File.Exists(path) || File.Exists(Path.ChangeExtension(path, ConvertedExtension))) continue;
            if (claim(path)) return path;
        }
    }
}
