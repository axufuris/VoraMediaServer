using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Panels;

public static class ComicPanelOrder
{
    private const double OverlapAllowed = 0.2;
    private const double FoldFrom = 0.42;
    private const double FoldTo = 0.58;

    public static IReadOnlyList<ComicPanel> Sort(IReadOnlyList<ComicPanel> panels, bool rightToLeft, bool isDoublePage)
    {
        if (isDoublePage && AtTheFold(panels) is var (left, right))
        {
            return rightToLeft ? [.. InOrder(right, true), .. InOrder(left, true)] : [.. InOrder(left, false), .. InOrder(right, false)];
        }
        return InOrder(panels, rightToLeft);
    }

    private static (List<ComicPanel> Left, List<ComicPanel> Right)? AtTheFold(IReadOnlyList<ComicPanel> panels)
    {
        var left = panels.Where(panel => panel.Right <= FoldTo).ToList();
        var right = panels.Where(panel => panel.Left >= FoldFrom).ToList();
        return left.Count > 0 && right.Count > 0 && left.Count + right.Count == panels.Count ? (left, right) : null;
    }

    private static List<ComicPanel> InOrder(IReadOnlyList<ComicPanel> panels, bool rightToLeft)
    {
        if (panels.Count <= 1) return [.. panels];

        var rows = Cut(panels, panel => panel.Top, panel => panel.Bottom);
        if (rows.Count > 1) return [.. rows.SelectMany(row => InOrder(row, rightToLeft))];

        var columns = Cut(panels, panel => panel.Left, panel => panel.Right);
        if (rightToLeft) columns.Reverse();
        if (columns.Count > 1) return [.. columns.SelectMany(column => InOrder(column, rightToLeft))];

        return [.. panels.OrderBy(panel => panel.Top + (rightToLeft ? 1 - panel.Right : panel.Left)).ThenBy(panel => panel.Top)];
    }

    private static List<List<ComicPanel>> Cut(IReadOnlyList<ComicPanel> panels, Func<ComicPanel, double> start, Func<ComicPanel, double> end)
    {
        var parts = new List<List<ComicPanel>>();
        var reached = double.MinValue;
        var shortest = double.MaxValue;
        foreach (var panel in panels.OrderBy(start).ThenBy(end))
        {
            var length = end(panel) - start(panel);
            if (parts.Count == 0 || start(panel) >= reached - OverlapAllowed * Math.Min(length, shortest))
            {
                parts.Add([]);
                shortest = double.MaxValue;
            }
            parts[^1].Add(panel);
            reached = Math.Max(reached, end(panel));
            shortest = Math.Min(shortest, length);
        }
        return parts;
    }
}
