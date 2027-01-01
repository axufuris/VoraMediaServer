namespace Vora.Plugins.Providers.LazyLibrarian;

internal sealed record LazyLibrarianBookId(string Value, string? Source)
{
    private const string OwnPrefix = "ll";
    private static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ol"] = "OpenLibrary",
        ["hc"] = "HardCover",
        ["gr"] = "GoodReads",
        ["gb"] = "GoogleBooks",
        ["dnb"] = "DNB",
    };

    public static LazyLibrarianBookId? Read(string? id)
    {
        var parts = id?.Trim().Split(':');
        if (parts is not { Length: 2 } || !IsClean(parts[1])) return null;
        if (parts[0].Equals(OwnPrefix, StringComparison.OrdinalIgnoreCase)) return new LazyLibrarianBookId(parts[1], null);
        return Sources.TryGetValue(parts[0], out var source) ? new LazyLibrarianBookId(parts[1], source) : null;
    }

    public static string? Write(string? value, string? source)
    {
        if (!IsClean(value)) return null;
        var prefix = Sources.Where(known => known.Value.Equals(source, StringComparison.OrdinalIgnoreCase)).Select(known => known.Key).FirstOrDefault();
        return $"{prefix ?? (IsOpenLibraryWork(value) ? "ol" : OwnPrefix)}:{value}";
    }

    public string Query => $"id={Value}{(Source == null ? string.Empty : $"&source={Source}")}";

    private static bool IsOpenLibraryWork(string? value) =>
        value is { Length: > 3 } && value.StartsWith("OL", StringComparison.Ordinal) && value[^1] == 'W' && value[2..^1].All(char.IsAsciiDigit);

    private static bool IsClean(string? value) =>
        value is { Length: > 0 and <= 50 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
