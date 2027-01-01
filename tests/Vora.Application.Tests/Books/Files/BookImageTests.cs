using Vora.Application.Books.Files;

namespace Vora.Application.Tests.Books.Files;

public class BookImageTests
{
    [Fact]
    public void Reads_a_picture_size()
    {
        var image = BookImage.Read(TestPictures.Jpeg(60, 90));

        (image.Extension, image.MediaType, image.Width, image.Height).Should().Be((".jpg", "image/jpeg", 60, 90));
    }

    [Fact]
    public void Refuses_a_picture_with_too_many_pixels()
    {
        var read = () => BookImage.Read(TestPictures.PngClaiming(60_000, 60_000));

        read.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.TooLarge);
    }

    [Fact]
    public void Refuses_what_is_not_a_picture()
    {
        var text = () => BookImage.Read("hello there"u8.ToArray());
        var cutShort = () => BookImage.Read(TestPictures.Jpeg()[..8]);

        text.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Unsupported);
        cutShort.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Damaged);
    }
}
