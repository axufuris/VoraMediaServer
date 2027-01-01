using System.Text;
using Vora.Application.Comics;

namespace Vora.Application.Tests.Comics;

public class ComicDetailsTests
{
    [Fact]
    public void Comic_info_is_read_whole()
    {
        var info = ComicInfo.Read(Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="utf-8"?>
            <ComicInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <Title>The Long Tide</Title><Series>Harbor Lights</Series><Number>1.5</Number><Count>12</Count><Volume>2019</Volume>
              <Year>2020</Year><Month>3</Month><Day>-1</Day><Writer>Ana Poe, Bo Lee, ana poe</Writer><Genre>Mystery, Sea</Genre>
              <Web>https://example.org/1 javascript:alert(1)</Web><Manga>YesAndRightToLeft</Manga><AgeRating>Unknown</AgeRating>
              <LanguageISO>en</LanguageISO><CommunityRating>4.5</CommunityRating><StoryArc>Storm</StoryArc><StoryArcNumber>2</StoryArcNumber>
              <Pages><Page Image="0" Type="FrontCover" /><Page Image="4" DoublePage="true" /><Page Image="x" /></Pages>
            </ComicInfo>
            """))!;

        info.Should().BeEquivalentTo(new
        {
            Title = "The Long Tide", Series = "Harbor Lights", Number = "1.5", Count = 12, Volume = 2019, Year = 2020, Month = 3, Day = (int?)null,
            Date = new DateOnly(2020, 3, 1), Writers = new[] { "Ana Poe", "Bo Lee" }, Genres = new[] { "Mystery", "Sea" }, WebLinks = new[] { "https://example.org/1" },
            Direction = ComicReadingDirection.RightToLeft, AgeRating = (string?)null, Language = "en", CommunityRating = 4.5, StoryArcs = new[] { "Storm" },
            Pages = new[] { new ComicInfoPage(0, "FrontCover", false), new ComicInfoPage(4, null, true) }
        });
    }

    [Fact]
    public void Another_kind_of_xml_is_not_comic_info() => ComicInfo.Read("<Other />"u8.ToArray()).Should().BeNull();

    [Fact]
    public void Names_sort_as_people_read_them()
    {
        string[] sorted = ["a/1.jpg", "a/2.jpg", "a/002b.jpg", "a/10.jpg", "a/b/1.jpg", "a b/1.jpg", "B/1.jpg", "b/99999999999999999999999.jpg", "b/100000000000000000000000.jpg"];

        sorted.Reverse().Order(NaturalPathComparer.Instance).Should().Equal(sorted);
    }

    [Theory]
    [InlineData(1, 240)]
    [InlineData(240, 240)]
    [InlineData(241, 480)]
    [InlineData(99999, 3200)]
    public void Widths_go_up_to_the_next_step(int asked, int step) => ComicPageWidths.StepFor(asked).Should().Be(step);
}
