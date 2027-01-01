using Vora.Application.Books.Files;
using Vora.Application.Books.Scanning;

namespace Vora.Application.Tests.Books;

public class EbookPathNamesTests
{
    private static BookIdentity Identify(string relative, bool sharesFolder = false, BookMetadata? details = null, string? pattern = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "shelf");
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        return EbookIdentities.Resolve(EbookPathNames.Read(root, path, sharesFolder, pattern), details ?? BookMetadata.Empty, Path.GetFileNameWithoutExtension(path));
    }

    [Theory]
    [InlineData("Ada Example/The Paper Lighthouse (12)/The Paper Lighthouse - Ada Example.epub", "The Paper Lighthouse", "Ada Example", null, null)]
    [InlineData("Ada Example/The Paper Lighthouse.epub", "The Paper Lighthouse", "Ada Example", null, null)]
    [InlineData("Ada Example - The Paper Lighthouse.epub", "The Paper Lighthouse", "Ada Example", null, null)]
    [InlineData("The Paper Lighthouse.epub", "The Paper Lighthouse", null, null, null)]
    [InlineData("Ada Example/Harbour Lights/02 - The Paper Lighthouse.epub", "The Paper Lighthouse", "Ada Example", "Harbour Lights", 2.0)]
    [InlineData("Ada Example/Harbour Lights/Book 2.5 - The Paper Lighthouse.epub", "The Paper Lighthouse", "Ada Example", "Harbour Lights", 2.5)]
    [InlineData("Ada Example/Ada Example - [Harbour Lights 03] - The Paper Lighthouse (retail) (epub).epub", "The Paper Lighthouse", "Ada Example", "Harbour Lights", 3.0)]
    [InlineData("Ada Example - Harbour Lights 04 - The Paper Lighthouse.mobi", "The Paper Lighthouse", "Ada Example", "Harbour Lights", 4.0)]
    public void Reads_the_common_ways_people_keep_ebooks(string path, string title, string? author, string? series, double? position)
    {
        var identity = Identify(path);

        identity.Title.Should().Be(title);
        identity.Authors.Should().Equal(author == null ? [] : [author]);
        identity.Series.Should().Be(series);
        identity.SeriesPosition.Should().Be((decimal?)position);
    }

    [Fact]
    public void A_folder_of_several_books_names_each_by_its_file()
    {
        Identify("Ada Example/Everything/The Paper Lighthouse.epub", sharesFolder: true).Title.Should().Be("The Paper Lighthouse");
        Identify("Ada Example/The Paper Lighthouse/x1.epub").Title.Should().Be("The Paper Lighthouse");
    }

    [Fact]
    public void The_files_own_details_win_over_its_path()
    {
        var details = BookMetadata.Empty with
        {
            Title = "The Paper Lighthouse (A Harbour Lights Novel)",
            Creators = [new BookContributor("Ada Example", null, ["aut"]), new BookContributor("Tim Translator", null, ["trl"])],
            Series = [new BookSeriesEntry("Harbour Lights", 2)]
        };

        var identity = Identify("Someone/Wrong/wrong.epub", details: details);

        identity.Title.Should().Be("The Paper Lighthouse");
        identity.Authors.Should().Equal("Ada Example");
        identity.Series.Should().Be("Harbour Lights");
        identity.SeriesPosition.Should().Be(2);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("Microsoft Word - draft7.doc")]
    [InlineData("  ")]
    public void A_title_a_program_left_behind_is_not_used(string title) =>
        Identify("Ada Example/The Paper Lighthouse.epub", details: BookMetadata.Empty with { Title = title }).Title.Should().Be("The Paper Lighthouse");

    [Theory]
    [InlineData("Ada Example/Sea Stories/Salt.epub", "Salt", "Salt")]
    [InlineData("Ada Example/Sea Stories/1984.epub", "1984", "1984")]
    [InlineData("Ada Example/The Paper Lighthouse/tpl_v2.epub", "tpl_v2", "The Paper Lighthouse")]
    [InlineData("Ada Example/The Paper Lighthouse/lighthouse.epub", "lighthouse", "The Paper Lighthouse")]
    public void A_one_word_title_is_kept_unless_it_is_only_a_file_name(string path, string embedded, string title) =>
        Identify(path, details: BookMetadata.Empty with { Title = embedded }).Title.Should().Be(title);

    [Fact]
    public void A_librarys_own_pattern_is_tried_first() =>
        Identify("2019/Ada Example/The Paper Lighthouse.epub", pattern: @"^(?<Year>\d{4})/(?<Author>[^/]+)/(?<FileTitle>[^/]+)$")
            .Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", Year = 2019, Authors = new[] { "Ada Example" } });
}
