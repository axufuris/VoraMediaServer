using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Comics.Panels;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public static class ComicTextLayout
{
    private const int WorkingWidth = 1200;
    private const double LeastSure = 0.6;
    private const double UprightShape = 1.5;
    private const double SameLine = 0.5;
    private const double WordGap = 0.7;
    private const double LineGap = 0.9;
    private const double LineOverlap = 0.25;
    private const double LargestDifference = 2;
    private const double BoxFullness = 0.92;
    private const double LoudLetters = 1.8;
    private const int SoundWords = 3;
    private const int ShortText = 3;
    private const double SureOfShort = 0.9;
    private const int PlainSpread = 40;
    private const int PlainLight = 190;
    private const char WideFrom = '\uff01';
    private const char WideTo = '\uff5e';
    private static readonly DecoderOptions FirstFrame = new() { MaxFrames = 1 };

    private sealed record Line(Rectangle Box, string Text, double Sureness, bool IsUpright)
    {
        public int Size => IsUpright ? Box.Width : Box.Height;
    }

    public static IReadOnlyList<ComicTextRegion> Group(byte[] picture, IReadOnlyList<ComicTextLine> found)
    {
        using var image = Image.Load<Rgb24>(FirstFrame, picture);
        if (image.Width > WorkingWidth) image.Mutate(page => page.Resize(WorkingWidth, 0));
        var shape = new BalloonShape(new PagePixels(image));
        var lines = found.Where(line => line.Sureness >= LeastSure && line.Text.Any(char.IsLetterOrDigit)).Select(line => OnPage(line, image.Bounds)).OfType<Line>().ToList();
        if (lines.Count == 0) return [];

        var usual = lines.Select(line => line.Size).Order().ElementAt(lines.Count / 2);
        return Grouped(lines, shape)
            .Select(group => Describe(group, shape, usual, image.Bounds))
            .OfType<ComicTextRegion>()
            .ToList();
    }

    public static IReadOnlyList<ComicTextRegion> InOrder(IReadOnlyList<ComicTextRegion> regions, IReadOnlyList<ComicPanel> panels, bool rightToLeft, bool isDoublePage)
    {
        if (panels.Count == 0) return Sorted(regions, isDoublePage).ToList();
        return regions
            .Select(region => region with { Panel = PanelOf(region.Place, panels) })
            .GroupBy(region => region.Panel)
            .OrderBy(group => group.Key)
            .SelectMany(group => Sorted([.. group], false))
            .ToList();

        IEnumerable<ComicTextRegion> Sorted(IReadOnlyList<ComicTextRegion> some, bool acrossTwoPages)
        {
            var byPlace = some.ToLookup(region => region.Place);
            return ComicPanelOrder.Sort(byPlace.Select(each => each.Key).ToList(), rightToLeft, acrossTwoPages).SelectMany(place => byPlace[place]);
        }
    }

    private static Line? OnPage(ComicTextLine line, Rectangle page)
    {
        var box = Rectangle.Intersect(
            Rectangle.FromLTRB((int)(line.Place.Left * page.Width), (int)(line.Place.Top * page.Height), (int)Math.Ceiling(line.Place.Right * page.Width), (int)Math.Ceiling(line.Place.Bottom * page.Height)), page);
        return box is { Width: > 1, Height: > 1 } ? new Line(box, line.Text, line.Sureness, box.Height > box.Width * UprightShape && line.Text.Length > 1) : null;
    }

    private static List<List<Line>> Grouped(List<Line> lines, BalloonShape shape)
    {
        var group = Enumerable.Range(0, lines.Count).ToArray();
        for (var a = 0; a < lines.Count; a++)
        {
            for (var b = a + 1; b < lines.Count; b++)
            {
                if (Top(a) != Top(b) && IsNextTo(lines[a], lines[b]) && shape.IsClearBetween(lines[a].Box, lines[b].Box)) group[Top(b)] = Top(a);
            }
        }
        return lines.Select((line, at) => (line, at)).GroupBy(each => Top(each.at), each => each.line).Select(each => each.ToList()).ToList();

        int Top(int at)
        {
            while (group[at] != at) at = group[at];
            return at;
        }
    }

    private static bool IsNextTo(Line a, Line b)
    {
        if (a.IsUpright != b.IsUpright) return false;
        int small = Math.Min(a.Size, b.Size), large = Math.Max(a.Size, b.Size);
        if (large > small * LargestDifference) return false;
        int across = Shared(a.Box.Left, a.Box.Right, b.Box.Left, b.Box.Right), down = Shared(a.Box.Top, a.Box.Bottom, b.Box.Top, b.Box.Bottom);
        var (along, beside, length) = a.IsUpright
            ? (down, across, Math.Min(a.Box.Height, b.Box.Height))
            : (across, down, Math.Min(a.Box.Width, b.Box.Width));
        return beside >= small * SameLine ? along >= -small * WordGap : beside >= -small * LineGap && along >= length * LineOverlap;
    }

    private static int Shared(int from, int to, int otherFrom, int otherTo) => Math.Min(to, otherTo) - Math.Max(from, otherFrom);

    private static ComicTextRegion? Describe(List<Line> lines, BalloonShape shape, int usual, Rectangle page)
    {
        var box = lines.Select(line => line.Box).Aggregate(Rectangle.Union);
        var text = Joined(lines);
        var (bounds, fullness) = shape.Around(box);
        var isClosed = bounds.Width < box.Width * 2.5 && bounds.Height < box.Height * 2.5;
        var letters = text.Count(char.IsLetter);
        if (letters == 0 || (letters <= ShortText && (!isClosed || lines.Average(line => line.Sureness) < SureOfShort))) return null;

        var isLoud = lines.Max(line => line.Size) >= usual * LoudLetters && text.Count(c => c == ' ') < SoundWords;
        var kind = isLoud && (!isClosed || fullness < 0.5) ? ComicTextKind.Sound
            : isClosed && fullness >= BoxFullness || !IsPlain(shape.PaperIn(box)) ? ComicTextKind.Caption
            : ComicTextKind.Speech;
        return new ComicTextRegion(kind, new ComicPanel((double)box.Left / page.Width, (double)box.Top / page.Height, (double)box.Width / page.Width, (double)box.Height / page.Height), text, null);
    }

    private static bool IsPlain(Rgb24 paper)
    {
        int lightest = Math.Max(paper.R, Math.Max(paper.G, paper.B)), darkest = Math.Min(paper.R, Math.Min(paper.G, paper.B));
        return darkest >= PlainLight && lightest - darkest <= PlainSpread;
    }

    private static string Joined(List<Line> lines)
    {
        var text = new StringBuilder();
        foreach (var line in InLines(lines))
        {
            if (text.Length == 0)
            {
                text.Append(line.Text);
                continue;
            }
            var isBroken = text is [.., var before, '-'] && char.IsLetter(before) && char.IsLetter(line.Text[0]);
            if (isBroken) text.Length--;
            else if (!line.IsUpright) text.Append(' ');
            text.Append(line.Text);
        }
        return WithPlainMarks(text.ToString());
    }

    private static string WithPlainMarks(string text)
    {
        if (text.Any(IsEastAsianLetter)) return text;
        var plain = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] is not (>= WideFrom and <= WideTo))
            {
                plain.Append(text[at]);
                continue;
            }
            var mark = (char)(text[at] - WideFrom + '!');
            plain.Append(mark);
            if (",!?:;.".Contains(mark) && at + 1 < text.Length && char.IsLetter(text[at + 1])) plain.Append(' ');
        }
        return plain.ToString();
    }

    private static bool IsEastAsianLetter(char letter) => letter is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff' or >= '\uac00' and <= '\ud7af';

    private static IEnumerable<Line> InLines(List<Line> lines)
    {
        var waiting = lines.OrderBy(line => line.IsUpright ? -line.Box.Right : line.Box.Top).ToList();
        while (waiting.Count > 0)
        {
            var first = waiting[0];
            var row = waiting.Where(line => first.IsUpright
                ? Shared(first.Box.Left, first.Box.Right, line.Box.Left, line.Box.Right) >= Math.Min(first.Size, line.Size) * SameLine
                : Shared(first.Box.Top, first.Box.Bottom, line.Box.Top, line.Box.Bottom) >= Math.Min(first.Size, line.Size) * SameLine).ToList();
            foreach (var line in row.OrderBy(line => first.IsUpright ? line.Box.Top : line.Box.Left)) yield return line;
            waiting.RemoveAll(row.Contains);
        }
    }

    private static int PanelOf(ComicPanel place, IReadOnlyList<ComicPanel> panels)
    {
        var shared = Enumerable.Range(0, panels.Count).MaxBy(at => panels[at].SharedWith(place));
        if (panels[shared].SharedWith(place) > 0) return shared;
        double x = place.Left + place.Width / 2, y = place.Top + place.Height / 2;
        return Enumerable.Range(0, panels.Count).MinBy(at => Math.Max(0, Math.Max(panels[at].Left - x, x - panels[at].Right)) + Math.Max(0, Math.Max(panels[at].Top - y, y - panels[at].Bottom)));
    }
}
