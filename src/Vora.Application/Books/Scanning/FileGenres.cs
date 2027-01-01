using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

public static partial class FileGenres
{
    public const int Most = 12;

    private const int Shortest = 2;
    private const int Longest = 60;
    private const int LongestAcronym = 4;

    private static readonly HashSet<string> NotGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "Audiobook", "Audiobooks", "Audio Book", "Audio Books", "Audio", "Speech", "Spoken", "Spoken Word", "Books & Spoken", "Books and Spoken",
        "eBook", "eBooks", "e-Book", "e-Books", "Electronic Books", "Book", "Books", "Kindle", "EPUB", "MOBI", "Comic", "Comics", "Comic Book", "Comic Books",
        "General", "Other", "Unknown", "None", "Undefined", "Uncategorized", "Miscellaneous", "N/A",
        "English", "American", "British", "French", "German", "Spanish", "Italian"
    };

    public static List<string> Clean(IEnumerable<string> names) =>
        names
            .SelectMany(name => Separators().Split(name))
            .Select(Tidy)
            .Where(IsGenre)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(Most)
            .ToList();

    private static string Tidy(string name)
    {
        var text = Spaces().Replace(name, " ").Trim(' ', '.', '"');
        var isShouted = text.Length > LongestAcronym && text == text.ToUpperInvariant();
        return isShouted || text == text.ToLowerInvariant() ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()) : text;
    }

    private static bool IsGenre(string name) =>
        name.Length is >= Shortest and <= Longest
        && name.Any(char.IsLetter)
        && name.IndexOfAny([':', '=', '_', '@']) < 0
        && !NotGenres.Contains(name)
        && !SubjectCode().IsMatch(name);

    [GeneratedRegex(@"\s*(?:[;,/|>\r\n]|--)\s*")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[A-Z]{3}\d{6}$", RegexOptions.IgnoreCase)]
    private static partial Regex SubjectCode();
}
