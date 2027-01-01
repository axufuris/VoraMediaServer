using System.Globalization;
using System.Text;

namespace Vora.Application.Books;

public static class AudiobookStreaming
{
    public const double SegmentSeconds = 10.24;
    public const int OriginalKbps = 128;
    public const string PlaylistName = "index.m3u8";
    public const string FileName = "book";
    public const string PlaylistContentType = "application/vnd.apple.mpegurl";
    public const string SegmentContentType = "video/mp2t";

    public static int SegmentCount(double lengthSeconds) => Math.Max(1, (int)Math.Ceiling(Math.Round(lengthSeconds / SegmentSeconds, 4)));

    public static int? KbpsFor(string? quality) => quality?.ToLowerInvariant() switch
    {
        "high" => 128,
        "medium" => 96,
        "low" => 64,
        _ => null
    };

    public static double SpeedFor(double? speed) => ListeningRules.Speed(speed) ?? 1;

    public static string? DirectContentType(IReadOnlyList<BookFile> files)
    {
        if (files.Count != 1 || files[0].Codec != "aac") return null;
        return Path.GetExtension(files[0].Path).ToLowerInvariant() is ".m4b" or ".m4a" or ".mp4" ? "audio/mp4" : null;
    }

    public static string Playlist(double lengthSeconds)
    {
        var count = SegmentCount(lengthSeconds);
        var playlist = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:11\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n");
        for (var i = 0; i < count; i++)
        {
            var seconds = i == count - 1 ? Math.Max(0.01, lengthSeconds - i * SegmentSeconds) : SegmentSeconds;
            playlist.Append(CultureInfo.InvariantCulture, $"#EXTINF:{seconds:0.00000},\n{i}.ts\n");
        }
        return playlist.Append("#EXT-X-ENDLIST\n").ToString();
    }

    public static int? SegmentIndex(string fileName) =>
        fileName.EndsWith(".ts", StringComparison.Ordinal)
        && int.TryParse(fileName.AsSpan(0, fileName.Length - 3), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : null;
}

public sealed record AudiobookOutput(int Kbps, double Speed);

public interface IAudiobookSegments
{
    Task<string?> GetAsync(Guid bookId, IReadOnlyList<BookFile> files, AudiobookOutput output, int index, string transcodeFolder, CancellationToken cancellationToken = default);
}
