using System.Globalization;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Processing;

namespace Vora.Application.Artwork.Drawn;

internal sealed class DrawnCoverFonts
{
    private const string ResourcePrefix = "DrawnCoverFonts/";
    private static readonly string[] Order = ["latin-cover", "latin-ext", "cyrillic", "greek", "extra"];
    private static readonly string[] WideSystemFonts =
        ["DejaVu Sans", "Noto Sans", "Noto Sans CJK JP", "Segoe UI", "Yu Gothic", "Microsoft YaHei", "Malgun Gothic", "Nirmala UI", "Leelawadee UI", "Arial Unicode MS", "Arial"];

    public static readonly DrawnCoverFonts Shared = new();

    private readonly Lazy<Face[]> _faces = new(Load);

    public bool CanWrite(string text) => Graphemes(text).All(grapheme => FaceFor(grapheme) != null);

    public RichTextOptions Options(string text, float size)
    {
        var fonts = new Dictionary<Face, Font>();
        var runs = new List<RichTextRun>();
        Face? running = null;
        var index = 0;
        foreach (var grapheme in Graphemes(text))
        {
            var face = running != null && running.Writes(grapheme) && (running.IsOurs || string.IsNullOrWhiteSpace(grapheme)) ? running : FaceFor(grapheme) ?? _faces.Value[0];
            if (face != running) runs.Add(new RichTextRun { Start = index, Font = FontOf(face) });
            runs[^1].End = ++index;
            running = face;
        }
        return new RichTextOptions(runs.Count == 0 ? FontOf(_faces.Value[0]) : runs[0].Font ?? FontOf(_faces.Value[0])) { TextRuns = runs };

        Font FontOf(Face face)
        {
            if (!fonts.TryGetValue(face, out var font)) fonts[face] = font = face.At(size);
            return font;
        }
    }

    private Face? FaceFor(string grapheme) => Array.Find(_faces.Value, face => face.Writes(grapheme));

    private static IEnumerable<string> Graphemes(string text)
    {
        var graphemes = StringInfo.GetTextElementEnumerator(text);
        while (graphemes.MoveNext()) yield return graphemes.GetTextElement();
    }

    private static Face[] Load()
    {
        var assembly = typeof(DrawnCoverFonts).Assembly;
        var faces = new List<Face>();
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)).OrderBy(PlaceOf))
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream != null) faces.Add(new Face(new FontCollection().Add(stream), IsOurs: true));
        }
        foreach (var name in WideSystemFonts)
        {
            if (SystemFonts.TryGet(name, out var family)) faces.Add(new Face(family, IsOurs: false));
        }
        return [.. faces];
    }

    private static int PlaceOf(string resource)
    {
        var place = Array.FindIndex(Order, part => resource.Contains(part, StringComparison.Ordinal));
        return place < 0 ? Order.Length : place;
    }

    private sealed record Face(FontFamily Family, bool IsOurs)
    {
        private readonly HashSet<int> _letters = [.. Family.CreateFont(16).FontMetrics.GetAvailableCodePoints().ToArray().Select(letter => letter.Value)];

        public Font At(float size) => Family.CreateFont(size, IsOurs ? FontStyle.Regular : FontStyle.Bold);

        public bool Writes(string grapheme) =>
            grapheme.EnumerateRunes().All(rune => IsInvisible(rune) || _letters.Contains(rune.Value));

        private static bool IsInvisible(Rune rune) =>
            Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control;
    }
}
