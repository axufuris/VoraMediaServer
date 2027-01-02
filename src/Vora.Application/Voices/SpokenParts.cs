namespace Vora.Application.Voices;

internal static class SpokenParts
{
    public const int Longest = 300;

    public static IEnumerable<(int Start, string Text)> Of(string text)
    {
        var start = 0;
        while (text.Length - start > Longest)
        {
            var window = text.AsSpan(start, Longest);
            var cut = After(window, ".!?…") ?? After(window, ";:—") ?? After(window, ",") ?? window.LastIndexOf(' ') switch { > 0 and var space => space + 1, _ => Longest };
            yield return (start, text.Substring(start, cut));
            start += cut;
        }
        if (start < text.Length) yield return (start, text[start..]);
    }

    private static int? After(ReadOnlySpan<char> window, string marks)
    {
        for (var at = window.Length - 2; at > 0; at--)
        {
            if (marks.Contains(window[at]) && (char.IsWhiteSpace(window[at + 1]) || window[at + 1] is '"' or '”' or '>' or '»')) return at + 2;
        }
        return null;
    }
}
