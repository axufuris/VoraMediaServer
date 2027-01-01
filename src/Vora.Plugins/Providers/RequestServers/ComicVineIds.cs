using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.RequestServers;

internal static class ComicVineIds
{
    public static string? Clean(string? id)
    {
        var text = id?.Trim();
        if (text != null && text.StartsWith("cv:", StringComparison.OrdinalIgnoreCase)) text = text[3..];
        return ComicIds.Clean(text) is { } digits && int.TryParse(digits, out var number) && number > 0 ? number.ToString() : null;
    }
}
