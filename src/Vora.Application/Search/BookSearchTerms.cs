using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Search;

public sealed partial record BookSearchTerms(string Name, string Number, decimal Position)
{
    public static BookSearchTerms? From(string? query)
    {
        var match = NamedBook().Match((query ?? string.Empty).Trim());
        if (!match.Success) return null;
        var number = match.Groups["number"].Value;
        return new BookSearchTerms(match.Groups["name"].Value.TrimEnd(' ', ',', ':', '-'), number, decimal.Parse(number.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"^(?<name>.*?[^\s,:-][,:-]?)\s+(?:-\s+)?(?:(?:book|volume|vol\.?|part|no\.?|nr\.?)\s*)?#?(?<number>\d{1,5}(?:[.,]\d{1,2})?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedBook();
}
