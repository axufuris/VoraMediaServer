using Vora.Application.Books;

namespace Vora.Application.Tests.Books;

public class BookAgeRatingsTests
{
    [Theory]
    [InlineData("kids 7+", "Kids 7+")]
    [InlineData(" Teen 13+ ", "Teen 13+")]
    [InlineData("PG-13", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_ratings_on_the_scale_are_kept(string? asked, string? kept) =>
        BookAgeRatings.Known(asked).Should().Be(kept);
}
