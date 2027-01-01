using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Panels;

public sealed class GutterPanelFinder : IComicPanelFinder
{
    private const int LongestSide = 1000;
    private static readonly int[] LikeGutter = [38, 62, 88];
    private static readonly Rgb24 White = new(250, 250, 250);
    private static readonly Rgb24 Black = new(5, 5, 5);
    private const int SameColour = 20;
    private const int Bridge = 2;
    private const int MostPanels = 24;
    private const int ThinnestGutter = 3;
    private const double GutterInLine = 0.8;
    private const double SmallestArea = 0.012;
    private const double SmallestSide = 0.05;
    private const double SamePanel = 0.5;
    private const double AttachWithin = 0.015;
    private const double PageCovered = 0.3;
    private const double EnoughOfThePicture = 0.9;
    private const double MostOverlap = 0.1;
    private const double EdgesInGutter = 0.66;
    private const int EdgeReach = 7;

    public IReadOnlyList<ComicPanel> Find(Stream picture)
    {
        using var image = Image.Load<Rgb24>(new DecoderOptions { MaxFrames = 1, TargetSize = new Size(LongestSide, LongestSide), SkipMetadata = true }, picture);
        var page = new PagePixels(image);
        foreach (var within in LikeGutter)
        {
            var found = Gutters(page).Where(gutter => within == LikeGutter[0] || PagePixels.IsPaper(gutter)).Select(gutter => PanelsBetween(page, page.GutterFromTheEdges(gutter, within))).MaxBy(panels => panels.Count);
            if (found is { Count: > 0 }) return found;
        }
        return PanelsInAFrame(page);
    }

    private static List<ComicPanel> PanelsInAFrame(PagePixels page)
    {
        var frame = page.EdgeColour();
        var inside = PagePixels.IsPaper(frame) ? Black : White;
        var gutter = page.GutterFromTheEdges(frame, LikeGutter[0]);
        page.Continue(gutter, inside, LikeGutter[0], EdgeReach);
        return PanelsBetween(page, gutter);
    }

    private static IEnumerable<Rgb24> Gutters(PagePixels page)
    {
        var edge = page.EdgeColour();
        yield return edge;
        var margin = page.MarginColour();
        if (!PagePixels.IsLike(edge, margin, SameColour)) yield return margin;
        if (!PagePixels.IsLike(edge, White, SameColour)) yield return White;
        if (!PagePixels.IsLike(edge, Black, SameColour)) yield return Black;
    }

    private static List<ComicPanel> PanelsBetween(PagePixels page, bool[] gutter)
    {
        var inGutter = new PixelSums(gutter, page.Width, page.Height);
        var blocks = Blocks(inGutter);

        var panels = new List<Block>();
        var small = new List<Block>();
        foreach (var part in blocks.SelectMany(block => Split(block, inGutter)))
        {
            (IsPanelSized(part, page) ? panels : small).Add(part);
        }
        JoinOverlapping(panels);
        Attach(small, panels, page);
        JoinOverlapping(panels);

        return IsTrustworthy(panels, inGutter, page) ? panels.Select(block => block.AsPanel(page.Width, page.Height)).ToList() : [];
    }

    private static bool IsPanelSized(Block block, PagePixels page) =>
        block.Area >= SmallestArea * page.Width * page.Height && block.Width >= SmallestSide * page.Width && block.Height >= SmallestSide * page.Height;

    private static bool IsTrustworthy(List<Block> panels, PixelSums inGutter, PagePixels page)
    {
        if (panels.Count is < 2 or > MostPanels) return false;
        if (panels.Sum(panel => (double)panel.Area) < PageCovered * page.Width * page.Height) return false;
        if (Overlap(panels) > MostOverlap * panels.Sum(panel => (double)panel.Area)) return false;
        if (panels.Average(panel => ShareOfEdgesInGutter(panel, inGutter)) < EdgesInGutter) return false;
        var picture = (double)page.Width * page.Height - inGutter.In(0, 0, page.Width, page.Height);
        var inPanels = panels.Sum(panel => (double)panel.Area - inGutter.In(panel.Left, panel.Top, panel.Right, panel.Bottom));
        return inPanels >= EnoughOfThePicture * picture;
    }

    private static long Overlap(List<Block> panels)
    {
        long shared = 0;
        for (var i = 0; i < panels.Count; i++)
        {
            for (var j = i + 1; j < panels.Count; j++) shared += panels[i].SharedWith(panels[j]);
        }
        return shared;
    }

    private static double ShareOfEdgesInGutter(Block panel, PixelSums inGutter)
    {
        int width = inGutter.Width, height = inGutter.Height;
        var open = 0;
        for (var x = panel.Left; x < panel.Right; x++)
        {
            if (panel.Top <= EdgeReach || inGutter.In(x, panel.Top - EdgeReach, x + 1, panel.Top + EdgeReach) > 0) open++;
            if (panel.Bottom >= height - EdgeReach || inGutter.In(x, panel.Bottom - EdgeReach, x + 1, panel.Bottom + EdgeReach) > 0) open++;
        }
        for (var y = panel.Top; y < panel.Bottom; y++)
        {
            if (panel.Left <= EdgeReach || inGutter.In(panel.Left - EdgeReach, y, panel.Left + EdgeReach, y + 1) > 0) open++;
            if (panel.Right >= width - EdgeReach || inGutter.In(panel.Right - EdgeReach, y, panel.Right + EdgeReach, y + 1) > 0) open++;
        }
        return open / (2.0 * (panel.Width + panel.Height));
    }

    private static List<Block> Blocks(PixelSums inGutter)
    {
        int width = inGutter.Width, height = inGutter.Height;
        var solid = new bool[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                solid[y * width + x] = inGutter.In(Math.Max(0, x - Bridge), Math.Max(0, y - Bridge), Math.Min(width, x + Bridge + 1), Math.Min(height, y + Bridge + 1)) == 0;
            }
        }

        var found = new List<Block>();
        var waiting = new Stack<int>();
        for (var first = 0; first < solid.Length; first++)
        {
            if (!solid[first]) continue;
            int left = width, top = height, right = 0, bottom = 0;
            Take(first);
            while (waiting.TryPop(out var at))
            {
                int x = at % width, y = at / width;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                if (x > 0) Take(at - 1);
                if (x < width - 1) Take(at + 1);
                if (y > 0) Take(at - width);
                if (y < height - 1) Take(at + width);
            }
            found.Add(new Block(Math.Max(0, left - Bridge), Math.Max(0, top - Bridge), Math.Min(width, right + Bridge + 1), Math.Min(height, bottom + Bridge + 1)));
        }
        return found;

        void Take(int at)
        {
            if (!solid[at]) return;
            solid[at] = false;
            waiting.Push(at);
        }
    }

    private static IEnumerable<Block> Split(Block block, PixelSums inGutter)
    {
        if (CutAcross(block, inGutter) is { } rows) return Split(rows.First, inGutter).Concat(Split(rows.Second, inGutter));
        if (CutDown(block, inGutter) is { } columns) return Split(columns.First, inGutter).Concat(Split(columns.Second, inGutter));
        return [block];
    }

    private static (Block First, Block Second)? CutAcross(Block block, PixelSums inGutter) =>
        WidestGap(block.Height, (int)(SmallestSide * inGutter.Height), at => inGutter.In(block.Left, block.Top + at, block.Right, block.Top + at + 1) >= GutterInLine * block.Width) is var (from, to)
            ? (block with { Bottom = block.Top + from }, block with { Top = block.Top + to })
            : null;

    private static (Block First, Block Second)? CutDown(Block block, PixelSums inGutter) =>
        WidestGap(block.Width, (int)(SmallestSide * inGutter.Width), at => inGutter.In(block.Left + at, block.Top, block.Left + at + 1, block.Bottom) >= GutterInLine * block.Height) is var (from, to)
            ? (block with { Right = block.Left + from }, block with { Left = block.Left + to })
            : null;

    private static (int From, int To)? WidestGap(int length, int margin, Func<int, bool> isGutter)
    {
        (int From, int To)? widest = null;
        var start = -1;
        for (var at = margin; at <= length - margin; at++)
        {
            var open = at < length - margin && isGutter(at);
            if (open && start < 0) start = at;
            if (open || start < 0) continue;
            if (at - start >= ThinnestGutter && at - start > (widest is var (from, to) ? to - from : 0)) widest = (start, at);
            start = -1;
        }
        return widest;
    }

    private static void JoinOverlapping(List<Block> panels)
    {
        for (var i = 0; i < panels.Count; i++)
        {
            for (var j = i + 1; j < panels.Count; j++)
            {
                if (panels[i].SharedWith(panels[j]) <= SamePanel * Math.Min(panels[i].Area, panels[j].Area)) continue;
                panels[i] = panels[i].With(panels[j]);
                panels.RemoveAt(j);
                i = -1;
                break;
            }
        }
    }

    private static void Attach(List<Block> small, List<Block> panels, PagePixels page)
    {
        var near = AttachWithin * page.Height;
        foreach (var block in small)
        {
            var closest = -1;
            for (var i = 0; i < panels.Count; i++)
            {
                if (panels[i].GapTo(block) <= near && (closest < 0 || panels[i].GapTo(block) < panels[closest].GapTo(block))) closest = i;
            }
            if (closest >= 0) panels[closest] = panels[closest].With(block);
        }
    }

    private readonly record struct Block(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public long Area => (long)Width * Height;

        public long SharedWith(Block other) =>
            (long)Math.Max(0, Math.Min(Right, other.Right) - Math.Max(Left, other.Left)) * Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top));

        public int GapTo(Block other) =>
            Math.Max(Math.Max(0, Math.Max(other.Left - Right, Left - other.Right)), Math.Max(other.Top - Bottom, Top - other.Bottom));

        public Block With(Block other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

        public ComicPanel AsPanel(int width, int height) => new((double)Left / width, (double)Top / height, (double)Width / width, (double)Height / height);
    }
}
