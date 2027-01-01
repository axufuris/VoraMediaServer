using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files.Kindle;

public class KindleTextTests
{
    private static List<byte[]> Huffman(params (byte[] Content, bool IsFinal)[] phrases)
    {
        List<byte> codes = [.. "HUFF"u8, .. KindleBuilder.Number(0x18), .. KindleBuilder.Number(24), .. KindleBuilder.Number(24 + 1024), .. new byte[8]];
        for (var index = 0; index < 256; index++) codes.AddRange(KindleBuilder.Number(255 << 8 | 0x80 | 8));
        codes.AddRange(new byte[256]);

        var offsets = new List<byte>();
        var content = new List<byte>();
        foreach (var (phrase, isFinal) in phrases)
        {
            var offset = phrases.Length * 2 + content.Count;
            offsets.AddRange([(byte)(offset >> 8), (byte)offset]);
            var length = phrase.Length | (isFinal ? 0x8000 : 0);
            content.AddRange([(byte)(length >> 8), (byte)length, .. phrase]);
        }
        return
        [
            [.. codes],
            [.. "CDIC"u8, .. KindleBuilder.Number(0x10), .. KindleBuilder.Number((uint)phrases.Length), .. KindleBuilder.Number(8), .. offsets, .. content]
        ];
    }

    [Fact]
    public void Unpacks_palmdoc_text()
    {
        KindleText.UnpackPalmDoc([.. "ab"u8, 0x80, 0x10 | 1, 0xC0 | (byte)'x', 2, 0xFF, 0x80]).Should().Equal([.. "abababa"u8[..6], .. " @x"u8[..1], (byte)'@' + 56, 0xFF, 0x80]);
    }

    [Fact]
    public void Refuses_palmdoc_text_that_points_before_its_start()
    {
        var unpack = () => KindleText.UnpackPalmDoc([(byte)'a', 0x80, 0x80]);

        unpack.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public void Measures_the_extra_bytes_after_a_text_record()
    {
        KindleText.TrailingLength("text"u8, 0).Should().Be(0);
        KindleText.TrailingLength([.. "text"u8, 9, 9, 2], 1).Should().Be(3);
        KindleText.TrailingLength([.. "text"u8, 7, 0x82], 2).Should().Be(2);
        KindleText.TrailingLength([.. "text"u8, 0, 7, 0x82], 3).Should().Be(3);
        KindleText.TrailingLength([0xFF], 2).Should().Be(1);
    }

    [Fact]
    public void Unpacks_huffman_text_with_phrases_inside_phrases()
    {
        using var epub = ConvertedBook.Of(new KindleBuilder
        {
            Compression = 0x4448,
            TextRecords = [[255, 253, 254]],
            HuffmanRecords = Huffman(("<p>"u8.ToArray(), true), ("</p>"u8.ToArray(), true), ([252, 252], false), ("la"u8.ToArray(), true))
        });

        epub.Page("text/part0001.xhtml").Should().Contain("<p>lala</p>");
    }

    [Fact]
    public void Refuses_a_phrase_that_contains_itself()
    {
        var convert = () => ConvertedBook.Of(new KindleBuilder { Compression = 0x4448, TextRecords = [[255]], HuffmanRecords = Huffman(([255, 255], false)) });

        convert.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public void Refuses_a_compression_it_does_not_know()
    {
        var convert = () => ConvertedBook.Of(new KindleBuilder { Compression = 9, Text = "x" });

        convert.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Unsupported);
    }
}
