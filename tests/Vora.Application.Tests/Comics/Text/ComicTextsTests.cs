using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Text;
using Vora.Application.ModelFiles;
using Vora.Application.Settings;
using Vora.Domain.Entities.Comics;

namespace Vora.Application.Tests.Comics.Text;

public sealed class ComicTextsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-text-").FullName;
    private readonly IComicLetterReader _letters = Substitute.For<IComicLetterReader>();
    private readonly string _comic;
    private readonly IModelPacks _packs = Substitute.For<IModelPacks>();
    private readonly ComicReader _reader;
    private readonly ComicTextStore _store;
    private readonly ComicTexts _texts;

    public ComicTextsTests()
    {
        _comic = Path.Combine(_root, "a.cbz");
        File.WriteAllBytes(_comic, TestComics.Zip(("1.png", White(300, 400)), ("2.png", White(300, 1200))));
        _reader = new ComicReader(NewCache("cache"), Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());
        _store = new ComicTextStore(Options.Create(new StoragePathsOptions { ReadAlong = Path.Combine(_root, "readalong") }));
        _texts = new ComicTexts(_reader, _letters, new ComicTextModelFolder(_packs), _store, NullLogger<ComicTexts>.Instance);
    }

    private ComicPageCache NewCache(string name) => new(Path.Combine(_root, name), 100_000_000, NullLogger<ComicPageCache>.Instance);

    private static byte[] White(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(255, 255, 255));
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        return png.ToArray();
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
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns([new ComicTextLine(new ComicPanel(0.2, 0.2, 0.5, 0.05), "GOOD MORNING", 0.99)]);

        var first = await _texts.FindAsync(_comic, 0, token);
        var second = await _texts.FindAsync(_comic, 0, token);

        first.Regions.Should().ContainSingle().Which.Text.Should().Be("GOOD MORNING");
        first.IsNew.Should().BeTrue();
        second.IsNew.Should().BeFalse();
        second.Regions.Should().Equal(first.Regions);
        await _letters.Received(1).ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_long_strip_is_read_in_parts_and_each_line_once()
    {
        var heights = new List<int>();
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var height = Image.Identify(call.Arg<byte[]>()).Height;
            heights.Add(height);
            return [new ComicTextLine(new ComicPanel(0.2, 0.5, 0.5, 20.0 / height), $"PART {(char)('A' + heights.Count - 1)}", 0.99),
                new ComicTextLine(new ComicPanel(0.2, 1 - 30.0 / height, 0.5, 20.0 / height), "AGAIN", 0.99)];
        });

        var found = (await _texts.FindAsync(_comic, 1, TestContext.Current.CancellationToken)).Regions;

        heights.Should().Equal(375, 450, 450, 375);
        found.OrderBy(region => region.Place.Top).Select(region => region.Text).Should().Equal("PART A", "PART B", "PART C", "PART D", "AGAIN");
        found.Should().OnlyContain(region => region.Place.Bottom <= 1);
    }

    [Fact]
    public async Task Text_read_ahead_is_there_for_whoever_reads_the_page_even_after_the_file_is_renamed()
    {
        var token = TestContext.Current.CancellationToken;
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns([new ComicTextLine(new ComicPanel(0.2, 0.2, 0.5, 0.05), "GOOD MORNING", 0.99)]);
        var ahead = new ComicReader(NewCache("ahead"), Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());

        await _texts.ReadAheadAsync(_comic, 0, ahead, token);
        await _texts.ReadAheadAsync(_comic, 0, ahead, token);
        var renamed = Path.Combine(_root, "b.cbz");
        File.Move(_comic, renamed);
        var found = await _texts.FindAsync(renamed, 0, token);

        found.IsNew.Should().BeFalse();
        found.Regions.Should().ContainSingle().Which.Text.Should().Be("GOOD MORNING");
        await _letters.Received(1).ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), true, Arg.Any<CancellationToken>());
        Directory.Exists(Path.Combine(_root, "cache")).Should().BeFalse();
        var progress = await _texts.GetProgressAsync(renamed, await _reader.GetPagesAsync(renamed, token), token);
        (progress.PagesRead, progress.Pages).Should().Be((1, 2));
    }

    [Fact]
    public async Task A_changed_file_is_read_again()
    {
        var token = TestContext.Current.CancellationToken;
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns([]);
        await _texts.FindAsync(_comic, 0, token);

        File.WriteAllBytes(_comic, TestComics.Zip(("1.png", White(310, 400))));

        (await _texts.FindAsync(_comic, 0, token)).IsNew.Should().BeTrue();
    }

    [Fact]
    public void Text_is_offered_once_its_files_are_there()
    {
        _packs.IsReady(ComicTextModelFolder.Pack).Returns(false, true);

        _texts.AreOffered.Should().BeFalse();
        _texts.AreOffered.Should().BeTrue();
    }
}
