namespace Vora.Plugins.Providers.Catalog;

internal static class Isbns
{
    public static string? Clean(string? isbn)
    {
        if (isbn == null) return null;
        var digits = new string(isbn.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        if (digits.StartsWith("ISBN", StringComparison.Ordinal)) digits = digits[4..];
        return IsIsbn13(digits) || IsIsbn10(digits) ? digits : null;
    }

    private static bool IsIsbn13(string digits) =>
        digits.Length == 13
        && digits.All(char.IsAsciiDigit)
        && (digits.StartsWith("978", StringComparison.Ordinal) || digits.StartsWith("979", StringComparison.Ordinal))
        && digits.Select((digit, i) => (digit - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;

    private static bool IsIsbn10(string digits) =>
        digits.Length == 10
        && digits[..9].All(char.IsAsciiDigit)
        && (char.IsAsciiDigit(digits[9]) || digits[9] == 'X')
        && digits.Select((digit, i) => (digit == 'X' ? 10 : digit - '0') * (10 - i)).Sum() % 11 == 0;
}
