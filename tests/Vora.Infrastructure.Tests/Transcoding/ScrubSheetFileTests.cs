using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Thumbnails;
using Vora.Infrastructure.Thumbnails;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class ScrubSheetFileTests : IDisposable
{
    private const int TileWidth = 320;
    private const int TileHeight = 180;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-scrub-sheets-" + Guid.NewGuid().ToString("N"));
    private readonly FFmpegVideoThumbnailGeneratorService _generator = new(NullLogger<FFmpegVideoThumbnailGeneratorService>.Instance);

    public ScrubSheetFileTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task A_long_film_is_cut_into_sheets_that_join_back_into_the_whole_sprite()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var part = await GenerateFilmAsync(cancellationToken);
        var layout = SpriteSheets.For(part.Result.SpriteCount, part.Result.SpriteColumns, TileWidth, TileHeight);

        part.Result.SpriteCount.Should().BeInRange(720, 721);
        layout.FitsOneWebp.Should().BeTrue();
        part.Result.Sheets.Should().Be(11).And.Be(layout.Count);
        Directory.GetFiles(part.Folder).Select(Path.GetFileName).Should().BeEquivalentTo(Enumerable.Range(0, 11).Select(n => $"sheet-{n}.webp"));
        for (var sheet = 0; sheet < layout.Count; sheet++)
        {
            (await SizeOfAsync(Path.Combine(part.Folder, $"sheet-{sheet}.webp"), cancellationToken)).Should().Be((3200, layout.HeightOf(sheet)));
        }
        layout.HeightOf(10).Should().BeLessThan(7 * TileHeight);

        var whole = await _generator.StitchSheetsAsync(SheetPaths(part.Folder, layout), 76, cancellationToken);
        var wholePath = Path.Combine(_root, "whole.webp");
        await File.WriteAllBytesAsync(wholePath, whole ?? [], cancellationToken);
        (await SizeOfAsync(wholePath, cancellationToken)).Should().Be((3200, layout.Rows * TileHeight));

        var lastTile = layout.Tiles - 1;
        var inSheet = await TileAsync(Path.Combine(part.Folder, "sheet-10.webp"), lastTile % 10 * TileWidth, (lastTile / 10 - 10 * layout.RowsPerSheet) * TileHeight, cancellationToken);
        var inWhole = await TileAsync(wholePath, lastTile % 10 * TileWidth, lastTile / 10 * TileHeight, cancellationToken);
        MeanDifference(inSheet, inWhole).Should().BeLessThan(6);
    }

    [Fact]
    public async Task A_sprite_made_before_sheets_is_split_into_the_same_sheets()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var part = await GenerateFilmAsync(cancellationToken);
        var layout = SpriteSheets.For(part.Result.SpriteCount, part.Result.SpriteColumns, TileWidth, TileHeight);
        var oldFolder = Path.Combine(_root, "old");
        Directory.CreateDirectory(oldFolder);
        var sprite = Path.Combine(oldFolder, "sprite.webp");
        await File.WriteAllBytesAsync(sprite, await _generator.StitchSheetsAsync(SheetPaths(part.Folder, layout), 76, cancellationToken) ?? [], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(oldFolder, "thumbnails.vtt"), layout.WholeVtt(10), cancellationToken);

        await _generator.SplitSpriteAsync(sprite, layout, 76, oldFolder, cancellationToken);

        Directory.GetFiles(oldFolder).Select(Path.GetFileName).Should().BeEquivalentTo(Enumerable.Range(0, layout.Count).Select(n => $"sheet-{n}.webp"));
        for (var sheet = 0; sheet < layout.Count; sheet++)
        {
            (await SizeOfAsync(Path.Combine(oldFolder, $"sheet-{sheet}.webp"), cancellationToken)).Should().Be((3200, layout.HeightOf(sheet)));
        }
        var split = await TileAsync(Path.Combine(oldFolder, "sheet-5.webp"), 3 * TileWidth, 2 * TileHeight, cancellationToken);
        var made = await TileAsync(Path.Combine(part.Folder, "sheet-5.webp"), 3 * TileWidth, 2 * TileHeight, cancellationToken);
        MeanDifference(split, made).Should().BeLessThan(6);
    }

    [Fact]
    public async Task An_open_gop_film_whose_keyframes_decode_to_nothing_on_their_own_still_gets_its_sheet()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var film = Path.Combine(_root, "open-gop.mkv");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=64x36:rate=24:duration=120",
            "-c:v", "libx264", "-preset", "ultrafast", "-x264-params", "open-gop=1:keyint=18:bframes=2", "-pix_fmt", "yuv420p", film);
        var folder = Path.Combine(_root, "open-gop");
        Directory.CreateDirectory(folder);

        var result = await _generator.GenerateAsync(
            new VideoThumbnailGenerationParameters { InputPath = film, IntervalSeconds = 10, Width = 160, Height = 90, JpegQuality = 9, SpriteColumns = 10 },
            folder,
            cancellationToken);

        result.SpriteCount.Should().Be(12);
        result.Sheets.Should().Be(1);
        Directory.GetFiles(folder).Select(Path.GetFileName).Should().Equal("sheet-0.webp");
        (await SizeOfAsync(Path.Combine(folder, "sheet-0.webp"), cancellationToken)).Should().Be((1600, 180));
    }

    [Fact]
    public async Task A_sprite_that_fits_one_sheet_is_kept_as_it_is()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var folder = Path.Combine(_root, "episode");
        Directory.CreateDirectory(folder);
        var sprite = Path.Combine(folder, "sprite.webp");
        await FfmpegTool.RunAsync(cancellationToken, "-f", "lavfi", "-i", "testsrc2=size=1600x2430", "-frames:v", "1", "-c:v", "libwebp", sprite);
        var bytes = await File.ReadAllBytesAsync(sprite, cancellationToken);

        await _generator.SplitSpriteAsync(sprite, SpriteSheets.For(270, 10, 160, 90), 76, folder, cancellationToken);

        Directory.GetFiles(folder).Select(Path.GetFileName).Should().Equal("sheet-0.webp");
        (await File.ReadAllBytesAsync(Path.Combine(folder, "sheet-0.webp"), cancellationToken)).Should().Equal(bytes);
    }

    private async Task<(string Folder, VideoThumbnailGenerationResult Result)> GenerateFilmAsync(CancellationToken cancellationToken)
    {
        var film = Path.Combine(_root, "film.mkv");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=64x36:rate=1:duration=7200",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "10", "-pix_fmt", "yuv420p", film);
        var folder = Path.Combine(_root, "part");
        Directory.CreateDirectory(folder);
        var result = await _generator.GenerateAsync(
            new VideoThumbnailGenerationParameters { InputPath = film, IntervalSeconds = 10, Width = TileWidth, Height = TileHeight, JpegQuality = 9, SpriteColumns = 10 },
            folder,
            cancellationToken);
        return (folder, result);
    }

    private static List<string> SheetPaths(string folder, SpriteSheets layout) =>
        Enumerable.Range(0, layout.Count).Select(n => Path.Combine(folder, $"sheet-{n}.webp")).ToList();

    private static async Task<(int Width, int Height)> SizeOfAsync(string image, CancellationToken cancellationToken)
    {
        var row = await FfmpegTool.RunAsync(cancellationToken, "-i", image, "-frames:v", "1", "-vf", "crop=iw:2:0:0", "-f", "rawvideo", "-pix_fmt", "gray", "-");
        var column = await FfmpegTool.RunAsync(cancellationToken, "-i", image, "-frames:v", "1", "-vf", "crop=2:ih:0:0", "-f", "rawvideo", "-pix_fmt", "gray", "-");
        return (row.Length / 2, column.Length / 2);
    }

    private static Task<byte[]> TileAsync(string image, int x, int y, CancellationToken cancellationToken) =>
        FfmpegTool.RunAsync(cancellationToken, "-i", image, "-frames:v", "1", "-vf", $"crop={TileWidth}:{TileHeight}:{x}:{y}", "-f", "rawvideo", "-pix_fmt", "gray", "-");

    private static double MeanDifference(byte[] a, byte[] b)
    {
        a.Should().HaveCount(b.Length);
        return a.Zip(b, (p, q) => Math.Abs(p - q)).Average();
    }
}
