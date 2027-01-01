using Vora.Application.Comics.Panels;
using Vora.Domain.Entities.Comics;
using Xunit;

namespace Vora.Application.Tests.Comics;

public class ComicPanelOrderTests
{
    private static readonly ComicPanel TopLeft = new(0.05, 0.05, 0.4, 0.4);
    private static readonly ComicPanel TopRight = new(0.55, 0.05, 0.4, 0.4);
    private static readonly ComicPanel BottomLeft = new(0.05, 0.55, 0.4, 0.4);
    private static readonly ComicPanel BottomRight = new(0.55, 0.55, 0.4, 0.4);

    [Fact]
    public void Reads_rows_from_left_to_right() =>
        Assert.Equal([TopLeft, TopRight, BottomLeft, BottomRight], Sort([BottomRight, TopRight, BottomLeft, TopLeft]));

    [Fact]
    public void Reads_manga_from_right_to_left() =>
        Assert.Equal([TopRight, TopLeft, BottomRight, BottomLeft], Sort([BottomRight, TopRight, BottomLeft, TopLeft], rightToLeft: true));

    [Fact]
    public void Reads_a_tall_panel_before_the_ones_stacked_beside_it()
    {
        var tall = new ComicPanel(0.05, 0.05, 0.4, 0.9);

        Assert.Equal([tall, TopRight, BottomRight], Sort([BottomRight, TopRight, tall]));
        Assert.Equal([TopRight, BottomRight, tall], Sort([BottomRight, tall, TopRight], rightToLeft: true));
    }

    [Fact]
    public void Reads_rows_that_overlap_a_little_as_rows()
    {
        var slanted = TopRight with { Height = 0.53 };

        Assert.Equal([TopLeft, slanted, BottomLeft, BottomRight], Sort([BottomRight, BottomLeft, slanted, TopLeft]));
    }

    [Fact]
    public void Reads_one_half_of_a_double_page_before_the_other()
    {
        Assert.Equal([TopLeft, BottomLeft, TopRight, BottomRight], Sort([BottomRight, TopRight, BottomLeft, TopLeft], isDoublePage: true));
        Assert.Equal([TopRight, BottomRight, TopLeft, BottomLeft], Sort([BottomRight, TopRight, BottomLeft, TopLeft], rightToLeft: true, isDoublePage: true));
    }

    [Fact]
    public void Reads_a_double_page_in_rows_when_a_panel_crosses_the_fold()
    {
        var across = new ComicPanel(0.05, 0.05, 0.9, 0.4);

        Assert.Equal([across, BottomLeft, BottomRight], Sort([BottomRight, BottomLeft, across], isDoublePage: true));
    }

    [Fact]
    public void Keeps_every_panel_when_they_are_tangled()
    {
        ComicPanel[] tangled = [new(0, 0, 0.6, 0.3), new(0.7, 0, 0.3, 0.6), new(0.4, 0.7, 0.6, 0.3), new(0, 0.4, 0.3, 0.6)];

        Assert.Equal(tangled.ToHashSet(), Sort(tangled).ToHashSet());
    }

    private static IReadOnlyList<ComicPanel> Sort(ComicPanel[] panels, bool rightToLeft = false, bool isDoublePage = false) =>
        ComicPanelOrder.Sort(panels, rightToLeft, isDoublePage);
}
