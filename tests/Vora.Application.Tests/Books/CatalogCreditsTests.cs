using Vora.Application.Books.Details;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Books;

public sealed class CatalogCreditsTests
{
    [Fact]
    public void Only_sources_whose_terms_require_a_credit_get_one()
    {
        var open = Substitute.For<IBookMetadataProvider>();
        open.Id.Returns("open");
        open.Credit.Returns((CatalogCredit?)null);
        var licensed = Substitute.For<IComicMetadataProvider>();
        licensed.Id.Returns("licensed");
        licensed.Credit.Returns(new CatalogCredit("Data from Licensed", "https://example.com"));

        var shown = new CatalogCredits([open], [licensed]).For(
        [
            new CreditedSource("open", "https://example.org/book/1", []),
            new CreditedSource("licensed", "https://example.com/issue/1", ["https://example.net/wiki Example Wiki"])
        ]);

        shown.Select(c => (c.Text, c.Url)).Should().Equal(("Data from Licensed", "https://example.com/issue/1"), ("Example Wiki", "https://example.net/wiki"));
    }
}
