using Vora.Application.Comics;
using Vora.Application.Comics.Scanning;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public class ComicIdentityTests
{
    private const string Folder = "Harbor Watch/Volume 2 (2016)/";

    [Fact]
    public void The_folder_names_the_run_and_the_file_names_the_issue()
    {
        var comic = ComicIdentities.Resolve(Folder + "Harbor Watch (2016) Volume 2 Issue 012.cbz", null);

        comic.Series.Should().Be("Harbor Watch");
        comic.Kind.Should().Be(ComicIssueKind.Issue);
        (comic.RunNumber, comic.RunYear).Should().Be((2, 2016));
        (comic.Number, comic.SortNumber).Should().Be(("12", 12m));
        comic.VolumeNumber.Should().BeNull();
        comic.Title.Should().Be("Harbor Watch #12");
    }

    [Fact]
    public void A_copy_of_an_issue_is_the_same_issue()
    {
        var first = ComicIdentities.Resolve(Folder + "Harbor Watch (2016) Volume 2 Issue 338.cbz", null);
        var copy = ComicIdentities.Resolve(Folder + "Harbor Watch (2016) Volume 2 Issue 338 (1).cbz", null);

        copy.IssueKey.Should().Be(first.IssueKey);
        copy.SeriesKey.Should().Be(first.SeriesKey);
    }

    [Theory]
    [InlineData("Harbor Watch (2016) Volume 2 Issue 012 - 700.5.cbz", "12", null)]
    [InlineData("Harbor Watch (2016) Volume 2 Issue 012 - 014.cbz", "12", "14")]
    public void A_range_is_believed_only_when_one_file_could_hold_it(string file, string number, string? end)
    {
        var comic = ComicIdentities.Resolve(Folder + file, null);

        comic.Number.Should().Be(number);
        comic.NumberEnd.Should().Be(end);
    }

    [Fact]
    public void The_details_inside_the_file_win_over_its_name()
    {
        var comic = ComicIdentities.Resolve("Downloads/scan 7.cbz", new ComicInfo { Series = "Harbor Watch", Number = "007", Volume = 2016, Title = "Low Tide", Year = 2017 });

        comic.Series.Should().Be("Harbor Watch");
        (comic.Number, comic.RunYear, comic.RunNumber).Should().Be(("7", 2016, null));
        comic.StoryTitle.Should().Be("Low Tide");
        comic.Title.Should().Be("Harbor Watch #7");
    }

    [Fact]
    public void A_manga_volume_is_a_volume_and_not_a_run()
    {
        var comic = ComicIdentities.Resolve("Paper Lanterns/Paper Lanterns v03.cbz", new ComicInfo { Direction = ComicReadingDirection.RightToLeft });

        comic.Kind.Should().Be(ComicIssueKind.Volume);
        (comic.VolumeNumber, comic.RunNumber).Should().Be((3, null));
        comic.Title.Should().Be("Paper Lanterns Vol. 3");
    }

    [Fact]
    public void A_chapter_says_so()
    {
        var comic = ComicIdentities.Resolve("Paper Lanterns/Paper Lanterns Chapter 097.cbz", null);

        comic.Kind.Should().Be(ComicIssueKind.Chapter);
        comic.Title.Should().Be("Paper Lanterns Chapter 97");
    }

    [Theory]
    [InlineData("Annual", ComicIssueKind.Annual, "Harbor Watch Annual #1")]
    [InlineData("TPB", ComicIssueKind.TradePaperback, "Harbor Watch TPB #1")]
    [InlineData("One-Shot", ComicIssueKind.OneShot, "Harbor Watch #1")]
    public void The_format_in_the_file_decides_the_kind(string format, ComicIssueKind kind, string title)
    {
        var comic = ComicIdentities.Resolve(Folder + "x.cbz", new ComicInfo { Series = "Harbor Watch", Number = "1", Format = format });

        comic.Kind.Should().Be(kind);
        comic.Title.Should().Be(title);
    }

    [Fact]
    public void An_annual_and_an_issue_with_one_number_stay_apart()
    {
        var info = new ComicInfo { Series = "Harbor Watch", Number = "1" };

        ComicIdentities.Resolve("x.cbz", info).IssueKey.Should().NotBe(ComicIdentities.Resolve("x.cbz", info with { Format = "Annual" }).IssueKey);
    }

    [Fact]
    public void Issues_are_read_run_by_run_and_collected_editions_come_last()
    {
        var old = new ComicRun { StartYear = 1988 };
        var fresh = new ComicRun { StartYear = 2016 };
        ComicIssue Issue(ComicRun run, ComicIssueKind kind, decimal number, string title) => new() { ComicRun = run, ComicRunId = run.Id, Kind = kind, SortNumber = number, Title = title, IssueKey = title };
        List<ComicIssue> series =
        [
            Issue(old, ComicIssueKind.TradePaperback, 1, "book"),
            Issue(fresh, ComicIssueKind.Issue, 1, "new one"),
            Issue(old, ComicIssueKind.Annual, 1, "annual"),
            Issue(old, ComicIssueKind.Issue, 10, "ten"),
            Issue(old, ComicIssueKind.Issue, 2, "two")
        ];

        ComicOrder.Arrange(series);

        series.OrderBy(i => i.ReadingOrder).Select(i => i.Title).Should().Equal("two", "ten", "annual", "new one", "book");
        series.Where(i => i.IsCollected).Select(i => i.Title).Should().Equal("book");
    }

    [Fact]
    public void A_series_of_only_volumes_has_no_collected_editions()
    {
        var run = new ComicRun();
        List<ComicIssue> series = [new() { ComicRun = run, Kind = ComicIssueKind.Volume, SortNumber = 1, Title = "1", IssueKey = "1" }, new() { ComicRun = run, Kind = ComicIssueKind.Volume, SortNumber = 2, Title = "2", IssueKey = "2" }];

        ComicOrder.Arrange(series);

        series.Should().OnlyContain(i => !i.IsCollected);
    }
}
