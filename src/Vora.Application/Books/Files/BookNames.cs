using System.Collections.Frozen;

namespace Vora.Application.Books.Files;

internal static class BookNames
{
    private static readonly FrozenSet<string> Suffixes =
        new[] { "jr", "sr", "ii", "iii", "iv", "phd", "md", "esq", "inc", "llc", "ltd" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<BookContributor> Read(string value, string? sortName, IReadOnlyList<string> roles)
    {
        var names = value.Split([";", " & "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (sortName is not null && (sortName.Contains(';') || sortName.Contains(" & "))) sortName = null;
        if (names.Length == 1) return [Create(names[0], sortName, roles)];
        return names.Select(name => Create(name, null, roles));
    }

    private static BookContributor Create(string name, string? sortName, IReadOnlyList<string> roles)
    {
        var parts = name.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0 || Suffixes.Contains(parts[1].Replace(".", "")))
        {
            return new BookContributor(name, string.IsNullOrWhiteSpace(sortName) ? null : sortName.Trim(), roles);
        }
        return new BookContributor($"{parts[1]} {parts[0]}", $"{parts[0]}, {parts[1]}", roles);
    }
}
