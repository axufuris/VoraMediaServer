using Vora.Application.Books.Details;

namespace Vora.Application.Tests.Books;

public class BookLanguagesTests
{
    [Theory]
    [InlineData("english", "en")]
    [InlineData("eng", "en")]
    [InlineData("German", "de")]
    [InlineData("ger", "de")]
    [InlineData("fre", "fr")]
    [InlineData("es", "es")]
    [InlineData("Klingon", null)]
    [InlineData(null, null)]
    public void A_language_from_a_catalog_becomes_its_code(string? language, string? code) => Assert.Equal(code, BookLanguages.CodeFor(language));
}
