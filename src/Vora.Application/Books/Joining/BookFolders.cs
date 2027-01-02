using System.Text.RegularExpressions;
using Vora.Application.Books.Scanning;

namespace Vora.Application.Books.Joining;

public static partial class BookFolders
{
    private const int ShortestTitle = 3;
    private static readonly HashSet<string> NoTitles = ["book", "books", "ebook", "ebooks", "audiobook", "audiobooks", "audio", "text", "unabridged", "abridged", "content", "index", "cover"];

    public static IReadOnlyList<string> Above(string filePath, IEnumerable<string> roots)
    {
        var path = filePath.Replace('\\', '/');
        var root = roots.Select(r => r.Replace('\\', '/').TrimEnd('/') + "/").Where(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Length);
        return root == null ? [] : path[root.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1).ToList();
    }

    public static IReadOnlyCollection<string> TitlesOf(string title, string? author, IReadOnlyCollection<string> narrators, IReadOnlyList<string> filePaths, IEnumerable<string> roots)
    {
        var names = new List<string> { title };
        if (filePaths.Count == 1) names.Add(EbookPathNames.Stem(filePaths[0].Replace('\\', '/')));
        if (filePaths.Count > 0 && Above(filePaths[0], roots) is { Count: > 1 } folders) names.Add(folders[^1]);
        return names.Select(name => BookNames.TitleKey(Cleaned(name, title, author, narrators))).Where(key => key.Length >= ShortestTitle && !NoTitles.Contains(key) && !key.All(char.IsDigit)).Distinct().ToList();
    }

    private static string Cleaned(string name, string title, string? author, IReadOnlyCollection<string> narrators)
    {
        var written = Notes().Replace(WithoutNarrators(Notes().Replace(name, string.Empty), title, narrators), string.Empty);
        return WithoutNumber(Notes().Replace(EbookPathNames.WithoutAuthor(written, author), string.Empty));
    }

    private static string WithoutNarrators(string name, string title, IReadOnlyCollection<string> narrators)
    {
        var end = name.LastIndexOf(" - ", StringComparison.Ordinal);
        if (end <= 0) return name;

        var last = name[(end + 3)..];
        var people = BookNames.SplitPeople(last);
        var areNarrators = people.Count > 0 && people.All(person => narrators.Any(narrator => BookNames.IsSamePerson(person, narrator)));
        return areNarrators && (name == title || !BookNames.Key(title).Contains(BookNames.Key(last))) ? name[..end].TrimEnd() : name;
    }

    private static string WithoutNumber(string title)
    {
        return Number().Replace(title, string.Empty) is { Length: > 0 } unnumbered ? unnumbered : title;
    }

    [GeneratedRegex(@"(?:\s*(?:\([^()]*\)|\[[^\[\]]*\]|\{[^{}]*\}))+\s*$")]
    private static partial Regex Notes();

    [GeneratedRegex(@"^(?:.*\s)?#?\d+(?:\.\d+)?\s*(?:\s-|[.:_])\s+(?=\S)")]
    private static partial Regex Number();
}
