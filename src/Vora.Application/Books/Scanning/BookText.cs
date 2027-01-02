using System.Net;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

public static partial class BookText
{
    private const int LongestText = 64 * 1024;

    public static string? Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Length > LongestText) text = text[..LongestText];

        var plain = WebUtility.HtmlDecode(WithoutTags(text));
        if (Tag().IsMatch(plain)) plain = WebUtility.HtmlDecode(WithoutTags(plain));

        plain = plain.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ');
        plain = SpacesInLine().Replace(plain, " ");
        plain = SpacesAroundBreak().Replace(plain, "\n");
        plain = Heading().Replace(ManyBreaks().Replace(plain, "\n\n").Trim(), string.Empty);
        return plain.Length == 0 ? null : plain;
    }

    private static string WithoutTags(string text)
    {
        if (!text.Contains('<')) return text;
        text = Invisible().Replace(text, " ");
        text = Block().IsMatch(text) ? LineBreak().Replace(text, " ") : text;
        text = Break().Replace(text, "\n");
        text = Block().Replace(text, "\n\n");
        return Tag().Replace(text, string.Empty);
    }

    [GeneratedRegex(@"^(?:(?:editorial review|summary)\s*:|(?:product description|amazon\.com review)\s*(?::|\n))\s*(?=\S)", RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Invisible();

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex Break();

    [GeneratedRegex(@"</?(?:p|div|li|ul|ol|h[1-6]|blockquote|tr)\b[^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Block();

    [GeneratedRegex(@"</?[a-z!][^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex SpacesInLine();

    [GeneratedRegex(@"[ \t]*\n[ \t]*")]
    private static partial Regex SpacesAroundBreak();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ManyBreaks();
}
