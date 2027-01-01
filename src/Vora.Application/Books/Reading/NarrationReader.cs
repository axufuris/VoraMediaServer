using System.Globalization;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading;

internal sealed record NarrationClip(string Page, string Fragment, string Audio, double Begin, double? End);

internal static class NarrationReader
{
    public static IReadOnlyList<NarrationClip> Read(EpubFile epub, IEnumerable<EpubResource> pages, EbookAddresses addresses)
    {
        var clips = new List<NarrationClip>();
        foreach (var overlay in pages.Select(page => page.MediaOverlayPath).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            try
            {
                var folder = EpubPath.Folder(overlay);
                foreach (var pair in BookXml.Load(epub.ReadResource(overlay), BookArchiveLimits.Default, overlay).DescendantsNamed("par"))
                {
                    var text = pair.ElementsNamed("text").FirstOrDefault()?.Attr("src");
                    var audio = pair.ElementsNamed("audio").FirstOrDefault();
                    if (EpubPath.Fragment(text) is not { } fragment
                        || Find(text) is not { } page
                        || Find(audio?.Attr("src")) is not { } sound) continue;
                    var begin = Seconds(audio?.Attr("clipBegin")) ?? 0;
                    var end = Seconds(audio?.Attr("clipEnd"));
                    if (end <= begin) continue;
                    clips.Add(new NarrationClip(page, fragment, sound, begin, end));
                    if (clips.Count >= EbookLimits.MostNarrationItems) return clips;
                }

                string? Find(string? address) => EpubPath.Resolve(folder, address) is { } path ? addresses.Find(path) : null;
            }
            catch (BookFileException)
            {
            }
        }
        return clips;
    }

    public static double? Seconds(string? clock)
    {
        var text = clock?.Trim() ?? "";
        if (text.StartsWith("npt=", StringComparison.OrdinalIgnoreCase)) text = text[4..];
        if (text.Contains(':'))
        {
            var parts = text.Split(':');
            if (parts.Length > 3) return null;
            double total = 0;
            foreach (var part in parts)
            {
                if (Number(part) is not { } value) return null;
                total = total * 60 + value;
            }
            return total;
        }

        var (length, unit) = text switch
        {
            _ when text.EndsWith("ms", StringComparison.Ordinal) => (2, 0.001),
            _ when text.EndsWith("min", StringComparison.Ordinal) => (3, 60d),
            _ when text.EndsWith('h') => (1, 3600d),
            _ when text.EndsWith('s') => (1, 1d),
            _ => (0, 1d)
        };
        return Number(text[..^length]) * unit;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
}
