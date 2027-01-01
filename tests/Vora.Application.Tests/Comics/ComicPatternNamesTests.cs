using Vora.Application.Comics.Names;
using Vora.Application.Comics.Scanning;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public class ComicPatternNamesTests
{
    private const string Dated = @"^(?<Series>[^/]+)/(?<Year>\d{4}) no (?<Issue>\d+)(?: to (?<IssueEnd>\d+))?(?: (?<Special>Annual|TPB))?(?: - (?<IssueTitle>[^/]+))?$";

    [Fact]
    public void The_pattern_reads_the_path_without_the_extension() =>
        ComicPatternNames.Read("Harbor Watch/2016 no 007 - The Long Tide.cbz", Dated)
            .Should().BeEquivalentTo(new { Series = "Harbor Watch", Kind = ComicFileKind.Issue, Issue = "7", Year = 2016, IssueTitle = "The Long Tide" });

    [Fact]
    public void A_range_and_a_special_are_read()
    {
        ComicPatternNames.Read("Harbor Watch/2016 no 1 to 3.cbz", Dated).Should().BeEquivalentTo(new { Issue = "1", IssueEnd = "3" });
        ComicPatternNames.Read("Harbor Watch/2016 no 1 Annual.cbz", Dated).Should().BeEquivalentTo(new { Kind = ComicFileKind.Annual });
        ComicPatternNames.Read("Harbor Watch/2016 no 1 TPB.cbz", Dated).Should().BeEquivalentTo(new { Kind = ComicFileKind.TradePaperback });
    }

    [Fact]
    public void A_volume_without_an_issue_is_a_collected_volume()
    {
        const string pattern = @"^(?<Series>[^/]+)/book (?<Volume>\d+)$";

        ComicPatternNames.Read("Paper Lanterns/book 03.cbz", pattern).Should().BeEquivalentTo(new { Kind = ComicFileKind.CollectedVolume, Volume = 3, Issue = (string?)null });
        ComicIdentities.Resolve("Paper Lanterns/book 03.cbz", null, pattern).Should().BeEquivalentTo(new { Series = "Paper Lanterns", Kind = ComicIssueKind.Volume, VolumeNumber = 3 });
    }

    [Fact]
    public void A_name_the_pattern_does_not_read_is_read_automatically() =>
        ComicIdentities.Resolve("Harbor Watch (2016) #012.cbz", null, Dated).Should().BeEquivalentTo(new { Series = "Harbor Watch", Number = "12" });

    [Fact]
    public void The_files_own_details_still_win() =>
        ComicIdentities.Resolve("Harbor Watch/2016 no 7.cbz", new Application.Comics.ComicInfo { Series = "Copper Gate", Number = "9" }, Dated)
            .Should().BeEquivalentTo(new { Series = "Copper Gate", Number = "9" });

    [Theory]
    [InlineData(null, false)]
    [InlineData(Dated, false)]
    [InlineData(@"(?<Title>.+)", true)]
    [InlineData(@"(?<Series>", true)]
    public void A_pattern_that_cannot_work_is_named(string? pattern, bool isWrong) => (ComicPatternNames.ProblemWith(pattern) != null).Should().Be(isWrong);
}
