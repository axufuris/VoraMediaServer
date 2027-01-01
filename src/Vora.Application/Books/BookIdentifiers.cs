using System.Text.RegularExpressions;

namespace Vora.Application.Books;

public static partial class BookIdentifiers
{
    public static string? Asin(string? text)
    {
        var trimmed = text?.Trim().ToUpperInvariant();
        return trimmed != null && WholeAsin().IsMatch(trimmed) ? trimmed : null;
    }

    public static string? AsinIn(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var match = AsinInsideName().Match(name);
        return match.Success ? match.Value : null;
    }

    public static string? Isbn13(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var characters = new string(text.Where(c => char.IsAsciiDigit(c) || c is 'x' or 'X').ToArray()).ToUpperInvariant();
        return characters.Length switch
        {
            13 when characters.All(char.IsAsciiDigit) && CheckDigit13(characters) == characters[12] => characters,
            10 when CheckDigit10(characters) == characters[9] => FromIsbn10(characters),
            _ => null
        };
    }

    private static string FromIsbn10(string isbn)
    {
        var body = "978" + isbn[..9];
        return body + CheckDigit13(body);
    }

    private static char CheckDigit13(string digits)
    {
        var sum = digits.Take(12).Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
        return (char)('0' + (10 - sum % 10) % 10);
    }

    private static char? CheckDigit10(string digits)
    {
        if (!digits[..9].All(char.IsAsciiDigit)) return null;
        var sum = digits.Take(9).Select((c, i) => (c - '0') * (10 - i)).Sum();
        var check = (11 - sum % 11) % 11;
        return check == 10 ? 'X' : (char)('0' + check);
    }

    [GeneratedRegex(@"^(?:B0[0-9A-Z]{8}|[0-9]{9}[0-9X])$")]
    private static partial Regex WholeAsin();

    [GeneratedRegex(@"(?<![0-9A-Za-z])B0[0-9A-Z]{8}(?![0-9A-Za-z])")]
    private static partial Regex AsinInsideName();
}
