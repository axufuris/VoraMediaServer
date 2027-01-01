using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files.Kindle;

public class KindleFileTests
{
    [Fact]
    public void Detects_protection_and_refuses_to_convert()
    {
        var builder = new KindleBuilder { Text = "<p>x</p>", Encryption = 2, Resources = { TestPictures.Jpeg() } }.With(201, 0);
        using var file = KindleFile.Open(new MemoryStream(builder.Build()));

        file.Protection.Should().Be(BookProtection.Kindle);
        file.CanConvert.Should().BeFalse();
        file.ReadCover().Should().BeNull();
        file.Metadata.Title.Should().Be("The Paper Lighthouse");
        ConvertedBook.ProblemOf(() => file.ConvertToEpub(Stream.Null, TestContext.Current.CancellationToken)).Should().Be(BookFileProblem.Protected);
    }

    [Fact]
    public void Refuses_a_print_replica()
    {
        using var file = KindleFile.Open(new MemoryStream(new KindleBuilder { Text = "%MOP and a PDF" }.Build()));

        file.Format.Should().Be(BookFileFormat.KindlePrintReplica);
        file.CanConvert.Should().BeFalse();
        ConvertedBook.ProblemOf(() => file.ConvertToEpub(Stream.Null, TestContext.Current.CancellationToken)).Should().Be(BookFileProblem.Unsupported);
    }

    [Fact]
    public void Refuses_what_is_not_a_kindle_book()
    {
        ConvertedBook.ProblemOf(() => KindleFile.Open(new MemoryStream(Encoding.UTF8.GetBytes("hello")))).Should().Be(BookFileProblem.NotABook);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    public void A_damaged_file_only_ever_fails_as_a_damaged_book(int version)
    {
        var builder = version == 8
            ? Kf8BookTests.Novel()
            : new KindleBuilder { Text = "<h1>One</h1><p>Some words to read.</p><img recindex=\"1\">", Resources = { TestPictures.Jpeg(8, 8) } };

        foreach (var damaged in DamagedFiles.Of(builder.With(100, "Wanda Writer").With(201, 0).Build(), 1500))
        {
            try
            {
                using var file = KindleFile.Open(new MemoryStream(damaged));
                file.ReadCover();
                file.ConvertToEpub(new MemoryStream(), TestContext.Current.CancellationToken);
            }
            catch (BookFileException)
            {
            }
        }
    }
}
