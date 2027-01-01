namespace Vora.Application.Comics;

public static class ComicPageWidths
{
    public const int SmallWidth = 240;
    public const int MediumHeight = 1080;
    public const int LargeWidth = 1600;
    public const int SmallestSide = 512;

    public static IReadOnlyList<int> Steps { get; } = [240, 480, 800, 1200, 1600, 2400, 3200];

    public static int StepFor(int width)
    {
        foreach (var step in Steps)
        {
            if (step >= width) return step;
        }
        return Steps[^1];
    }

    public static int StepWithin(ComicPage page, int width, int largestSide, bool fitsHeight = true)
    {
        var wanted = StepFor(width);
        if (largestSide == int.MaxValue) return wanted;
        return Steps.LastOrDefault(
            step => step <= wanted && step <= largestSide && (!fitsHeight || page.Width <= 0 || (double)page.Height * step / page.Width <= largestSide),
            Steps[0]);
    }
}
