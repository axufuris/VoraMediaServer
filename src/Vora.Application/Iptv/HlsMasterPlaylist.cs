namespace Vora.Application.Iptv;

public static class HlsMasterPlaylist
{
    private const string MediaTag = "#EXT-X-MEDIA:";
    private const string VariantTag = "#EXT-X-STREAM-INF:";

    private sealed record AudioRendition(string Uri, bool IsDefault);

    private sealed record Variant(string Uri, long Bandwidth, string? AudioGroup);

    public static LiveInput? SeparateAudio(string playlist, Uri address)
    {
        var lines = playlist.Split('\n').Select(line => line.Trim()).ToList();
        var renditions = new Dictionary<string, AudioRendition>(StringComparer.Ordinal);
        Variant? best = null;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.StartsWith(MediaTag, StringComparison.Ordinal))
            {
                AddAudioRendition(renditions, Attributes(line[MediaTag.Length..]));
            }
            else if (line.StartsWith(VariantTag, StringComparison.Ordinal) && UriAfter(lines, index) is { } uri)
            {
                var attributes = Attributes(line[VariantTag.Length..]);
                var bandwidth = long.TryParse(attributes.GetValueOrDefault("BANDWIDTH"), out var value) ? value : 0;
                if (best is null || bandwidth > best.Bandwidth) best = new Variant(uri, bandwidth, attributes.GetValueOrDefault("AUDIO"));
            }
        }

        if (best?.AudioGroup is not { } group || !renditions.TryGetValue(group, out var audio)) return null;
        if (!Uri.TryCreate(address, best.Uri, out var videoUri) || !Uri.TryCreate(address, audio.Uri, out var audioUri)) return null;
        return new LiveInput(videoUri.AbsoluteUri, audioUri.AbsoluteUri, Hls: true);
    }

    private static void AddAudioRendition(Dictionary<string, AudioRendition> renditions, Dictionary<string, string> attributes)
    {
        if (attributes.GetValueOrDefault("TYPE") != "AUDIO") return;
        if (!attributes.TryGetValue("GROUP-ID", out var group) || !attributes.TryGetValue("URI", out var uri) || uri.Length == 0) return;

        var isDefault = attributes.GetValueOrDefault("DEFAULT") == "YES";
        if (!renditions.TryGetValue(group, out var known) || (isDefault && !known.IsDefault))
        {
            renditions[group] = new AudioRendition(uri, isDefault);
        }
    }

    private static string? UriAfter(List<string> lines, int index)
    {
        for (var next = index + 1; next < lines.Count; next++)
        {
            var line = lines[next];
            if (line.Length == 0) continue;
            return line.StartsWith('#') ? null : line;
        }
        return null;
    }

    private static Dictionary<string, string> Attributes(string list)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        var position = 0;
        while (position < list.Length)
        {
            var equals = list.IndexOf('=', position);
            if (equals < 0) break;

            var name = list[position..equals].Trim();
            var valueStart = equals + 1;
            string value;
            if (valueStart < list.Length && list[valueStart] == '"')
            {
                var closing = list.IndexOf('"', valueStart + 1);
                if (closing < 0) closing = list.Length;
                value = list[(valueStart + 1)..closing];
                var comma = list.IndexOf(',', Math.Min(closing + 1, list.Length));
                position = comma < 0 ? list.Length : comma + 1;
            }
            else
            {
                var comma = list.IndexOf(',', valueStart);
                var end = comma < 0 ? list.Length : comma;
                value = list[valueStart..end].Trim();
                position = end + 1;
            }

            if (name.Length > 0) attributes[name] = value;
        }
        return attributes;
    }
}
