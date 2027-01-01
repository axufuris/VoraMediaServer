using System.Text.RegularExpressions;

namespace Vora.Application.Search;

public sealed partial record ComicSearchTerms(string Series, string Number, bool IsVolume)
{
    public static ComicSearchTerms? From(string query)
    {
        var match = NamedIssue().Match(query.Trim());
        if (!match.Success) return null;
        var number = match.Groups["number"].Value.TrimStart('0');
        return new ComicSearchTerms(match.Groups["series"].Value.TrimEnd(' ', ',', '-'), number.Length == 0 || number[0] == '.' ? "0" + number : number, match.Groups["volume"].Success);
    }

    [GeneratedRegex(@"^(?<series>.*?\S)\s+(?:(?<volume>v|vol\.?|volume)\s*|(?:#|no\.?|issue)\s*)?(?<number>\d{1,5}(?:\.\d{1,2})?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedIssue();
}
