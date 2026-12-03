using System.Globalization;

namespace Vora.Application.Iptv;

public static class LiveMasterPlaylist
{
    public const string FileName = "master.m3u8";

    private const string CaptionGroup = "cc";
    private const string SubtitleGroup = "subs";
    private const long MinimumBandwidth = 64_000;

    public static string Build(string mediaPlaylist, long bandwidth, bool closedCaptions, LiveSubtitles? subtitles = null, string? subtitlePlaylist = null)
    {
        var lines = new List<string> { "#EXTM3U", "#EXT-X-VERSION:3" };
        if (closedCaptions)
        {
            lines.Add($"#EXT-X-MEDIA:TYPE=CLOSED-CAPTIONS,GROUP-ID=\"{CaptionGroup}\",NAME=\"Closed captions\",INSTREAM-ID=\"CC1\",DEFAULT=NO,AUTOSELECT=YES");
        }

        var withSubtitles = subtitles is not null && !string.IsNullOrEmpty(subtitlePlaylist);
        if (withSubtitles && subtitles is { } track)
        {
            var language = track.Language is { } code ? $",LANGUAGE=\"{Quoted(code)}\"" : string.Empty;
            lines.Add($"#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"{SubtitleGroup}\",NAME=\"{Quoted(track.Name)}\"{language},DEFAULT=NO,AUTOSELECT=YES,FORCED=NO,URI=\"{subtitlePlaylist}\"");
        }

        var captions = closedCaptions ? $"\"{CaptionGroup}\"" : "NONE";
        var subtitleGroup = withSubtitles ? $",SUBTITLES=\"{SubtitleGroup}\"" : string.Empty;
        lines.Add($"#EXT-X-STREAM-INF:BANDWIDTH={Math.Max(bandwidth, MinimumBandwidth).ToString(CultureInfo.InvariantCulture)},CLOSED-CAPTIONS={captions}{subtitleGroup}");
        lines.Add(mediaPlaylist);
        return string.Join('\n', lines) + "\n";
    }

    public static long Bandwidth(IEnumerable<long> segmentBytes, int segmentSeconds)
    {
        var largest = segmentBytes.DefaultIfEmpty(0).Max();
        return segmentSeconds <= 0 ? largest * 8 : (long)Math.Ceiling(largest * 8d / segmentSeconds);
    }

    private static string Quoted(string value) => value.Replace("\"", string.Empty).Replace("\n", " ").Replace("\r", " ").Trim();
}
