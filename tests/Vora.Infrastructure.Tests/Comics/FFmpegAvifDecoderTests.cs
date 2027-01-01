using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Books.Files;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Tests.Comics;
using Vora.Infrastructure.Comics;
using Vora.Infrastructure.Tests.Transcoding;

namespace Vora.Infrastructure.Tests.Comics;

public sealed class FFmpegAvifDecoderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-avif-").FullName;
    private readonly FFmpegAvifDecoder _decoder = new(NullLogger<FFmpegAvifDecoder>.Instance);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    public static TheoryData<byte[], int, int, string> Pages() => new()
    {
        { TestAvifs.Mark, 30, 45, "GRGB" },
        { TestAvifs.TurnedLeft, 45, 30, "RBGG" },
        { TestAvifs.UpsideDown, 30, 45, "BGRG" },
        { TestAvifs.TurnedRight, 45, 30, "GGBR" },
        { TestAvifs.FlippedUpsideDown, 30, 45, "GBGR" },
        { TestAvifs.FlippedSideways, 30, 45, "RGBG" },
        { TestAvifs.TurnedAndFlipped, 45, 30, "GGRB" }
    };

    [Theory]
    [MemberData(nameof(Pages), DisableDiscoveryEnumeration = true)]
    public async Task Avif_pages_are_drawn_the_way_browsers_draw_them(byte[] picture, int width, int height, string corners)
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var path = Path.Combine(_folder, "a.cbz");
        using (var zip = await ZipFile.OpenAsync(path, ZipArchiveMode.Create, Token))
        {
            await using var entry = await zip.CreateEntry("1.avif").OpenAsync(Token);
            await entry.WriteAsync(picture, Token);
        }
        var reader = new ComicReader(new ComicPageCache(Path.Combine(_folder, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance), Substitute.For<IPdfPages>(), _decoder);

        using var page = (await reader.GetPageAsync(path, 0, 240, jpegOnly: true, Token))!;

        page.MediaType.Should().Be("image/jpeg");
        using var image = await Image.LoadAsync<Rgb24>(page.Content, Token);
        image.Size.Should().Be(new Size(width, height));
        string.Concat(Letter(image[1, 1]), Letter(image[width - 2, 1]), Letter(image[1, height - 2]), Letter(image[width - 2, height - 2])).Should().Be(corners);
    }

    [Fact]
    public async Task A_broken_or_too_large_picture_is_refused()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);

        await ((Func<Task>)(() => _decoder.ToPngAsync(TestAvifs.Mark[..200], 1_000_000, Token))).Should().ThrowAsync<BookFileException>();
        await ((Func<Task>)(() => _decoder.ToPngAsync(TestAvifs.Mark, 100, Token))).Should().ThrowAsync<BookFileException>();
    }

    private static char Letter(Rgb24 color) => color.R > 150 ? 'R' : color.G > 150 ? 'G' : 'B';
}
