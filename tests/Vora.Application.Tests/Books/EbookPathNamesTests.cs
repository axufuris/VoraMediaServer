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

    [Theory]
    [InlineData("Ada Example/The Paper Lighthouse/A Example - [Harbour Lights] - The Paper Lighthouse.azw3", "Harbour Lights", null)]
    [InlineData("Ada Example/The Paper Lighthouse/Ada Example - [Harbour Lights - Small Boats 01] - The Paper Lighthouse (epub).epub", "Small Boats", 1.0)]
    public void Reads_a_series_without_a_number_and_a_series_inside_another(string path, string series, double? position)
    {
        var identity = Identify(path);

        identity.Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", Series = series, SeriesPosition = (decimal?)position });
    }

    [Theory]
    [InlineData("The Paper Lighthouse (Harbour Lights 11)", 10.0)]
    [InlineData("Harbour Lights #10: The Paper Lighthouse", 10.0)]
    [InlineData("Harbour Lights 10 - The Paper Lighthouse", 10.0)]
    [InlineData("A. Example - Harbour Lights 10", 10.0)]
    public void A_title_that_carries_its_series_or_author_is_cleaned(string embedded, double position)
    {
        var identity = Identify(
            "Ada Example/The Paper Lighthouse/A Example - [Harbour Lights 10] - The Paper Lighthouse (mobi).mobi",
            details: BookMetadata.Empty with { Title = embedded, Creators = [new BookContributor("The Paper Lighthouse", null, [])] });

        identity.Should().BeEquivalentTo(new { Title = "The Paper Lighthouse", Authors = new[] { "Ada Example" }, Series = "Harbour Lights", SeriesPosition = (decimal?)position });
    }

    [Theory]
    [InlineData("Room 12 - A Mystery")]
    [InlineData("Orbit 13")]
    public void A_title_with_a_number_of_its_own_is_kept(string title) =>
        Identify($"Ada Example/{title}/x1.epub", details: BookMetadata.Empty with { Title = title }).Title.Should().Be(title);

    [Theory]
    [InlineData("EDITORIAL REVIEW: A lamp goes out.", "A lamp goes out.")]
    [InlineData("SUMMARY: A lamp goes out.", "A lamp goes out.")]
    [InlineData("<h3>Product Description</h3><p>A lamp goes out.</p>", "A lamp goes out.")]
    [InlineData("Summary justice comes to the coast.", "Summary justice comes to the coast.")]
    public void A_label_before_a_description_is_left_out(string description, string shown) => BookText.Plain(description).Should().Be(shown);

    [Theory]
    [InlineData("A. B. Example", "A.B. Example")]
    [InlineData("A.B. Example", "A.B. Example")]
    [InlineData("Ada C. D. Example", "Ada C.D. Example")]
    [InlineData("Ada C. Example", "Ada C. Example")]
    public void Initials_are_written_one_way(string name, string written) => Vora.Application.Books.BookNames.PersonName(name).Should().Be(written);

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
