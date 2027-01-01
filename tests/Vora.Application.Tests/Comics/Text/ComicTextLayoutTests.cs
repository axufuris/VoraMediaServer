using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics.Text;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Tests.Comics.Text;

public class ComicTextLayoutTests
{
    private const int Width = 1000;
    private const int Height = 1000;
    private static readonly Rgb24 Art = new(60, 110, 160);
    private static readonly Rgb24 White = new(255, 255, 255);
    private static readonly Rgb24 Yellow = new(250, 225, 120);

    private static byte[] Page(params (Rectangle Box, bool IsRound, Rgb24 Paper)[] balloons)
    {
        using var image = new Image<Rgb24>(Width, Height, Art);
        foreach (var (box, isRound, paper) in balloons)
        {
            for (var y = box.Top; y < box.Bottom; y++)
            {
                for (var x = box.Left; x < box.Right; x++)
                {
                    double across = (x + 0.5 - box.Left) / box.Width * 2 - 1, down = (y + 0.5 - box.Top) / box.Height * 2 - 1;
                    var edge = isRound ? across * across + down * down : 0;
                    if (edge > 1) continue;
                    var isOutline = isRound ? edge > 0.92 : x < box.Left + 3 || x >= box.Right - 3 || y < box.Top + 3 || y >= box.Bottom - 3;
                    image[x, y] = isOutline ? new Rgb24(0, 0, 0) : paper;
                }
            }
        }
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    private static ComicTextLine Line(string text, int left, int top, int width, int height = 20, double sureness = 0.98) =>
        new(new ComicPanel((double)left / Width, (double)top / Height, (double)width / Width, (double)height / Height), text, sureness);

    [Fact]
    public void Lines_in_one_balloon_become_one_text()
    {
        var page = Page((new Rectangle(100, 100, 300, 200), true, White));

        var found = ComicTextLayout.Group(page, [Line("TO THE HAR-", 180, 185, 140), Line("WE SAIL", 200, 155, 100), Line("BOR!", 220, 215, 60)]);

        found.Should().ContainSingle();
        found[0].Text.Should().Be("WE SAIL TO THE HARBOR!");
        found[0].Kind.Should().Be(ComicTextKind.Speech);
    }

    [Theory]
    [InlineData("WAIT，STOP！", "WAIT, STOP!")]
    [InlineData("WAIT， STOP", "WAIT, STOP")]
    [InlineData("もう待てない！", "もう待てない！")]
    public void Wide_marks_stay_only_in_east_asian_text(string found, string shown)
    {
        var page = Page((new Rectangle(100, 100, 300, 200), true, White));

        ComicTextLayout.Group(page, [Line(found, 180, 185, 140)]).Should().ContainSingle().Which.Text.Should().Be(shown);
    }

    [Fact]
    public void Two_balloons_close_together_stay_apart()
    {
        var page = Page((new Rectangle(100, 100, 200, 120), true, White), (new Rectangle(304, 100, 200, 120), true, White));

        var found = ComicTextLayout.Group(page, [Line("WHO IS THERE?", 120, 150, 172), Line("ONLY ME.", 312, 150, 180)]);

        found.Select(region => region.Text).Should().BeEquivalentTo("WHO IS THERE?", "ONLY ME.");
    }

    [Fact]
    public void A_coloured_box_is_a_caption()
    {
        var page = Page((new Rectangle(100, 100, 300, 80), false, Yellow));

        ComicTextLayout.Group(page, [Line("LATER THAT NIGHT", 120, 130, 250)]).Should().ContainSingle().Which.Kind.Should().Be(ComicTextKind.Caption);
    }

    [Fact]
    public void Scraps_and_guesses_are_left_out()
    {
        var page = Page((new Rectangle(100, 100, 300, 200), true, White));

        ComicTextLayout.Group(page, [Line("p", 600, 600, 20), Line("SOMETHING", 180, 185, 140, sureness: 0.4), Line("?!", 600, 800, 40)]).Should().BeEmpty();
    }

    [Fact]
    public void Without_panels_texts_follow_the_page()
    {
        ComicTextRegion At(double left, double top, string text) => new(ComicTextKind.Speech, new ComicPanel(left, top, 0.2, 0.1), text, null);
        IReadOnlyList<ComicTextRegion> texts = [At(0.1, 0.6, "c"), At(0.7, 0.1, "b"), At(0.1, 0.1, "a")];

        ComicTextLayout.InOrder(texts, [], rightToLeft: false, isDoublePage: false).Select(text => text.Text).Should().Equal("a", "b", "c");
        ComicTextLayout.InOrder(texts, [], rightToLeft: true, isDoublePage: false).Select(text => text.Text).Should().Equal("b", "a", "c");
    }
}
