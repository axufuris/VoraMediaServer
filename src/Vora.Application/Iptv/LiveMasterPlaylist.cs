using System.Globalization;

namespace Vora.Application.Iptv;

public static class LiveMasterPlaylist
{
    public const string FileName = "master.m3u8";

    private const string CaptionGroup = "cc";
    private const long MinimumBandwidth = 64_000;

    public static string Build(string mediaPlaylist, long bandwidth, bool closedCaptions)
    {
        var lines = new List<string> { "#EXTM3U", "#EXT-X-VERSION:3" };
        if (closedCaptions)
        {
            lines.Add($"#EXT-X-MEDIA:TYPE=CLOSED-CAPTIONS,GROUP-ID=\"{CaptionGroup}\",NAME=\"Closed captions\",INSTREAM-ID=\"CC1\",DEFAULT=NO,AUTOSELECT=YES");
        }

        var captions = closedCaptions ? $"\"{CaptionGroup}\"" : "NONE";
        lines.Add($"#EXT-X-STREAM-INF:BANDWIDTH={Math.Max(bandwidth, MinimumBandwidth).ToString(CultureInfo.InvariantCulture)},CLOSED-CAPTIONS={captions}");
        lines.Add(mediaPlaylist);
        return string.Join('\n', lines) + "\n";
    }

    public static long Bandwidth(IEnumerable<long> segmentBytes, int segmentSeconds)
    {
        var largest = segmentBytes.DefaultIfEmpty(0).Max();
        return segmentSeconds <= 0 ? largest * 8 : (long)Math.Ceiling(largest * 8d / segmentSeconds);
    }
}
