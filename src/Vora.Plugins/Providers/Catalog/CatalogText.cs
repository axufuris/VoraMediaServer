using System.Net;
using System.Text.RegularExpressions;

namespace Vora.Plugins.Providers.Catalog;

internal static partial class CatalogText
{
    public static string? FromHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var text = Replace(NotProse(), html, " ");
        text = LineEnd().Replace(text, "\n");
        text = ParagraphEnd().Replace(text, "\n\n");
        text = Tag().Replace(text, string.Empty);
        return Tidy(WebUtility.HtmlDecode(text));
    }

    public static string? FromMarkdown(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return null;
        var text = SourceNote().Replace(markdown, string.Empty);
        text = LinkDefinition().Replace(text, string.Empty);
        text = InlineLink().Replace(text, "$1");
        text = Replace(Emphasis(), text, "$2");
        return Tidy(text);
    }

    public static string? Tidy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(line => Spaces().Replace(line, " ").Trim());
        var tidy = BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
        return tidy.Length == 0 ? null : tidy;
    }

    private static string Replace(Regex pattern, string text, string replacement)
    {
        try
        {
            return pattern.Replace(text, replacement);
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
    }

    [GeneratedRegex(@"<(script|style|table|figure)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 1000)]
    private static partial Regex NotProse();

    [GeneratedRegex(@"<br\s*/?>|</li\s*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"</(p|div|h[1-6]|ul|ol|blockquote)\s*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ParagraphEnd();

    [GeneratedRegex(@"</?[a-zA-Z!][^>]*>", RegexOptions.NonBacktracking)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\(\s*\[source\](\[[^\]]*\]|\([^)]*\))\.?\s*\)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex SourceNote();

    [GeneratedRegex(@"^\s*\[[^\]]+\]:\s*\S+.*$", RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex LinkDefinition();

    [GeneratedRegex(@"\[([^\]]+)\](\([^)]*\)|\[[^\]]*\])", RegexOptions.NonBacktracking)]
    private static partial Regex InlineLink();

    [GeneratedRegex(@"(\*\*|\*)([^*\n]+)\1", RegexOptions.None, 1000)]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"[^\S\n]+", RegexOptions.NonBacktracking)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}", RegexOptions.NonBacktracking)]
    private static partial Regex BlankLines();
}
