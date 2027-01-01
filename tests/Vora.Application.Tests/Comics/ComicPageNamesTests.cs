using Vora.Application.Comics;
using Vora.Application.Comics.Names;
using Vora.Application.Comics.Scanning;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public class ComicPageNamesTests
{
    private const string First = "Harbor Watch/Volume 01 (1963)/Harbor Watch (1963) Volume 01 Issue 003.cbz";
    private const string Second = "Harbor Watch/Volume 02 (1999)/Harbor Watch (1999) Volume 02 Issue 001.cbz";

    private static List<string> Pages(string pattern, int count = 20) => Enumerable.Range(0, count).Select(page => string.Format(pattern, page.ToString("D2"))).ToList();

    private static ComicIdentity Resolve(string path, string pattern, params string[] others) =>
        ComicIdentities.Resolve(path, null, ComicPageNames.Read(Pages(pattern)), new ComicVolumesOnDisk([path, .. others]));

    [Theory]
    [InlineData("Harbor Watch Annual #03 - 1966/Harbor Watch Annual 03 - 1966 - {0}.jpg")]
    [InlineData("HW_annual_0030{0}.jpg")]
    [InlineData("Harbor Watch - Annual - 1966/{0}.jpg")]
    public void Pages_of_an_annual_make_the_file_an_annual(string pattern)
    {
        var comic = Resolve("Harbor Watch/Volume 01 (1963)/Harbor Watch (1963) Volume 01 Issue 003 - 700.5.cbz", pattern);

        comic.Kind.Should().Be(ComicIssueKind.Annual);
        comic.Title.Should().Be("Harbor Watch Annual #3");
        comic.RunNumber.Should().Be(1);
    }

    [Fact]
    public void One_page_about_an_annual_is_an_advertisement()
    {
        List<string> pages = [.. Pages("Harbor Watch 003-{0}.jpg"), "zz Harbor Watch Annual advert.jpg"];

        ComicIdentities.Resolve(First, null, ComicPageNames.Read(pages), ComicVolumesOnDisk.None).Kind.Should().Be(ComicIssueKind.Issue);
    }

    [Theory]
    [InlineData("Harbor Watch v2 003/Harbor_Watch_v2_03_{0}.jpg")]
    [InlineData("The Harbor Watch (1999) vol2 003-{0}.jpg")]
    [InlineData("Harbor Watch v2 003/harborwatch#003-{0}.jpg")]
    public void Pages_of_another_volume_the_library_has_move_the_file_there(string pattern)
    {
        var comic = Resolve(First, pattern, Second);

        (comic.RunNumber, comic.RunYear, comic.Number).Should().Be((2, 1999, "3"));
    }

    [Theory]
    [InlineData("Harbor Watch v3 003-{0}.jpg")]
    [InlineData("Harbor Watch (1963-1998) - Storms and Mortals v2-{0}.jpg")]
    [InlineData("Another Comic v2 003-{0}.jpg")]
    [InlineData("Harbor Watch 003-{0}.jpg")]
    [InlineData("P000{0}.jpg")]
    public void A_volume_the_library_lacks_or_of_something_else_changes_nothing(string pattern) =>
        Resolve(First, pattern, Second).RunNumber.Should().Be(1);

    [Fact]
    public void ComicInfo_wins_over_the_page_names()
    {
        var info = new ComicInfo { Number = "3", Volume = 1963 };

        var comic = ComicIdentities.Resolve(First, info, ComicPageNames.Read(Pages("Harbor Watch v2 Annual 003-{0}.jpg")), new ComicVolumesOnDisk([First, Second]));

        (comic.Kind, comic.RunNumber, comic.RunYear).Should().Be((ComicIssueKind.Issue, null, 1963));
    }

    [Theory]
    [InlineData("Harbor Watch - The Short Winter 01 (2009) (Someone)/The Short Winter {0}.jpg", "Harbor Watch - The Short Winter")]
    [InlineData("Harbor Watch Extra- 0{0}.jpg", "Harbor Watch Extra")]
    [InlineData("{0}.jpg", null)]
    public void The_pages_say_what_the_comic_is_called(string pattern, string? name) =>
        ComicPageNames.Read(Pages(pattern)).Comic.Should().Be(name);
}
