using Vora.Application.Comics.Names;

namespace Vora.Application.Tests.Comics;

public class ComicFileNamesTests
{
    [Theory]
    [InlineData("Harbor Lights 001 (2019) (Digital) (Group-Name).cbz", "Harbor Lights", "1", null, 2019, "Group-Name")]
    [InlineData("Harbor Lights #12 (2019).cbr", "Harbor Lights", "12", null, 2019, null)]
    [InlineData("Harbor Lights v1 #012.cbz", "Harbor Lights", "12", 1, null, null)]
    [InlineData("Harbor Lights v2 003 (2021) (digital) (Scan Crew).cbz", "Harbor Lights", "3", 2, 2021, "Scan Crew")]
    [InlineData("Harbor Lights Vol. 3 #7.cbz", "Harbor Lights", "7", 3, null, null)]
    [InlineData("Harbor Lights 1.5 (2019).cbz", "Harbor Lights", "1.5", null, 2019, null)]
    [InlineData("Harbor Lights 000 (2019).cbz", "Harbor Lights", "0", null, 2019, null)]
    [InlineData("Harbor Lights #0.cbz", "Harbor Lights", "0", null, null, null)]
    [InlineData("Harbor Lights #-1 (1997).cbz", "Harbor Lights", "-1", null, 1997, null)]
    [InlineData("Harbor Lights #½ (1999).cbz", "Harbor Lights", "½", null, 1999, null)]
    [InlineData("Harbor Lights 012a (2019).cbz", "Harbor Lights", "12A", null, 2019, null)]
    [InlineData("Harbor Lights 023.NOW (2014).cbz", "Harbor Lights", "23.NOW", null, 2014, null)]
    [InlineData("Harbor_Lights_004_(2019)_(Crew).cbz", "Harbor Lights", "4", null, 2019, "Crew")]
    [InlineData("Harbor.Lights.005.2019.cbz", "Harbor Lights", "5", null, 2019, null)]
    [InlineData("Harbor Lights - 006.cbz", "Harbor Lights", "6", null, null, null)]
    [InlineData("Harbor Lights Issue 8 (2019-05).cbz", "Harbor Lights", "8", null, 2019, null)]
    [InlineData("Agent 47 003 (2018).cbz", "Agent 47", "3", null, 2018, null)]
    [InlineData("2099 Nights 004 (1993).cbz", "2099 Nights", "4", null, 1993, null)]
    [InlineData("Blade City 2049 #2 (2019).cbz", "Blade City 2049", "2", null, 2019, null)]
    [InlineData("100 Lanterns 012 (2001).cbz", "100 Lanterns", "12", null, 2001, null)]
    [InlineData("X-Crew 101.cbz", "X-Crew", "101", null, null, null)]
    [InlineData("Harbor Lights 1000 (2018) (Webrip) (Crew-DCP).cbz", "Harbor Lights", "1000", null, 2018, "Crew-DCP")]
    [InlineData("Harbor Lights Issue 1000000.cbz", "Harbor Lights", "1000000", null, null, null)]
    [InlineData("Harbor Lights 01 (1).cbz", "Harbor Lights", "1", null, null, null)]
    public void Single_issues(string path, string series, string issue, int? volume, int? year, string? group) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = series, Issue = issue, Volume = volume, Year = year, ScanGroup = group, Kind = ComicFileKind.Issue });

    [Theory]
    [InlineData("Harbor Lights 02 (of 06) (2019).cbz", "2", null, 6)]
    [InlineData("Harbor Lights 2 of 6 (2019).cbz", "2", null, 6)]
    [InlineData("Harbor Lights #1-3 (2019).cbz", "1", "3", null)]
    [InlineData("Harbor Lights 001-006 (2019).cbz", "1", "6", null)]
    public void Ranges_and_counts(string path, string issue, string? end, int? count) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = "Harbor Lights", Issue = issue, IssueEnd = end, IssueCount = count, Year = 2019 });

    [Theory]
    [InlineData("Harbor Lights Annual 001 (2019).cbz", ComicFileKind.Annual, "1", 2019)]
    [InlineData("Harbor Lights Annual #2.cbz", ComicFileKind.Annual, "2", null)]
    [InlineData("Harbor Lights Annual 2019.cbz", ComicFileKind.Annual, null, 2019)]
    [InlineData("Harbor Lights Annual (2019).cbz", ComicFileKind.Annual, null, 2019)]
    [InlineData("Harbor Lights Special 01 (2019).cbz", ComicFileKind.Special, "1", 2019)]
    [InlineData("Harbor Lights FCBD (2019).cbz", ComicFileKind.Special, null, 2019)]
    [InlineData("Harbor Lights One-Shot (2019).cbz", ComicFileKind.OneShot, null, 2019)]
    [InlineData("Harbor Lights TPB (2019).cbz", ComicFileKind.TradePaperback, null, 2019)]
    [InlineData("Harbor Lights Omnibus (2019).cbz", ComicFileKind.Omnibus, null, 2019)]
    [InlineData("Harbor Lights HC (2019).cbz", ComicFileKind.Hardcover, null, 2019)]
    [InlineData("Harbor Lights (FCBD) (2019).cbz", ComicFileKind.Special, null, 2019)]
    [InlineData("Harbor_Lights_2019__Digital_TPB__Crew_.cbz", ComicFileKind.TradePaperback, null, 2019)]
    [InlineData("Harbor Lights/Volume 1/Harbor Lights (2019).cbz", ComicFileKind.Standalone, null, 2019)]
    [InlineData("Harbor Lights 2019.cbz", ComicFileKind.Standalone, null, 2019)]
    [InlineData("Harbor Lights (2019) GN.cbz", ComicFileKind.GraphicNovel, null, 2019)]
    public void Annuals_specials_and_collections(string path, ComicFileKind kind, string? issue, int? year) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = "Harbor Lights", Kind = kind, Issue = issue, Year = year });

    [Theory]
    [InlineData("Harbor Lights v01 (2019) (Digital).cbz", 1, null, null)]
    [InlineData("Harbor Lights Vol. 2 - The Long Tide (2019).cbz", 2, null, "The Long Tide")]
    [InlineData("Harbor Lights Volume 3 (2019).cbz", 3, null, null)]
    [InlineData("Harbor Lights v01-03 (2019).cbz", 1, 3, null)]
    public void Collected_volumes(string path, int volume, int? end, string? title) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = "Harbor Lights", Kind = ComicFileKind.CollectedVolume, Volume = volume, VolumeEnd = end, IssueTitle = title, Year = 2019, Issue = (string?)null });

    [Theory]
    [InlineData("Harbor Lights/Volume 1 (2019)/Harbor Lights (2019) Volume 1 Issue 003.cbz", "3", 1, 2019)]
    [InlineData("Harbor Lights/Volume 01 (2019)/Issue 012.cbz", "12", 1, 2019)]
    [InlineData("Harbor Lights (2019)/003.cbz", "3", null, 2019)]
    [InlineData("Harbor Lights (2019)/#04 - The Long Tide.cbz", "4", null, 2019)]
    [InlineData("Small Press\\Harbor Lights (2019)\\Harbor Lights 05.cbz", "5", null, 2019)]
    [InlineData("Harbor Lights (2019)/Issues/006.cbz", "6", null, 2019)]
    [InlineData("Harbor Lights/v2/007.cbz", "7", 2, null)]
    public void Folders_fill_in_what_the_file_leaves_out(string path, string issue, int? volume, int? volumeYear) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = "Harbor Lights", Issue = issue, Volume = volume, VolumeYear = volumeYear });

    [Theory]
    [InlineData("Harbor Lights.cbz", "Harbor Lights", null)]
    [InlineData("Harbor Lights (2019).pdf", "Harbor Lights", 2019)]
    [InlineData("1984.cbz", "1984", null)]
    [InlineData("300 (1998).cbz", "300", 1998)]
    public void A_name_without_an_issue_stands_alone(string path, string series, int? year) =>
        ComicFileNames.Read(path).Should().BeEquivalentTo(new { Series = series, Year = year, Issue = (string?)null, Kind = ComicFileKind.Standalone });

    [Fact]
    public void Issue_titles_are_read() => ComicFileNames.Read("Harbor Lights #4 - The Long Tide (2019).cbz")!.IssueTitle.Should().Be("The Long Tide");

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1.5", 1.5)]
    [InlineData("½", 0.5)]
    [InlineData("-1", -1)]
    [InlineData("12A", 12)]
    [InlineData("23.NOW", 23)]
    public void Issues_sort_by_number(string issue, double order) => ComicFileNames.OrderOf(issue).Should().Be((decimal)order);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("///")]
    public void Nothing_gives_nothing(string? path) => ComicFileNames.Read(path).Should().BeNull();

    [Fact]
    public void Odd_names_are_read_quickly_and_without_errors()
    {
        var random = new Random(3);
        const string letters = "ab019 .-_#()[]{}v½/\\,'\u0001\u0002\u0003";
        var started = TimeProvider.System.GetTimestamp();
        for (var i = 0; i < 20_000; i++) ComicFileNames.Read(new string(Enumerable.Range(0, random.Next(80)).Select(_ => letters[random.Next(letters.Length)]).ToArray()));
        foreach (var piece in new[] { "(", "1 ", "v1 ", "a.", "#", "annual ", " ", "1-" }) ComicFileNames.Read(string.Concat(Enumerable.Repeat(piece, 1000 / piece.Length)));
        TimeProvider.System.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(20));
    }
}
