using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics.Panels;
using Vora.Domain.Entities.Comics;
using Xunit;

namespace Vora.Application.Tests.Comics;

public class GutterPanelFinderTests
{
    private const int Width = 660;
    private const int Height = 1000;
    private static readonly Rgb24 White = new(255, 255, 255);
    private static readonly Rgb24 Black = new(0, 0, 0);
    private static readonly Rgb24 OldPaper = new(214, 196, 160);
    private static readonly Rectangle[] ThreeRows =
    [
        new(30, 30, 290, 290), new(340, 30, 290, 290),
        new(30, 340, 600, 300),
        new(30, 660, 180, 310), new(230, 660, 400, 310)
    ];

    [Fact]
    public void Finds_each_panel_on_a_white_page() => AssertFinds(ThreeRows, Page(White, ThreeRows));

    [Fact]
    public void Finds_each_panel_on_a_black_page() => AssertFinds(ThreeRows, Page(Black, ThreeRows));

    [Fact]
    public void Finds_each_panel_on_uneven_old_paper() =>
        AssertFinds(ThreeRows, Page(OldPaper, ThreeRows, (x, y, colour) => Shade(colour, 1 - 0.18 * y / Height + (x * 7 + y * 13) % 5 * 0.01)));

    [Fact]
    public void Finds_panels_with_white_gutters_inside_a_black_frame()
    {
        Rectangle[] panels = [new(30, 30, 600, 300), new(30, 340, 295, 630), new(335, 340, 295, 630)];
        var inside = new Rectangle(30, 30, 600, 940);

        AssertFinds(panels, Page(Black, panels, (x, y, colour) => colour == Black && inside.Contains(x, y) ? White : colour));
    }

    [Fact]
    public void Keeps_panels_apart_when_a_sound_effect_crosses_the_gutter()
    {
        var effect = new Rectangle(300, 150, 60, 30);

        AssertFinds(ThreeRows, Page(White, ThreeRows, (x, y, colour) => effect.Contains(x, y) ? new Rgb24(220, 20, 20) : colour));
    }

    [Fact]
    public void Finds_panels_that_run_off_the_page()
    {
        Rectangle[] panels = [new(0, 0, Width, 480), new(0, 500, 320, 500), new(340, 500, 320, 500)];

        AssertFinds(panels, Page(White, panels));
    }

    [Fact]
    public void Finds_nothing_on_a_page_with_one_picture() => Assert.Empty(Find(Page(White, [new Rectangle(30, 30, 600, 940)])));

    [Fact]
    public void Finds_nothing_on_a_page_without_gutters() => Assert.Empty(Find(Page(White, [new Rectangle(0, 0, Width, Height)])));

    [Fact]
    public void Finds_nothing_on_an_empty_page() => Assert.Empty(Find(Page(White, [])));

    [Fact]
    public void Finds_nothing_on_a_tiny_picture()
    {
        using var image = new Image<Rgb24>(3, 2);

        Assert.Empty(Find(image));
    }

    private static void AssertFinds(Rectangle[] expected, Image<Rgb24> page)
    {
        var found = ComicPanelOrder.Sort(Find(page), rightToLeft: false, isDoublePage: false);

        Assert.Equal(expected.Length, found.Count);
        foreach (var (wanted, panel) in expected.Zip(found))
        {
            Assert.Equal((double)wanted.Left / Width, panel.Left, 0.012);
            Assert.Equal((double)wanted.Top / Height, panel.Top, 0.012);
            Assert.Equal((double)wanted.Right / Width, panel.Right, 0.012);
            Assert.Equal((double)wanted.Bottom / Height, panel.Bottom, 0.012);
        }
    }

    private static IReadOnlyList<ComicPanel> Find(Image<Rgb24> page)
    {
        using var content = new MemoryStream();
        using (page) page.SaveAsPng(content);
        content.Position = 0;
        return new GutterPanelFinder().Find(content);
    }

    private static Image<Rgb24> Page(Rgb24 paper, Rectangle[] panels, Func<int, int, Rgb24, Rgb24>? change = null)
    {
        var page = new Image<Rgb24>(Width, Height);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var at = Array.FindIndex(panels, panel => panel.Contains(x, y));
                var colour = at < 0 ? paper : new Rgb24((byte)(60 + x / 20 * 40 % 120), (byte)(50 + y / 20 * 30 % 110), (byte)(70 + at * 20));
                page[x, y] = change?.Invoke(x, y, colour) ?? colour;
            }
        }
        return page;
    }

    private static Rgb24 Shade(Rgb24 colour, double by) =>
        new((byte)Math.Clamp(colour.R * by, 0, 255), (byte)Math.Clamp(colour.G * by, 0, 255), (byte)Math.Clamp(colour.B * by, 0, 255));
}
