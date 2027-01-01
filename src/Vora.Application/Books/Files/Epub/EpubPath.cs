namespace Vora.Application.Books.Files.Epub;

internal static class EpubPath
{
    public static string? Resolve(string folder, string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        var path = href.Trim();
        if (IsRemote(path)) return null;

        var end = path.IndexOfAny(['#', '?']);
        if (end >= 0) path = path[..end];
        path = Uri.UnescapeDataString(path).Replace('\\', '/');
        if (path.Length == 0) return null;

        var segments = new List<string>();
        if (!path.StartsWith('/')) segments.AddRange(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment != "..")
            {
                segments.Add(segment);
                continue;
            }
            if (segments.Count == 0) return null;
            segments.RemoveAt(segments.Count - 1);
        }
        return segments.Count == 0 ? null : string.Join('/', segments);
    }

    public static string? Fragment(string? href)
    {
        var start = href?.IndexOf('#') ?? -1;
        return href is null || start < 0 || start == href.Length - 1 ? null : Uri.UnescapeDataString(href[(start + 1)..]);
    }

    public static string Folder(string path)
    {
        var end = path.LastIndexOf('/');
        return end < 0 ? "" : path[..end];
    }

    public static bool IsRemote(string href)
    {
        var colon = href.IndexOf(':');
        return href.StartsWith("//", StringComparison.Ordinal)
            || colon > 1 && href[..colon].All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.');
    }
}
