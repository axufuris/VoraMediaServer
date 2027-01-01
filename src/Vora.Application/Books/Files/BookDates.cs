using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Files;

internal static partial class BookDates
{
    private const int EarliestYear = 1000;
    private const int LatestYear = 2200;

    public static BookPublicationDate? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();

        var iso = IsoDate().Match(text);
        if (iso.Success)
        {
            return Create(Number(iso.Groups[1]), Number(iso.Groups[2]), Number(iso.Groups[3]));
        }

        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && HasYear(text))
        {
            return Create(date.Year, date.Month, date.Day);
        }

        var year = AnyYear().Match(text);
        return year.Success ? Create(Number(year.Groups[1]), 0, 0) : null;
    }

    private static BookPublicationDate? Create(int year, int month, int day)
    {
        if (year is < EarliestYear or > LatestYear) return null;
        if (month is < 1 or > 12) return new BookPublicationDate(year, null, null);
        return day < 1 || day > DateTime.DaysInMonth(year, month)
            ? new BookPublicationDate(year, month, null)
            : new BookPublicationDate(year, month, day);
    }

    private static int Number(Group group) =>
        group.Success ? int.Parse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : 0;

    private static bool HasYear(string text) => AnyYear().IsMatch(text);

    [GeneratedRegex(@"^([0-9]{4})(?:-([0-9]{1,2})(?:-([0-9]{1,2}))?)?(?![0-9])")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"(?<![0-9])([12][0-9]{3})(?![0-9])")]
    private static partial Regex AnyYear();
}
