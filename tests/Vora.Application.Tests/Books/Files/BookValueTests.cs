using Vora.Application.Books.Files;

namespace Vora.Application.Tests.Books.Files;

public class BookValueTests
{
    [Theory]
    [InlineData("9780306406157", "9780306406157")]
    [InlineData("urn:isbn:978-0-306-40615-7", "9780306406157")]
    [InlineData("ISBN 0-306-40615-2", "9780306406157")]
    [InlineData("080442957X", "9780804429573")]
    [InlineData("9780306406158", null)]
    [InlineData("0306406153", null)]
    [InlineData("1234567890123", null)]
    [InlineData("f3a1c0de-0000-4000-8000-978030640615", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Reads_isbns(string? value, string? expected) => BookIdentifiers.Isbn13(value).Should().Be(expected);

    [Theory]
    [InlineData("b00abcd123", "B00ABCD123")]
    [InlineData("0306406152", null)]
    [InlineData("B00ABC", null)]
    public void Reads_asins(string value, string? expected) => BookIdentifiers.Asin(value).Should().Be(expected);

    [Theory]
    [InlineData("1999", 1999, null, null)]
    [InlineData("1999-07", 1999, 7, null)]
    [InlineData("1999-07-04T00:00:00+00:00", 1999, 7, 4)]
    [InlineData("1999-02-31", 1999, 2, null)]
    [InlineData("July 4, 1999", 1999, 7, 4)]
    [InlineData("First published 1999 by Nobody", 1999, null, null)]
    public void Reads_dates(string value, int year, int? month, int? day) =>
        BookDates.Parse(value).Should().Be(new BookPublicationDate(year, month, day));

    [Theory]
    [InlineData("0101-01-01T00:00:00+00:00")]
    [InlineData("unknown")]
    [InlineData(null)]
    public void Ignores_dates_that_say_nothing(string? value) => BookDates.Parse(value).Should().BeNull();

    [Fact]
    public void Splits_and_turns_names()
    {
        BookNames.Read("Writer, Wanda; Ivor Ink & Paige Turner", null, ["aut"]).Select(person => (person.Name, person.SortName))
            .Should().Equal(("Wanda Writer", "Writer, Wanda"), ("Ivor Ink", null), ("Paige Turner", null));
        BookNames.Read("Ivor Ink, Jr.", "Ink, Ivor", []).Should().ContainSingle().Which.Name.Should().Be("Ivor Ink, Jr.");
    }
}
