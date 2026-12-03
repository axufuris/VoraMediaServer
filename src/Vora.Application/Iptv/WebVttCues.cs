using System.Globalization;

namespace Vora.Application.Iptv;

public sealed record LiveCaptionCue(long Start, long End, string Settings, string Text);

public static class WebVttCues
{
    private const string Signature = "WEBVTT";
    private const string TimestampMap = "X-TIMESTAMP-MAP=";
    private const string Arrow = "-->";

    public static IReadOnlyList<LiveCaptionCue>? ParseOnStreamClock(string text)
    {
        var lines = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length == 0 || !lines[0].StartsWith(Signature, StringComparison.Ordinal)) return null;

        long streamTicks = 0;
        long localTicks = 0;
        var at = 1;
        for (; at < lines.Length && lines[at].Length > 0; at++)
        {
            if (lines[at].StartsWith(TimestampMap, StringComparison.Ordinal) && ReadMap(lines[at][TimestampMap.Length..]) is { } map)
            {
                (streamTicks, localTicks) = map;
            }
        }

        var cues = new List<LiveCaptionCue>();
        while (at < lines.Length)
        {
            while (at < lines.Length && lines[at].Trim().Length == 0) at++;
            var block = new List<string>();
            while (at < lines.Length && lines[at].Trim().Length > 0) block.Add(lines[at++]);
            if (block.Count == 0) break;

            var timing = block[0].Contains(Arrow, StringComparison.Ordinal) ? 0 : block.Count > 1 && block[1].Contains(Arrow, StringComparison.Ordinal) ? 1 : -1;
            if (timing < 0 || ReadTiming(block[timing]) is not { } cue) continue;

            var start = streamTicks + cue.Start - localTicks;
            var end = streamTicks + cue.End - localTicks;
            var body = string.Join('\n', block.Skip(timing + 1));
            if (end > start && body.Length > 0) cues.Add(new LiveCaptionCue(start, end, cue.Settings, body));
        }
        return cues;
    }

    public static string Timestamp(long ticks)
    {
        var milliseconds = Math.Max(0, ticks) * 1000 / TransportStreamJoiner.ClockRate;
        return string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 3_600_000:00}:{milliseconds / 60_000 % 60:00}:{milliseconds / 1000 % 60:00}.{milliseconds % 1000:000}");
    }

    private static (long Stream, long Local)? ReadMap(string value)
    {
        long? stream = null;
        long? local = null;
        foreach (var part in value.Split(','))
        {
            var pair = part.Split(':', 2);
            if (pair.Length != 2) continue;
            if (pair[0].Trim() == "MPEGTS" && long.TryParse(pair[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)) stream = ticks;
            else if (pair[0].Trim() == "LOCAL" && ReadTime(pair[1].Trim()) is { } time) local = time;
        }
        return stream is { } s ? (s, local ?? 0) : null;
    }

    private sealed record Timing(long Start, long End, string Settings);

    private static Timing? ReadTiming(string line)
    {
        var arrow = line.IndexOf(Arrow, StringComparison.Ordinal);
        var rest = line[(arrow + Arrow.Length)..].Trim();
        var space = rest.IndexOfAny([' ', '\t']);
        var end = space < 0 ? rest : rest[..space];
        var settings = space < 0 ? string.Empty : rest[space..].Trim();
        return ReadTime(line[..arrow].Trim()) is { } from && ReadTime(end) is { } to ? new Timing(from, to, settings) : null;
    }

    private static long? ReadTime(string value)
    {
        var parts = value.Split(':');
        if (parts.Length is < 2 or > 3) return null;
        var seconds = parts[^1].Split('.');
        if (seconds.Length != 2 || seconds[1].Length != 3) return null;

        long hours = 0;
        if (parts.Length == 3 && !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours)) return null;
        if (!long.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || !long.TryParse(seconds[0], NumberStyles.None, CultureInfo.InvariantCulture, out var wholeSeconds)
            || !long.TryParse(seconds[1], NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds)) return null;
        if (minutes > 59 || wholeSeconds > 59) return null;

        var total = ((hours * 60 + minutes) * 60 + wholeSeconds) * 1000 + milliseconds;
        return total * TransportStreamJoiner.ClockRate / 1000;
    }
}
