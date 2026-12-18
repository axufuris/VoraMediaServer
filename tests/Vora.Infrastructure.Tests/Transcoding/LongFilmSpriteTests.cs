using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Thumbnails;
using Vora.Infrastructure.Thumbnails;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class LongFilmSpriteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-long-sprite-" + Guid.NewGuid().ToString("N"));

    public LongFilmSpriteTests()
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

    [Theory]
    [InlineData(500, 10, 320, 180, 10)]
    [InlineData(910, 10, 320, 180, 10)]
    [InlineData(960, 10, 320, 180, 11)]
    [InlineData(2160, 10, 320, 180, 24)]
    [InlineData(2160, 10, 160, 90, 12)]
    public void A_sprite_gets_more_columns_only_when_its_rows_would_pass_the_WebP_limit(int tiles, int columns, int width, int height, int expected)
    {
        var fitted = FFmpegVideoThumbnailGeneratorService.ColumnsWithinWebpLimit(tiles, columns, width, height);

        fitted.Should().Be(expected);
        ((int)Math.Ceiling(tiles / (double)fitted) * height).Should().BeLessThanOrEqualTo(FFmpegVideoThumbnailGeneratorService.WebpMaxSide);
    }

    [Fact]
    public void Thumbnails_that_cannot_fit_one_sprite_are_refused_with_a_reason()
    {
        var refuse = () => FFmpegVideoThumbnailGeneratorService.ColumnsWithinWebpLimit(5000, 10, 320, 180);

        refuse.Should().Throw<InvalidOperationException>().WithMessage("*do not fit one WebP sprite*");
    }

    [Fact]
    public async Task A_film_longer_than_two_and_a_half_hours_gets_its_thumbnails()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var film = Path.Combine(_root, "film.mkv");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=64x36:rate=1:duration=9600",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "10", "-pix_fmt", "yuv420p", film);
        var sprite = Path.Combine(_root, "sprite.webp");
        var generator = new FFmpegVideoThumbnailGeneratorService(NullLogger<FFmpegVideoThumbnailGeneratorService>.Instance);

        var result = await generator.GenerateAsync(
            new VideoThumbnailGenerationParameters { InputPath = film, IntervalSeconds = 10, Width = 320, Height = 180, JpegQuality = 5, SpriteColumns = 10 },
            sprite,
            Path.Combine(_root, "thumbnails.vtt"),
            cancellationToken);

        result.SpriteCount.Should().BeInRange(960, 961);
        result.SpriteColumns.Should().Be(11);
        (result.SpriteRows * 180).Should().BeLessThanOrEqualTo(FFmpegVideoThumbnailGeneratorService.WebpMaxSide);
        var pixels = await FfmpegTool.RunAsync(cancellationToken, "-i", sprite, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "gray", "-");
        pixels.Should().HaveCount(11 * 320 * result.SpriteRows * 180);
        var last = result.SpriteCount - 1;
        var lastCue = File.ReadAllLines(Path.Combine(_root, "thumbnails.vtt")).Last(line => line.Contains("#xywh=", StringComparison.Ordinal));
        lastCue.Should().EndWith($"#xywh={last % 11 * 320},{last / 11 * 180},320,180");
    }
}
