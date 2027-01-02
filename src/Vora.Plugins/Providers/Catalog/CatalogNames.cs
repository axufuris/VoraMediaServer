using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vora.Plugins.Providers.Catalog;

internal enum TitleMatch
{
    None,
    MainTitle,
    Whole
}

internal static partial class CatalogNames
{
    private static readonly HashSet<string> Articles = ["the", "a", "an"];
    private static readonly HashSet<string> NameSuffixes = ["jr", "sr", "ii", "iii", "iv", "phd", "md"];
    private static readonly string[] PersonSeparators = [";", "&", "/", " and ", " with "];

    public static string Key(string? name)
    {
        var words = Words(name);
        return string.Join(' ', words.Count > 1 && Articles.Contains(words[0]) ? words.Skip(1) : words);
    }

    public static string SearchWords(string? name)
    {
        var words = Words(name).Where(word => word != "and").ToList();
        return string.Join(' ', words.Count > 1 && Articles.Contains(words[0]) ? words.Skip(1) : words);
    }

    public static string? MainTitle(string? title)
    {
        var end = title?.IndexOf(": ", StringComparison.Ordinal) ?? -1;
        return end > 0 ? title![..end].Trim() : null;
    }

    private static string? FirstOfTwoTitles(string? title) =>
        title != null && SecondTitle().Match(title) is { Success: true, Index: > 0 } second ? title[..second.Index] : null;

    public static TitleMatch Match(string? wanted, string? title, string? subtitle = null)
    {
        var wantedKey = Key(wanted);
        var titleKey = Key(title);
        if (wantedKey.Length == 0 || titleKey.Length == 0) return TitleMatch.None;
        if (wantedKey == titleKey || wantedKey == Key(FirstOfTwoTitles(title)) || titleKey == Key(FirstOfTwoTitles(wanted)) || (subtitle != null && wantedKey == Key($"{title} {subtitle}"))) return TitleMatch.Whole;
        if (MainTitle(title) is { } main && Key(main) == wantedKey) return TitleMatch.MainTitle;
        if (subtitle == null && MainTitle(title) == null && MainTitle(wanted) is { } wantedMain && Key(wantedMain) == titleKey) return TitleMatch.MainTitle;
        return TitleMatch.None;
    }

    public static bool AnyPersonMatches(string wanted, IEnumerable<string> people)
    {
        var wantedPeople = SplitPeople(wanted).Select(PersonWords).Where(words => words.Count > 0).ToList();
        return people.Select(PersonWords).Any(words => wantedPeople.Any(w => SamePerson(w, words)));
    }

    public static bool SamePerson(string one, string other) => SamePerson(PersonWords(one), PersonWords(other));

    public static bool FitTogether(string one, string other)
    {
        var (first, second) = (PersonWords(one), PersonWords(other));
        return SamePerson(first, second)
            && first.Skip(1).SkipLast(1).Zip(second.Skip(1).SkipLast(1)).All(middle => middle.First.StartsWith(middle.Second, StringComparison.Ordinal) || middle.Second.StartsWith(middle.First, StringComparison.Ordinal));
    }

    public static string FamilyKey(string name) => PersonWords(name) is { Count: > 0 } words ? $"{words[0][0]}|{words[^1]}" : string.Empty;

    public static string WithoutEdition(string title) => EditionNote().Replace(title, string.Empty) is { Length: > 0 } work ? work : title;

    private static bool SamePerson(List<string> one, List<string> other)
    {
        if (one.Count == 0 || other.Count == 0 || one[^1] != other[^1]) return false;
        if (one.Count == 1 || other.Count == 1) return one.Count == other.Count;
        var (first, second) = (one[0], other[0]);
        return first.StartsWith(second, StringComparison.Ordinal) || second.StartsWith(first, StringComparison.Ordinal);
    }

    private static IEnumerable<string> SplitPeople(string people)
    {
        foreach (var part in people.Split(PersonSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var names = part.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (names.Length <= 2) yield return part;
            var isList = names.Length > 2 || (names.Length == 2 && names.All(name => name.Contains(' ')));
            if (!isList) continue;
            foreach (var name in names) yield return name;
        }
    }

    private static List<string> PersonWords(string name)
    {
        var comma = name.IndexOf(',');
        if (comma > 0)
        {
            var after = Words(name[(comma + 1)..]);
            name = after.All(NameSuffixes.Contains) ? name[..comma] : $"{name[(comma + 1)..]} {name[..comma]}";
        }
        var words = Words(name);
        while (words.Count > 1 && NameSuffixes.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return words;
    }

    private static List<string> Words(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return [];
        var plain = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (c is '\'' or '\u2019' or '\u2018' or '`') continue;
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c == '&') plain.Append(" and ");
            else plain.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return plain.ToString().Normalize(NormalizationForm.FormC).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    [GeneratedRegex(@"\s*[\[(][^()\[\]]*\bedition[\])]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionNote();

    [GeneratedRegex(@"[;,]?\s+or,\s+|;\s+or\s+", RegexOptions.IgnoreCase)]
    private static partial Regex SecondTitle();
}
