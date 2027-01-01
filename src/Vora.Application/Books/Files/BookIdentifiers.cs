using System.Text.RegularExpressions;

namespace Vora.Application.Books.Files;

public static partial class BookIdentifiers
{
    public static string? Isbn13(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = IsbnPrefix().Replace(value.Trim(), "");
        var digits = new string(text.Where(character => char.IsAsciiDigit(character) || character is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (text.Any(character => !char.IsAsciiDigit(character) && character is not ('X' or 'x' or '-' or ' ' or '\u2010' or '\u2011' or '\u2013'))) return null;

        return digits.Length switch
        {
            13 when digits.StartsWith("978", StringComparison.Ordinal) || digits.StartsWith("979", StringComparison.Ordinal) =>
                !digits.Contains('X') && CheckDigit13(digits) == digits[12] ? digits : null,
            10 when IsIsbn10(digits) => ToIsbn13(digits),
            _ => null
        };
    }

    public static string? Asin(string? value)
    {
        var text = value?.Trim().ToUpperInvariant();
        return text is not null && AsinShape().IsMatch(text) ? text : null;
    }

    private static bool IsIsbn10(string digits)
    {
        if (digits.AsSpan(0, 9).Contains('X')) return false;
        var sum = 0;
        for (var index = 0; index < 10; index++)
        {
            sum += (10 - index) * (digits[index] == 'X' ? 10 : digits[index] - '0');
        }
        return sum % 11 == 0;
    }

    private static string ToIsbn13(string isbn10)
    {
        var body = "978" + isbn10[..9];
        return body + CheckDigit13(body);
    }

    private static char CheckDigit13(string digits)
    {
        var sum = 0;
        for (var index = 0; index < 12; index++)
        {
            sum += (digits[index] - '0') * (index % 2 == 0 ? 1 : 3);
        }
        return (char)('0' + (10 - sum % 10) % 10);
    }

    [GeneratedRegex(@"^(?:urn:)?isbn(?:-1[03])?\s*[:=]?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex IsbnPrefix();

    [GeneratedRegex("^B0[0-9A-Z]{8}$")]
    private static partial Regex AsinShape();
}
