using System.Text;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Recaps;

internal sealed partial class RecapNames
{
    private readonly string _text;
    private readonly HashSet<string> _words;

    public RecapNames(string text)
    {
        _text = text.Normalize(NormalizationForm.FormC);
        _words = Words().Matches(_text).Select(word => word.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool Knows(string name) =>
        Words().Matches(name.Normalize(NormalizationForm.FormC)).Select(word => word.Value).Where(word => !char.IsLower(word[0])).All(IsIn);

    public static bool IsProper(string name) => Words().Matches(name).Any(word => !char.IsLower(word.Value[0]));

    public IReadOnlyList<T> Keep<T>(IReadOnlyList<T> people, Func<T, string> name, Func<T, string> about, Func<T, IEnumerable<string>>? others = null)
    {
        var unknown = people.SelectMany(person => (others?.Invoke(person) ?? []).Prepend(name(person))).Where(one => !Knows(one)).ToList();
        return people.Where(person => Knows(name(person)) && !unknown.Any(one => about(person).Contains(one, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private bool IsIn(string word) =>
        _words.Contains(word) || !char.IsUpper(word[0]) && _text.Contains(word, StringComparison.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{M}]+")]
    private static partial Regex Words();
}
