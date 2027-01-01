using System.Text.Json;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal static class ComicIds
{
    public static string? Clean(string? id)
    {
        var digits = id?.Trim();
        if (string.IsNullOrEmpty(digits)) return null;
        digits = digits[(digits.LastIndexOf('-') + 1)..];
        return digits.Length is > 0 and <= 12 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    public static List<ComicReference> References(JsonElement record, string name) =>
        record.Items(name)
            .Where(item => item.Text("id") != null && item.Text("name") != null)
            .Select(item => new ComicReference(item.Text("id")!, item.Text("name")!))
            .ToList();
}
