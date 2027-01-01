using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics.Panels;

namespace Vora.Application.Comics.Text;

internal sealed class BalloonShape(PagePixels page)
{
    private const int Like = 48;
    private const double ClearShare = 0.55;

    public Rgb24 PaperIn(Rectangle place) => page.MostCommonIn(place);

    public bool IsClearBetween(Rectangle one, Rectangle other)
    {
        var paper = PaperIn(one);
        if (!PagePixels.IsLike(paper, PaperIn(other), Like)) return false;
        int left = Math.Max(one.Left, other.Left), right = Math.Min(one.Right, other.Right);
        int top = Math.Max(one.Top, other.Top), bottom = Math.Min(one.Bottom, other.Bottom);
        if (right <= left && bottom <= top) return false;
        if (right > left && bottom > top) return true;
        return right > left
            ? Enumerable.Range(bottom, top - bottom + 1).All(y => Share(new Rectangle(left, y, right - left, 1), paper) >= ClearShare)
            : Enumerable.Range(right, left - right + 1).All(x => Share(new Rectangle(x, top, 1, bottom - top), paper) >= ClearShare);
    }

    public (Rectangle Bounds, double Fullness) Around(Rectangle text)
    {
        var paper = PaperIn(text);
        var around = Rectangle.Intersect(Rectangle.Inflate(text, text.Width, text.Height), page.Bounds);
        var seen = new bool[around.Width * around.Height];
        var waiting = new Stack<(int X, int Y)>();
        for (var x = text.Left; x < text.Right; x++)
        {
            for (var y = text.Top; y < text.Bottom; y++) Take(x, y);
        }
        while (waiting.TryPop(out var at))
        {
            Take(at.X - 1, at.Y);
            Take(at.X + 1, at.Y);
            Take(at.X, at.Y - 1);
            Take(at.X, at.Y + 1);
        }

        var rows = new List<(int Y, int Left, int Right)>();
        for (var y = 0; y < around.Height; y++)
        {
            var row = seen.AsSpan(y * around.Width, around.Width);
            var first = row.IndexOf(true);
            if (first >= 0) rows.Add((y, first, row.LastIndexOf(true)));
        }
        if (rows.Count == 0) return (text, 0);
        var bounds = Rectangle.FromLTRB(rows.Min(r => r.Left), rows[0].Y, rows.Max(r => r.Right) + 1, rows[^1].Y + 1);
        var fullness = rows.Sum(r => r.Right - r.Left + 1d) / (bounds.Width * (double)bounds.Height);
        bounds.Offset(around.Left, around.Top);
        return (bounds, fullness);

        void Take(int x, int y)
        {
            if (!around.Contains(x, y)) return;
            var at = (y - around.Top) * around.Width + x - around.Left;
            if (seen[at] || !PagePixels.IsLike(page[x, y], paper, Like)) return;
            seen[at] = true;
            waiting.Push((x, y));
        }
    }

    private double Share(Rectangle place, Rgb24 paper)
    {
        var like = 0;
        for (var y = place.Top; y < place.Bottom; y++)
        {
            for (var x = place.Left; x < place.Right; x++)
            {
                if (PagePixels.IsLike(page[x, y], paper, Like)) like++;
            }
        }
        return (double)like / (place.Width * place.Height);
    }
}
