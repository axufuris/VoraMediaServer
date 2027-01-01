using SixLabors.ImageSharp;

namespace Vora.Infrastructure.Comics;

internal static class LetterSpots
{
    private const float Present = 0.35f;
    private const double LeastSure = 0.45;
    private const double Grow = 1.4;
    private const int SmallestSide = 3;

    public static List<Rectangle> In(ReadOnlySpan<float> chances, int width, int height)
    {
        var spots = new List<Rectangle>();
        var seen = new bool[width * height];
        var waiting = new Stack<int>();
        for (var start = 0; start < seen.Length; start++)
        {
            if (seen[start] || chances[start] <= Present) continue;
            int left = width, top = height, right = 0, bottom = 0, count = 0;
            var sum = 0d;
            seen[start] = true;
            waiting.Push(start);
            while (waiting.TryPop(out var at))
            {
                int x = at % width, y = at / width;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                sum += chances[at];
                count++;
                for (var ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
                {
                    for (var nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
                    {
                        var next = ny * width + nx;
                        if (seen[next] || chances[next] <= Present) continue;
                        seen[next] = true;
                        waiting.Push(next);
                    }
                }
            }

            int w = right - left + 1, h = bottom - top + 1;
            if (w < SmallestSide || h < SmallestSide || sum / count < LeastSure) continue;
            var more = (int)Math.Round(w * h * Grow / (2d * (w + h)));
            var spot = Rectangle.Intersect(new Rectangle(left - more, top - more, w + 2 * more, h + 2 * more), new Rectangle(0, 0, width, height));
            spots.Add(spot);
        }
        return spots;
    }
}
