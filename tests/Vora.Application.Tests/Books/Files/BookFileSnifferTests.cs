using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Tests.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files;

public class BookFileSnifferTests
{
    private static readonly byte[] Zip = TestZip.Of(("a.txt", "a"));
    private static readonly byte[] Rar = [.. "Rar!"u8, 0x1A, 0x07, 0x01, 0x00];
    private static readonly byte[] SevenZip = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4];

    private static BookFileCheck Check(byte[] content, string extension) => BookFileSniffer.Check(new MemoryStream(content), extension);

    [Fact]
    public void Accepts_files_whose_contents_match_their_extension()
    {
        Check(Zip, ".epub").Should().Be(BookFileCheck.Accepted(BookFileFormat.Epub));
        Check("%PDF-1.7"u8.ToArray(), ".PDF").Should().Be(BookFileCheck.Accepted(BookFileFormat.Pdf));
        Check(new KindleBuilder { Text = "<html/>" }.Build(), ".mobi").Should().Be(BookFileCheck.Accepted(BookFileFormat.Mobi));
        Check(new KindleBuilder { Text = "<html/>", Version = 8 }.Build(), ".azw3").Should().Be(BookFileCheck.Accepted(BookFileFormat.Azw3));
    }

    [Fact]
    public void Reports_the_real_archive_kind_of_a_mislabelled_comic()
    {
        Check(Zip, ".cbr").Should().Be(BookFileCheck.Accepted(BookFileFormat.ComicZip));
        Check(Rar, ".cbz").Should().Be(BookFileCheck.Accepted(BookFileFormat.ComicRar));
        Check(SevenZip, ".cb7").Should().Be(BookFileCheck.Accepted(BookFileFormat.ComicSevenZip));

        var tar = new byte[512];
        "ustar"u8.CopyTo(tar.AsSpan(257));
        Check(tar, ".cbt").Should().Be(BookFileCheck.Accepted(BookFileFormat.ComicTar));
    }

    [Theory]
    [InlineData(".epub")]
    [InlineData(".pdf")]
    [InlineData(".mobi")]
    [InlineData(".cbz")]
    [InlineData(".exe")]
    public void Refuses_plain_text_whatever_it_is_called(string extension)
    {
        var check = Check(Encoding.UTF8.GetBytes("Visit our website for more books."), extension);

        check.IsBook.Should().BeFalse();
        check.Reason.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Says_what_a_refused_file_really_is()
    {
        Check("%PDF-1.7"u8.ToArray(), ".epub").Format.Should().Be(BookFileFormat.Pdf);
        Check(Rar, ".epub").Format.Should().Be(BookFileFormat.ComicRar);
    }

    [Fact]
    public void Refuses_an_empty_file() => Check([], ".epub").IsBook.Should().BeFalse();

    [Fact]
    public void Recognises_the_kindle_kinds_it_cannot_convert()
    {
        Check([.. "TPZ0"u8, .. new byte[100]], ".azw").Format.Should().Be(BookFileFormat.KindleTopaz);
        Check([.. "CONT"u8, .. new byte[100]], ".azw").Format.Should().Be(BookFileFormat.KindleKfx);
    }
}
