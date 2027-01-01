using Vora.Application.Comics;
using Xunit;

namespace Vora.Application.Tests.Comics;

public class ComicCreditsPageTests
{
    [Theory]
    [InlineData("p01.jpg", "p02.jpg", "p03.jpg", "p04.jpg", "ZZZZZ.jpg")]
    [InlineData("01.jpg", "02.jpg", "03.jpg", "04.jpg", "scan_tag2008.jpg")]
    [InlineData("Harbor 7/Harbor 7-01.jpg", "Harbor 7/Harbor 7-02.jpg", "Harbor 7/Harbor 7-03.jpg", "Harbor 7/Harbor 7-04.jpg", "Harbor 7/zzz.jpg")]
    public void A_last_page_with_a_name_of_its_own_is_credits(params string[] names) => Assert.Equal(names.Length - 1, IndexIn(names));

    [Theory]
    [InlineData("p01.jpg", "p02.jpg", "p03.jpg", "p04.jpg", "p05.jpg")]
    [InlineData("08.jpg", "09.jpg", "10.jpg", "11.jpg", "12.jpg")]
    [InlineData("Harbor - 01fc.jpg", "Harbor - 02ifc.jpg", "Harbor - 03.jpg", "Harbor - 33ibc.jpg", "Harbor - 34bc.jpg")]
    [InlineData("p01.jpg", "p02.jpg", "p03.jpg", "p04.jpg", "back cover.jpg")]
    [InlineData("apple.jpg", "boat.jpg", "cat.jpg", "dog.jpg", "egg.jpg")]
    [InlineData("1", "2", "zzz")]
    public void Any_other_last_page_belongs_to_the_comic(params string[] names) => Assert.Null(IndexIn(names));

    private static int? IndexIn(string[] names) => ComicCreditsPage.IndexIn(names.Select((name, index) => new ComicPage(index, name, 800, 1200, false)).ToList());
}
