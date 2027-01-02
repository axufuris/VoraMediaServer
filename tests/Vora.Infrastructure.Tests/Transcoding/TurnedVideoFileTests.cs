using Microsoft.Extensions.Logging.Abstractions;
using Vora.Infrastructure.Analysis;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class TurnedVideoFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-turned-video-").FullName;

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
    [InlineData(0, 0)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(-90, 270)]
    public async Task The_scan_and_the_play_time_probe_read_how_a_phone_video_is_turned(int mark, int stored)
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var upright = Path.Combine(_root, "upright.mp4");
        var source = Path.Combine(_root, "IMG_0001.mov");
        await FfmpegTool.RunAsync(cancellationToken, "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24:duration=1", "-pix_fmt", "yuv420p", upright);
        await FfmpegTool.RunAsync(cancellationToken, "-display_rotation", mark.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", upright, "-c", "copy", source);
        var analyzer = new FFmpegAnalyzerService(NullLogger<FFmpegAnalyzerService>.Instance);

        var analysis = await analyzer.AnalyzeFileAsync(source, cancellationToken);
        var facts = await analyzer.ReadVideoStreamsAsync(source, cancellationToken);

        analysis.VideoTracks.Should().ContainSingle().Subject.Rotation.Should().Be(stored);
        facts.Should().ContainSingle().Subject.Rotation.Should().Be(stored);
    }
}
