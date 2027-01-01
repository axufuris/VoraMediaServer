using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Vora.Application.Comics.Panels;

internal sealed class PagePixels
{
    private const int ShadeBits = 4;
    private const int MarginPercent = 2;
    private const int DarkestPaper = 110;
    private readonly Rgb24[] _pixels;

    public PagePixels(Image<Rgb24> image)
    {
        Width = image.Width;
        Height = image.Height;
        _pixels = new Rgb24[Width * Height];
        image.CopyPixelDataTo(_pixels);
    }

    public int Width { get; }
    public int Height { get; }
    public Rectangle Bounds => new(0, 0, Width, Height);
    public Rgb24 this[int x, int y] => _pixels[y * Width + x];

    public static bool IsLike(Rgb24 a, Rgb24 b, int within) =>
        Math.Abs(a.R - b.R) <= within && Math.Abs(a.G - b.G) <= within && Math.Abs(a.B - b.B) <= within;

    public static bool IsPaper(Rgb24 colour) => Math.Min(colour.R, Math.Min(colour.G, colour.B)) >= DarkestPaper;

    public Rgb24 EdgeColour() => MostCommon(EdgePixels(0));

    public Rgb24 MarginColour() => MostCommon(EdgePixels(Math.Min(Width, Height) * MarginPercent / 100));

    public Rgb24 MostCommonIn(Rectangle place) =>
        MostCommon(Enumerable.Range(place.Top, place.Height).SelectMany(y => Enumerable.Range(y * Width + place.Left, place.Width)));

    private Rgb24 MostCommon(IEnumerable<int> places)
    {
        var shades = new Dictionary<int, (int Count, long R, long G, long B)>();
        foreach (var at in places)
        {
            var pixel = _pixels[at];
            var shade = (pixel.R >> ShadeBits << 8) | (pixel.G >> ShadeBits << 4) | (pixel.B >> ShadeBits);
            var sum = shades.GetValueOrDefault(shade);
            shades[shade] = (sum.Count + 1, sum.R + pixel.R, sum.G + pixel.G, sum.B + pixel.B);
        }
        var (count, r, g, b) = shades.Values.MaxBy(shade => shade.Count);
        return new Rgb24((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }

    public bool[] GutterFromTheEdges(Rgb24 colour, int within)
    {
        var gutter = new bool[_pixels.Length];
        Spread(gutter, EdgePixels(0).Concat(EdgePixels(Math.Min(Width, Height) * MarginPercent / 100)), colour, within);
        return gutter;
    }

    public void Continue(bool[] gutter, Rgb24 colour, int within, int reach)
    {
        var sums = new PixelSums(gutter, Width, Height);
        var beside = Enumerable.Range(0, gutter.Length).Where(at =>
        {
            int x = at % Width, y = at / Width;
            return !gutter[at] && sums.In(Math.Max(0, x - reach), Math.Max(0, y - reach), Math.Min(Width, x + reach + 1), Math.Min(Height, y + reach + 1)) > 0;
        }).ToList();
        Spread(gutter, beside, colour, within);
    }

    private void Spread(bool[] gutter, IEnumerable<int> from, Rgb24 colour, int within)
    {
        var waiting = new Stack<int>();
        foreach (var at in from) Take(at);
        while (waiting.TryPop(out var at))
        {
            var x = at % Width;
            if (x > 0) Take(at - 1);
            if (x < Width - 1) Take(at + 1);
            if (at >= Width) Take(at - Width);
            if (at < _pixels.Length - Width) Take(at + Width);
        }

        void Take(int at)
        {
            if (gutter[at] || !IsLike(_pixels[at], colour, within)) return;
            gutter[at] = true;
            waiting.Push(at);
        }
    }

    private IEnumerable<int> EdgePixels(int inside)
    {
        for (var x = inside; x < Width - inside; x++)
        {
            yield return inside * Width + x;
            yield return (Height - 1 - inside) * Width + x;
        }
        for (var y = inside; y < Height - inside; y++)
        {
            yield return y * Width + inside;
            yield return y * Width + Width - 1 - inside;
        }
    }
}
