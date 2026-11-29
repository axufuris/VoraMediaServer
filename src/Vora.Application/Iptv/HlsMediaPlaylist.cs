using System.Globalization;

namespace Vora.Application.Iptv;

public sealed record HlsSegmentKey(Uri Address, byte[]? InitializationVector);

public sealed record HlsSegment(long Sequence, Uri Address, double Duration, bool Discontinuity, HlsSegmentKey? Key, Uri? Initialization = null);

public sealed class HlsMediaPlaylist
{
    private const double DefaultTargetDuration = 6;

    public required IReadOnlyList<HlsSegment> Segments { get; init; }
    public double TargetDuration { get; init; } = DefaultTargetDuration;
    public bool Ended { get; init; }
    public bool Joinable { get; init; }

    public static HlsMediaPlaylist Parse(string text, Uri address)
    {
        var segments = new List<HlsSegment>();
        var targetDuration = DefaultTargetDuration;
        var ended = false;
        var joinable = true;
        long sequence = 0;
        var discontinuity = false;
        double duration = 0;
        HlsSegmentKey? key = null;
        Uri? initialization = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith('#'))
            {
                if (TagValue(line, "#EXT-X-TARGETDURATION:") is { } target && double.TryParse(target, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
                {
                    targetDuration = seconds;
                }
                else if (TagValue(line, "#EXT-X-MEDIA-SEQUENCE:") is { } first && long.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                {
                    sequence = number;
                }
                else if (line == "#EXT-X-DISCONTINUITY")
                {
                    discontinuity = true;
                }
                else if (TagValue(line, "#EXTINF:") is { } info)
                {
                    var comma = info.IndexOf(',');
                    var length = comma < 0 ? info : info[..comma];
                    duration = double.TryParse(length, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 0;
                }
                else if (TagValue(line, "#EXT-X-KEY:") is { } keyAttributes)
                {
                    key = ReadKey(HlsMasterPlaylist.Attributes(keyAttributes), address, ref joinable);
                }
                else if (TagValue(line, "#EXT-X-MAP:") is { } map)
                {
                    initialization = ReadInitialization(HlsMasterPlaylist.Attributes(map), address, ref joinable);
                }
                else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
                {
                    joinable = false;
                }
                else if (line == "#EXT-X-ENDLIST")
                {
                    ended = true;
                }
                continue;
            }

            if (Uri.TryCreate(address, line, out var segmentAddress))
            {
                segments.Add(new HlsSegment(sequence, segmentAddress, duration > 0 ? duration : targetDuration, discontinuity, key, initialization));
            }
            sequence++;
            discontinuity = false;
            duration = 0;
        }

        return new HlsMediaPlaylist
        {
            Segments = segments,
            TargetDuration = targetDuration,
            Ended = ended,
            Joinable = joinable && segments.Count > 0
        };
    }

    public int LiveStartIndex(int segmentsBehindLive) => Ended ? 0 : Math.Max(0, Segments.Count - segmentsBehindLive);

    private static Uri? ReadInitialization(Dictionary<string, string> attributes, Uri address, ref bool joinable)
    {
        if (attributes.ContainsKey("BYTERANGE") || !attributes.TryGetValue("URI", out var uri) || !Uri.TryCreate(address, uri, out var initialization))
        {
            joinable = false;
            return null;
        }
        return initialization;
    }

    private static HlsSegmentKey? ReadKey(Dictionary<string, string> attributes, Uri address, ref bool joinable)
    {
        var method = attributes.GetValueOrDefault("METHOD");
        if (method is null or "NONE") return null;
        if (method != "AES-128" || !attributes.TryGetValue("URI", out var uri) || !Uri.TryCreate(address, uri, out var keyAddress))
        {
            joinable = false;
            return null;
        }
        return new HlsSegmentKey(keyAddress, ReadInitializationVector(attributes.GetValueOrDefault("IV")));
    }

    private static byte[]? ReadInitializationVector(string? value)
    {
        if (value is null || !value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return null;
        var hex = value[2..].PadLeft(32, '0');
        if (hex.Length != 32) return null;
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? TagValue(string line, string tag) =>
        line.StartsWith(tag, StringComparison.Ordinal) ? line[tag.Length..].Trim() : null;
}
