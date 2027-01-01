using Vora.Application.Search;

namespace Vora.Application.Tests.Search;

public class ComicSearchTermsTests
{
    [Theory]
    [InlineData("Harbor Watch 12", "Harbor Watch", "12", false)]
    [InlineData("Harbor Watch #012", "Harbor Watch", "12", false)]
    [InlineData("Harbor Watch no. 1.5", "Harbor Watch", "1.5", false)]
    [InlineData("Harbor Watch issue 0", "Harbor Watch", "0", false)]
    [InlineData("Paper Lanterns v3", "Paper Lanterns", "3", true)]
    [InlineData("Paper Lanterns Vol. 03", "Paper Lanterns", "3", true)]
    [InlineData("Paper Lanterns, volume 3", "Paper Lanterns", "3", true)]
    public void Words_that_name_one_issue_are_read(string query, string series, string number, bool isVolume) =>
        ComicSearchTerms.From(query).Should().Be(new ComicSearchTerms(series, number, isVolume));

    [Theory]
    [InlineData("Harbor Watch")]
    [InlineData("2016")]
    [InlineData("Area51")]
    public void Other_words_name_none(string query) => ComicSearchTerms.From(query).Should().BeNull();
}
