using System.Globalization;

namespace Vora.Application.Books.Details;

public static class BookLanguages
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Codes = new(() =>
    {
        var codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.TwoLetterISOLanguageName.Length == 2 && c.Name == c.TwoLetterISOLanguageName))
        {
            codes.TryAdd(culture.EnglishName, culture.Name);
            codes.TryAdd(culture.ThreeLetterISOLanguageName, culture.Name);
            codes.TryAdd(culture.Name, culture.Name);
        }
        foreach (var (bibliographic, code) in new[] { ("fre", "fr"), ("ger", "de"), ("dut", "nl"), ("chi", "zh"), ("cze", "cs"), ("gre", "el"), ("rum", "ro"), ("per", "fa"), ("slo", "sk"), ("wel", "cy"), ("ice", "is") })
        {
            codes[bibliographic] = code;
        }
        return codes;
    });

    public static string? CodeFor(string? language) => language == null ? null : Codes.Value.GetValueOrDefault(language.Trim());
}
