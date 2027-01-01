using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading.Documents;
using Vora.Application.Tests.Books.Files;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Reading;

public class TvPictureTests
{
    private static byte[] Draw(int width, int height, Rgba32 color, Action<Image<Rgba32>, Stream> save)
    {
        using var image = new Image<Rgba32>(width, height, color);
        using var output = new MemoryStream();
        save(image, output);
        return output.ToArray();
    }

    [Fact]
    public void A_picture_a_tv_can_draw_is_sent_as_it_is()
    {
        var picture = TestPictures.Jpeg(60, 90);

        TvPicture.Fit(picture, null).Content.Should().BeSameAs(picture);
    }

    [Theory]
    [InlineData(null, 2048, 1024)]
    [InlineData(500, 500, 250)]
    [InlineData(9000, 2048, 1024)]
    public void A_large_picture_is_made_to_fit(int? side, int width, int height)
    {
        var fitted = TvPicture.Fit(Draw(3000, 1500, new Rgba32(10, 20, 30), (image, output) => image.SaveAsPng(output)), side);

        fitted.ContentType.Should().Be("image/jpeg");
        var info = Image.Identify(fitted.Content);
        (info.Width, info.Height).Should().Be((width, height));
    }

    [Theory]
    [InlineData(255, "image/jpeg")]
    [InlineData(0, "image/png")]
    public void Other_formats_become_jpeg_or_png_when_see_through(byte alpha, string type)
    {
        var fitted = TvPicture.Fit(Draw(50, 40, new Rgba32(10, 20, 30, alpha), (image, output) => image.SaveAsWebp(output, new SixLabors.ImageSharp.Formats.Webp.WebpEncoder { FileFormat = SixLabors.ImageSharp.Formats.Webp.WebpFileFormatType.Lossless })), null);

        fitted.ContentType.Should().Be(type);
        Image.Identify(fitted.Content).Width.Should().Be(50);
    }

    [Fact]
    public void A_damaged_picture_is_refused()
    {
        var cut = Draw(3000, 1500, new Rgba32(10, 20, 30), (image, output) => image.SaveAsPng(output))[..60];

        FluentActions.Invoking(() => TvPicture.Fit(cut, null)).Should().Throw<BookFileException>();
    }
}
