using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Vora.Application.Books.Files;

internal static partial class BookXml
{
    private static readonly HashSet<string> XmlEntities = new(StringComparer.Ordinal) { "amp", "lt", "gt", "quot", "apos" };

    public static XDocument Load(byte[] content, BookArchiveLimits limits, string name)
    {
        if (content.Length > limits.MaxXmlBytes)
        {
            throw new BookFileException(BookFileProblem.TooLarge, $"{name} is too large to read.");
        }
        return Parse(Decode(content), limits, name);
    }

    public static XDocument Parse(string text, BookArchiveLimits limits, string name)
    {
        text = NamedEntity().Replace(text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n', '\0'), ToCharacters);
        try
        {
            RefuseDeepNesting(text, limits, name);
            using var reader = CreateReader(text, limits);
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new BookFileException(BookFileProblem.Damaged, $"{name} isn't valid XML: {ex.Message}", ex);
        }
    }

    public static string Decode(byte[] content)
    {
        if (content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        if (content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(content, 2, content.Length - 2);
        if (content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(content, 2, content.Length - 2);

        var declared = DeclaredEncoding().Match(Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 200)));
        if (declared.Success && FindEncoding(declared.Groups[1].Value) is { } encoding) return encoding.GetString(content);
        return DecodeUnlabelled(content);
    }

    public static string DecodeUnlabelled(byte[] content)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252.GetString(content);
        }
    }

    public static Encoding Windows1252 { get; } =
        CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    private static Encoding? FindEncoding(string label)
    {
        if (label.StartsWith("utf-16", StringComparison.OrdinalIgnoreCase) || label.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(label) ?? Encoding.GetEncoding(label);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static void RefuseDeepNesting(string text, BookArchiveLimits limits, string name)
    {
        using var reader = CreateReader(text, limits);
        while (reader.Read())
        {
            if (reader.Depth > limits.MaxXmlDepth)
            {
                throw new BookFileException(BookFileProblem.UnsafeXml, $"{name} nests its elements deeper than any book does.");
            }
        }
    }

    private static XmlReader CreateReader(string text, BookArchiveLimits limits) =>
        XmlReader.Create(new StringReader(text), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = limits.MaxXmlBytes,
            CheckCharacters = true
        });

    private static string ToCharacters(Match match)
    {
        if (XmlEntities.Contains(match.Groups[1].Value)) return match.Value;
        var decoded = WebUtility.HtmlDecode(match.Value);
        return decoded == match.Value ? match.Value : $"&#{char.ConvertToUtf32(decoded, 0)};";
    }

    [GeneratedRegex("&([A-Za-z][A-Za-z0-9]{1,31});")]
    private static partial Regex NamedEntity();

    [GeneratedRegex("""^\s*<\?xml[^>]*\sencoding\s*=\s*["']([A-Za-z0-9._-]+)["']""")]
    private static partial Regex DeclaredEncoding();
}
