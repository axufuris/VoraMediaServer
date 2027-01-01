using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Books;

public static partial class BookNames
{
    private const int MaxKeyLength = 240;

    public static string Key(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var character in text.Replace("&", "and").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
        }
        var key = builder.ToString().Normalize(NormalizationForm.FormC);
        return key.Length > MaxKeyLength ? key[..MaxKeyLength] : key;
    }

    public static string TitleKey(string? title) => Key(LeadingArticle().Replace(title ?? string.Empty, string.Empty));

    public static string WorkKey(string title, string? author) => $"{Key(author)}|{TitleKey(WithoutEdition(title))}";

    public static string WithoutEdition(string title) => EditionNote().Replace(title, string.Empty) is { Length: > 0 } work ? work : title;

    public static bool IsSamePerson(string one, string other) => CatalogNames.SamePerson(one, other);

    public static string PersonName(string name) => SplitInitials().Replace(name.Trim(), string.Empty);

    public static string SeriesKey(string name, string? author) => $"{Key(author)}|{TitleKey(name)}";

    public static string SortTitle(string title) => LeadingArticle().Replace(title, string.Empty).Trim() is { Length: > 0 } sorted ? sorted : title;

    public static IReadOnlyList<string> SplitPeople(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var people = new List<string>();
        foreach (var piece in PeopleSeparator().Split(text))
        {
            var name = Spaces().Replace(PeopleRole().Replace(piece, string.Empty), " ").Trim(' ', ',', '-');
            if (name.Length == 0) continue;
            if (people.Count > 0 && NameSuffix().IsMatch(name)) people[^1] = $"{people[^1]}, {name}";
            else if (people.All(known => Key(known) != Key(name))) people.Add(name);
        }
        return people;
    }

    [GeneratedRegex(@"^(?:the|a|an)\s+(?=\S)", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingArticle();

    [GeneratedRegex(@"\s*;\s*|\s*/\s*|\s+&\s+|\s*,\s+(?:and\s+)?|\s+and\s+(?=\p{Lu})")]
    private static partial Regex PeopleSeparator();

    [GeneratedRegex(@"^\s*(?:(?:read|narrated|written|performed)\s+)?by\s+|\s*(?:\((?:author|narrator|reader|translator|introduction)\)|-\s*(?:author|narrator|reader|translator|introductions?|foreword|afterword))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PeopleRole();

    [GeneratedRegex(@"^(?:jr|sr|ii|iii|iv|ph\.?d|m\.?d|esq)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex NameSuffix();

    [GeneratedRegex(@"\s*[\[(][^()\[\]]*\bedition[\])]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionNote();

    [GeneratedRegex(@"(?<=(?:^|[\s.])\p{L}\.)\s+(?=\p{L}\.)")]
    private static partial Regex SplitInitials();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
