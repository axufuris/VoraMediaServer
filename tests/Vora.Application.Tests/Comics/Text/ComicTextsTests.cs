using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Text;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Tests.Comics.Text;

public sealed class ComicTextsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-text-").FullName;
    private readonly IComicLetterReader _letters = Substitute.For<IComicLetterReader>();
    private readonly string _comic;
    private readonly ComicTexts _texts;

    public ComicTextsTests()
    {
        using var image = new Image<Rgb24>(300, 400, new Rgb24(255, 255, 255));
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        _comic = Path.Combine(_root, "a.cbz");
        File.WriteAllBytes(_comic, TestComics.Zip(("1.png", png.ToArray())));
        var cache = new ComicPageCache(Path.Combine(_root, "cache"), 100_000_000, NullLogger<ComicPageCache>.Instance);
        var reader = new ComicReader(cache, Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());
        _texts = new ComicTexts(reader, _letters, new ComicTextModelFolder(Path.Combine(_root, "models")), cache, NullLogger<ComicTexts>.Instance);
    }

    public void Dispose()
    {
        _texts.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task A_page_is_read_once()
    {
        var token = TestContext.Current.CancellationToken;
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<CancellationToken>())
            .Returns([new ComicTextLine(new ComicPanel(0.2, 0.2, 0.5, 0.05), "GOOD MORNING", 0.99)]);

        var first = await _texts.FindAsync(_comic, 0, token);
        var second = await _texts.FindAsync(_comic, 0, token);

        first.Should().ContainSingle().Which.Text.Should().Be("GOOD MORNING");
        second.Should().Equal(first);
        await _letters.Received(1).ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Text_is_offered_once_every_model_file_is_there()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "models")).FullName;
        File.WriteAllText(Path.Combine(folder, "finder.onnx"), "");
        File.WriteAllText(Path.Combine(folder, "reader.onnx"), "");
        _texts.AreOffered.Should().BeFalse();

        File.WriteAllText(Path.Combine(folder, "letters.yml"), "");
        _texts.AreOffered.Should().BeTrue();
    }
}
