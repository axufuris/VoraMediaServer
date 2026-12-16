using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Streaming;
using Vora.Infrastructure.Analysis;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class HevcSampleEntryFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-hevc-sample-entry-" + Guid.NewGuid().ToString("N"));

    public HevcSampleEntryFileTests()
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

    private async Task<string> HevcTrailerAsync(string name, string? tag, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_root, name);
        var arguments = new List<string>
        {
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24:duration=2",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
            "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", "-pix_fmt", "yuv420p", "-c:a", "aac",
        };
        if (tag is not null) arguments.AddRange(["-tag:v", tag]);
        arguments.Add(path);
        await FfmpegTool.RunAsync(cancellationToken, [.. arguments]);
        return path;
    }

    [Theory]
    [InlineData("trailer-hev1.mp4", "hev1", "hev1")]
    [InlineData("trailer-hvc1.mp4", "hvc1", "hvc1")]
    [InlineData("trailer.mkv", null, "")]
    public async Task The_scan_and_the_play_time_probe_store_the_mark_the_file_carries(string name, string? tag, string stored)
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await HevcTrailerAsync(name, tag, cancellationToken);
        var analyzer = new FFmpegAnalyzerService(NullLogger<FFmpegAnalyzerService>.Instance);

        var analysis = await analyzer.AnalyzeFileAsync(source, cancellationToken);
        var facts = await analyzer.ReadVideoStreamsAsync(source, cancellationToken);

        var video = analysis.VideoTracks.Should().ContainSingle().Subject;
        video.Codec.Should().Be("hevc");
        video.CodecTag.Should().Be(stored);
        (facts.Should().ContainSingle().Subject.CodecTag ?? string.Empty).Should().Be(stored);
    }

    [Fact]
    public async Task Hevc_marked_hev1_reaches_an_Apple_player_marked_hvc1_once_copied_through_the_stream()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await HevcTrailerAsync("trailer-hev1.mp4", "hev1", cancellationToken);
        var segment = Path.Combine(_root, "segment_0.ts");
        await FfmpegTool.RunAsync(cancellationToken, "-i", source, "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", "-f", "mpegts", segment);
        var work = Directory.CreateDirectory(Path.Combine(_root, "fmp4")).FullName;

        await FfmpegTool.RunAsync(cancellationToken, [.. FragmentedMp4Segments.Arguments(segment, work, audioIsAac: true)]);

        (await ProbeTagAsync(Path.Combine(work, "init.mp4"), cancellationToken)).Should().Be("hvc1");
        (await ProbeTagAsync(source, cancellationToken)).Should().Be("hev1");
    }

    private static async Task<string> ProbeTagAsync(string path, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_tag_string", "-of", "default=noprint_wrappers=1:nokey=1", path })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffprobe did not start.");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return output.Trim();
    }
}
