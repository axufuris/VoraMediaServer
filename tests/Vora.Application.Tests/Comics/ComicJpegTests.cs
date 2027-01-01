using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute.ExceptionExtensions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Books.Files;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Tests.Books.Files;

namespace Vora.Application.Tests.Comics;

public sealed class ComicJpegTests : IDisposable
{
    private static readonly byte[] JpegXl = [0xFF, 0x0A, .. new byte[40]];

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-comics-").FullName;
    private readonly IAvifDecoder _avif = Substitute.For<IAvifDecoder>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ComicJpegTests() => _avif.ToPngAsync(Arg.Any<byte[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Png(30, 45));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ComicReader Reader() =>
        new(new ComicPageCache(Path.Combine(_folder, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance), Substitute.For<IPdfPages>(), _avif);

    private string Comic(byte[] page)
    {
        var path = Path.Combine(_folder, "a.cbz");
        File.WriteAllBytes(path, TestComics.Zip(("1.avif", page)));
        return path;
    }

    private static byte[] Png(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height);
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    [Theory]
    [InlineData(240, false)]
    [InlineData(240, true)]
    [InlineData(null, true)]
    public async Task An_avif_page_is_drawn_once_as_jpeg(int? width, bool jpegOnly)
    {
        var path = Comic(TestAvifs.TurnedLeft);
        var reader = Reader();

        using var first = await reader.GetCoverAsync(path, width, jpegOnly, Token);
        using var second = (await reader.GetPageAsync(path, 0, width, jpegOnly, Token))!;

        first.MediaType.Should().Be("image/jpeg");
        (await Image.IdentifyAsync(first.Content, Token)).Size.Should().Be(new Size(45, 30));
        second.MediaType.Should().Be("image/jpeg");
        await _avif.Received(1).ToPngAsync(Arg.Any<byte[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_avif_page_without_a_width_is_sent_as_it_is()
    {
        using var page = (await Reader().GetPageAsync(Comic(TestAvifs.Mark), 0, cancellationToken: Token))!;

        page.MediaType.Should().Be("image/avif");
        await _avif.DidNotReceiveWithAnyArgs().ToPngAsync(default!, default, default);
    }

    [Fact]
    public async Task Avif_pages_are_measured()
    {
        var reader = Reader();

        (await reader.GetPagesAsync(Comic(TestAvifs.Mark), Token))[0].Should().BeEquivalentTo(new { Width = 30, Height = 45 });
        (await reader.GetPagesAsync(Comic(TestAvifs.TurnedLeft), Token))[0].Should().BeEquivalentTo(new { Width = 45, Height = 30 });
        (await reader.GetPagesAsync(Comic(TestAvifs.Tiles), Token))[0].Should().BeEquivalentTo(new { Width = 128, Height = 64 });
    }

    public static TheoryData<byte[], string> PagesVoraCannotDraw() => new() { { JpegXl, "image/jxl" }, { TestAvifs.Tiles, "image/avif" } };

    [Theory]
    [MemberData(nameof(PagesVoraCannotDraw), DisableDiscoveryEnumeration = true)]
    public async Task A_page_vora_cannot_draw_is_refused_only_when_it_must_be_jpeg(byte[] picture, string mediaType)
    {
        var path = Comic(picture);
        var reader = Reader();

        using var page = (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!;
        var forced = () => reader.GetPageAsync(path, 0, 240, jpegOnly: true, Token);

        page.MediaType.Should().Be(mediaType);
        (await forced.Should().ThrowAsync<BookFileException>()).Which.Problem.Should().Be(BookFileProblem.Unsupported);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_that_fails_or_comes_back_in_part_is_never_shown_as_jpeg(bool fails)
    {
        if (fails) _avif.ToPngAsync(Arg.Any<byte[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ThrowsAsync(new BookFileException(BookFileProblem.Damaged, "Damaged."));
        else _avif.ToPngAsync(Arg.Any<byte[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Png(15, 45));
        var path = Comic(TestAvifs.Mark);
        var reader = Reader();

        using var page = (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!;

        page.MediaType.Should().Be("image/avif");
        await ((Func<Task>)(() => reader.GetPageAsync(path, 0, 240, jpegOnly: true, Token))).Should().ThrowAsync<BookFileException>();
    }

    [Fact]
    public async Task Other_formats_become_jpeg_when_only_jpeg_will_do()
    {
        var path = Comic(Png(60, 90));
        var reader = Reader();

        using var original = (await reader.GetPageAsync(path, 0, 240, cancellationToken: Token))!;
        using var sized = (await reader.GetPageAsync(path, 0, 240, jpegOnly: true, Token))!;
        using var full = (await reader.GetPageAsync(path, 0, jpegOnly: true, cancellationToken: Token))!;
        using var untouched = (await reader.GetPageAsync(path, 0, cancellationToken: Token))!;

        original.MediaType.Should().Be("image/png");
        sized.MediaType.Should().Be("image/jpeg");
        full.MediaType.Should().Be("image/jpeg");
        untouched.MediaType.Should().Be("image/png");
    }

    [Fact]
    public async Task A_jpeg_page_is_not_made_again()
    {
        var picture = TestPictures.Jpeg();

        using var page = (await Reader().GetPageAsync(Comic(picture), 0, 240, jpegOnly: true, Token))!;

        using var content = new MemoryStream();
        await page.Content.CopyToAsync(content, Token);
        content.ToArray().Should().Equal(picture);
    }

    [Fact]
    public void Broken_avif_details_give_nothing_or_something_but_never_an_error()
    {
        for (var length = 0; length < TestAvifs.Tiles.Length; length++) AvifDetails.Read(TestAvifs.Tiles.AsSpan(0, length));
        for (var at = 0; at < TestAvifs.TurnedAndFlipped.Length; at++)
        {
            foreach (var value in (byte[])[0, 1, 0x7F, 0xFF])
            {
                var changed = TestAvifs.TurnedAndFlipped.ToArray();
                changed[at] = value;
                AvifDetails.Read(changed);
            }
        }
    }
}
