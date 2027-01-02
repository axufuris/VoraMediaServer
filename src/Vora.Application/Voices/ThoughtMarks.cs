using System.Text.RegularExpressions;

namespace Vora.Application.Voices;

/// <summary>Marks some books put around speech in place of quotation marks, such as &lt;Run!&gt;. The apps' own voices follow the same rule, see docs/voices.md.</summary>
internal static partial class ThoughtMarks
{
    private const int Nearby = 24;

    /// <summary>What a mark says between two numbers, as in 5 &lt; 7. Null where it only stands around words.</summary>
    public static string[]? Compared(string text, int at, int length)
    {
        var mark = text.AsSpan(at, length);
        if (mark is "≤") return ["less", "than", "or", "equal", "to"];
        if (mark is "≥") return ["greater", "than", "or", "equal", "to"];
        if (mark is not ("<" or ">" or "<=" or ">=")) return null;
        if (!IsBetweenValues(text, at, length)) return null;
        string[] said = [mark[0] == '<' ? "less" : "greater", "than"];
        return length == 1 ? said : [.. said, "or", "equal", "to"];
    }

    public static string AsQuote(string mark) => OpeningMark().IsMatch(mark) ? "“" : "”";

    private static bool IsBetweenValues(string text, int at, int length)
    {
        var before = text[Math.Max(0, at - Nearby)..at];
        var after = text[(at + length)..Math.Min(text.Length, at + length + Nearby)];
        var isSpaced = before.Length > 0 && char.IsWhiteSpace(before[^1]);
        if (isSpaced != (after.Length > 0 && char.IsWhiteSpace(after[0]))) return false;
        before = before.TrimEnd();
        after = after.TrimStart();
        if (ValueBefore().IsMatch(before) && ValueAfter().IsMatch(after)) return true;
        return isSpaced && WordBefore().IsMatch(before) && NumberAfter().IsMatch(after) && text.Count(letter => letter is '<' or '>') == 1;
    }

    [GeneratedRegex("^[<＜«‹⟨⟪〈《{]")]
    private static partial Regex OpeningMark();

    [GeneratedRegex(@"(?:^|[^\p{L}\p{N}'’])(?:\p{L}|\p{N}+%?)\z")]
    private static partial Regex ValueBefore();

    [GeneratedRegex(@"^(?:[$£€]?[-−]?\.?\p{N}|\p{L}(?![\p{L}\p{N}'’]))")]
    private static partial Regex ValueAfter();

    [GeneratedRegex(@"[\p{L}\p{N}%)]\z")]
    private static partial Regex WordBefore();

    [GeneratedRegex(@"^[$£€]?[-−]?\.?\p{N}")]
    private static partial Regex NumberAfter();
}
