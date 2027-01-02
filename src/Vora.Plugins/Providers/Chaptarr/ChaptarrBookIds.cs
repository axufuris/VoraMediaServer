using System.Text.Json;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.Chaptarr;

internal static class ChaptarrBookIds
{
    private static readonly Dictionary<string, string[]> Fields = new(StringComparer.Ordinal)
    {
        ["hc"] = ["hardcoverBookId"],
        ["gr"] = ["goodreadsWorkId"],
        ["ol"] = ["openLibraryWorkId"],
        ["gb"] = ["googleBooksId"],
        ["az"] = ["asin", "audibleASIN"],
    };

    public static string? Clean(string? id)
    {
        var parts = id?.Trim().Split(':');
        if (parts is not { Length: 2 }) return null;
        var prefix = parts[0].ToLowerInvariant();
        return Fields.ContainsKey(prefix) && parts[1].Length is > 0 and <= 100 && parts[1].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? $"{prefix}:{parts[1]}" : null;
    }

    public static string? Of(JsonElement book)
    {
        if (Clean(book.Text("foreignBookId")) is { } main) return main;
        return Fields.SelectMany(field => field.Value.Select(name => Prefixed(field.Key, book.Text(name)))).OfType<string>().FirstOrDefault();
    }

    public static IReadOnlyList<string> OfWork(JsonElement book) =>
        new[] { Prefixed("gr", book.Text("goodreadsWorkId")), Prefixed("hc", book.Text("hardcoverBookId")), Prefixed("ol", book.Text("openLibraryWorkId")), Clean(book.Text("foreignBookId")) }
            .OfType<string>()
            .Where(id => id[..3] is "gr:" or "hc:" or "ol:")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static bool Matches(JsonElement book, string id) =>
        Same(Clean(book.Text("foreignBookId")), id) || Fields[id[..2]].Any(name => Same(Prefixed(id[..2], book.Text(name)), id));

    private static string? Prefixed(string prefix, string? value) =>
        value == null ? null : Clean(value.Contains(':') ? value : $"{prefix}:{value}");

    private static bool Same(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
