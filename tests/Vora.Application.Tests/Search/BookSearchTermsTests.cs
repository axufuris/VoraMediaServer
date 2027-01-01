using System.Globalization;
using Vora.Application.Search;

namespace Vora.Application.Tests.Search;

public class BookSearchTermsTests
{
    [Theory]
    [InlineData("Tideline 2", "Tideline", "2", "2")]
    [InlineData("The Long Tideline #02", "The Long Tideline", "02", "2")]
    [InlineData("Tideline 2.5", "Tideline", "2.5", "2.5")]
    [InlineData("Tideline 2,5", "Tideline", "2,5", "2.5")]
    [InlineData("Tideline, Book 12", "Tideline", "12", "12")]
    [InlineData("Tideline: book #3", "Tideline", "3", "3")]
    [InlineData("Tideline - vol. 3", "Tideline", "3", "3")]
    [InlineData("  tideline volume 0.5 ", "tideline", "0.5", "0.5")]
    public void A_name_and_a_number_are_read(string query, string name, string number, string position) =>
        BookSearchTerms.From(query).Should().Be(new BookSearchTerms(name, number, decimal.Parse(position, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Tideline")]
    [InlineData("1984")]
    [InlineData("#12")]
    [InlineData("Area51")]
    [InlineData("9780306406157")]
    [InlineData("isbn 9780306406157")]
    public void Other_words_name_none(string? query) => BookSearchTerms.From(query).Should().BeNull();
}
