namespace Vora.Application.Comics;

public static class ComicPageWidths
{
    public static IReadOnlyList<int> Steps { get; } = [240, 480, 800, 1200, 1600, 2400, 3200];

    public static int StepFor(int width)
    {
        foreach (var step in Steps)
        {
            if (step >= width) return step;
        }
        return Steps[^1];
    }
}
