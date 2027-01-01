using System.Collections.Frozen;

namespace Vora.Application.Books.Files.Kindle;

internal static class KindleMetadata
{
    private static readonly FrozenDictionary<int, string> Languages = new Dictionary<int, string>
    {
        [1] = "ar", [2] = "bg", [3] = "ca", [4] = "zh", [5] = "cs", [6] = "da", [7] = "de", [8] = "el", [9] = "en", [10] = "es",
        [11] = "fi", [12] = "fr", [13] = "he", [14] = "hu", [15] = "is", [16] = "it", [17] = "ja", [18] = "ko", [19] = "nl", [20] = "no",
        [21] = "pl", [22] = "pt", [24] = "ro", [25] = "ru", [26] = "hr", [27] = "sk", [29] = "sv", [30] = "th", [31] = "tr", [33] = "id",
        [34] = "uk", [36] = "sl", [37] = "et", [38] = "lv", [39] = "lt", [41] = "fa", [42] = "vi", [45] = "eu", [54] = "af", [57] = "hi"
    }.ToFrozenDictionary();

    public static BookMetadata Read(KindleHeader header, KindleHeader first)
    {
        var isbns = header.Texts(104).Concat(header.Texts(112)).Select(BookIdentifiers.Isbn13).OfType<string>().Distinct().ToList();
        var asin = header.Texts(113).Concat(header.Texts(504)).Select(BookIdentifiers.Asin).FirstOrDefault(value => value is not null);
        var language = header.Text(524) ?? Languages.GetValueOrDefault((int)(header.Locale & 0xFF));

        return new BookMetadata
        {
            Title = header.Text(503) ?? header.FullName ?? first.FullName,
            Creators = header.Texts(100).SelectMany(name => BookNames.Read(name, null, ["aut"])).DistinctBy(person => person.Name).ToList(),
            Contributors = header.Texts(108).Where(name => !IsTool(name)).SelectMany(name => BookNames.Read(name, null, [])).DistinctBy(person => person.Name).ToList(),
            Languages = language is null || language.Equals("und", StringComparison.OrdinalIgnoreCase) ? [] : [language],
            Identifiers =
            [
                .. isbns.Select(isbn => new BookIdentifier("ISBN", isbn)),
                .. asin is null ? [] : new[] { new BookIdentifier("ASIN", asin) }
            ],
            Isbns = isbns,
            Asin = asin,
            Publisher = header.Text(101),
            Published = BookDates.Parse(header.Text(106)),
            Description = header.Text(103),
            Subjects = header.Texts(105).SelectMany(subject => subject.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct().ToList(),
            Rights = header.Text(109)
        };
    }

    private static bool IsTool(string contributor) =>
        contributor.Contains("calibre", StringComparison.OrdinalIgnoreCase) || contributor.Contains("kindlegen", StringComparison.OrdinalIgnoreCase);
}
