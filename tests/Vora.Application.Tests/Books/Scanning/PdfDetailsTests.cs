using FluentAssertions;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Pdf;

namespace Vora.Application.Tests.Books.Scanning;

public class PdfDetailsTests
{
    [Theory]
    [InlineData("Salt", "Ada Example", "Salt: A Story", "office", "Salt: A Story", null)]
    [InlineData("Salt", null, "Salt: A Story", "Ada Example", "Salt: A Story", "Ada Example")]
    [InlineData("Salt", null, "Salt", "user1", "Salt", null)]
    [InlineData("Salt", null, "final_v3.indd", "Ada Example", null, null)]
    [InlineData("Scan 0012", null, "Salt", "Ada Example", "Salt", "Ada Example")]
    [InlineData("Salt", null, null, "Ada Example", null, null)]
    public void The_file_name_decides_whether_what_the_pdf_says_is_believed(string named, string? folder, string? title, string? author, string? expectedTitle, string? expectedAuthor)
    {
        var details = PdfDetails.From(new PdfFacts(title, author, 3, []), new BookPathDetails(folder, named, null, null, null, null, null, null), named);

        details.Title.Should().Be(expectedTitle);
        details.Creators.Select(c => c.Name).Should().Equal(expectedAuthor == null ? [] : [expectedAuthor]);
    }
}
