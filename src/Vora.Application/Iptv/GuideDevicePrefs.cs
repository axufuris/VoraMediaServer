using System.Text.Json;

namespace Vora.Application.Iptv;

public sealed record GuideDevicePrefs(IReadOnlySet<string> EnabledProviders, IReadOnlySet<string> HiddenChannels)
{
    public static readonly GuideDevicePrefs None = new(new HashSet<string>(), new HashSet<string>());

    public static GuideDevicePrefs Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return None;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return root.ValueKind switch
            {
                JsonValueKind.Array => new GuideDevicePrefs(Strings(root, StringComparer.OrdinalIgnoreCase), None.HiddenChannels),
                JsonValueKind.Object => new GuideDevicePrefs(
                    root.TryGetProperty("enabledProviders", out var providers) ? Strings(providers, StringComparer.OrdinalIgnoreCase) : None.EnabledProviders,
                    root.TryGetProperty("hiddenChannels", out var hidden) ? Strings(hidden, StringComparer.Ordinal) : None.HiddenChannels),
                _ => None
            };
        }
        catch (JsonException)
        {
            return None;
        }
    }

    public IReadOnlySet<Guid> ShownPlaylists(IEnumerable<Guid> playlistIds)
    {
        var all = playlistIds.ToHashSet();
        var enabled = all.Where(id => EnabledProviders.Contains(id.ToString())).ToHashSet();
        return enabled.Count == 0 ? all : enabled;
    }

    private static HashSet<string> Strings(JsonElement element, StringComparer comparer) =>
        element.ValueKind == JsonValueKind.Array
            ? element.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? string.Empty).Where(s => s.Length > 0).ToHashSet(comparer)
            : new HashSet<string>(comparer);
}
