using System.Diagnostics;
using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Streaming;
using Vora.Transcoding;
using Xunit;

namespace Vora.Application.Tests.Streaming;

public class FragmentedMp4SegmentsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vora-fmp4-" + Guid.NewGuid().ToString("N"));

    public FragmentedMp4SegmentsTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task A_finished_HEVC_segment_becomes_an_hvc1_init_segment_and_a_media_segment()
    {
        var id = Guid.NewGuid();
        var transportStream = Path.Combine(_directory, $"{id}_2.ts");
        Assert.SkipUnless(await EncodeHevcTransportStreamAsync(transportStream), "ffmpeg with libx265 is not available.");

        var log = new CollectingLogger();
        var packaged = await FragmentedMp4Segments.EnsureAsync(_directory, id, 2, log, CancellationToken.None);

        packaged.Should().BeTrue(string.Join(" | ", log.Messages));
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.InitFileName(id))).Should().BeTrue();
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.SegmentFileName(id, 2))).Should().BeTrue();
        Directory.EnumerateDirectories(_directory).Should().BeEmpty("the work folder is removed");

        var joined = await JoinedWithInitAsync(id, 2);
        var tags = await RunAsync("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,codec_tag_string", "-of", "csv=p=0", joined);
        tags.Should().Contain("hevc,hvc1").And.Contain("aac,mp4a");
    }

    [Fact]
    public async Task Every_segment_keeps_the_times_of_its_ts_whichever_segment_the_init_segment_was_cut_from()
    {
        var id = Guid.NewGuid();
        var source = Path.Combine(_directory, "open-gop.mkv");
        Assert.SkipUnless(await EncodeHevcAsync(source, "matroska", seconds: 6, "keyint=48:min-keyint=48:bframes=4:open-gop=1:log-level=none"), "ffmpeg with libx265 is not available.");
        await RunAsync("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", source, "-map", "0:v:0", "-map", "0:a:0", "-c", "copy",
            "-f", "segment", "-segment_format", "mpegts", "-segment_times", "2,4", "-segment_start_number", "0", "-reset_timestamps", "0",
            Path.Combine(_directory, $"{id}_%d.ts"));

        foreach (var segment in new[] { 1, 0, 2 })
        {
            (await FragmentedMp4Segments.EnsureAsync(_directory, id, segment, NullLogger.Instance, CancellationToken.None)).Should().BeTrue();
        }

        foreach (var segment in new[] { 0, 1, 2 })
        {
            var joined = await JoinedWithInitAsync(id, segment);
            var transportStream = Path.Combine(_directory, $"{id}_{segment}.ts");
            foreach (var stream in new[] { "v:0", "a:0" })
            {
                (await PresentationTimesAsync(joined, stream)).Should().Equal(await PresentationTimesAsync(transportStream, stream), (packaged, original) => Math.Abs(packaged - original) < 0.001,
                    $"segment {segment} ({stream}) plays at the times of its .ts, though the init segment came from segment 1, which starts on an open-GOP keyframe with leading pictures");
            }
        }
    }

    [Fact]
    public async Task A_stream_that_keeps_Dolby_Vision_gets_an_init_segment_FFmpeg_reads_as_Dolby_Vision()
    {
        var id = Guid.NewGuid();
        Assert.SkipUnless(await EncodeHevcTransportStreamAsync(Path.Combine(_directory, $"{id}_0.ts")), "ffmpeg with libx265 is not available.");

        var packaged = await FragmentedMp4Segments.EnsureAsync(_directory, id, 0, new FragmentedMp4Packaging(new DolbyVisionConfiguration(8, 6, 1)), NullLogger.Instance, CancellationToken.None);

        packaged.Should().BeTrue();
        var joined = await JoinedWithInitAsync(id, 0);
        var record = await RunAsync("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=codec_tag_string:stream_side_data=dv_profile,dv_level,dv_bl_signal_compatibility_id,el_present_flag", "-of", "default=nw=1", joined);
        record.Should().Contain("codec_tag_string=hvc1").And.Contain("dv_profile=8").And.Contain("dv_level=6")
            .And.Contain("dv_bl_signal_compatibility_id=1").And.Contain("el_present_flag=0");
        (await RunAsync("ffmpeg", "-v", "error", "-i", joined, "-f", "null", "-")).Should().BeEmpty("the patched init segment still decodes");
    }

    [Fact]
    public async Task A_profile_7_segment_goes_out_as_profile_8_1_without_its_enhancement_layer_at_the_same_times()
    {
        Assert.SkipUnless(await ProfileSevenConversion.ToolRunsAsync(), "dovi_tool is not available.");
        var id = Guid.NewGuid();
        var transportStream = Path.Combine(_directory, $"{id}_1.ts");
        Assert.SkipUnless(await ProfileSevenTransportStreamAsync(transportStream), "ffmpeg is not available.");

        var packaging = new FragmentedMp4Packaging(ProfileSevenConversion.Delivered(new DolbyVisionConfiguration(7, 6, 6, EnhancementLayerPresent: true)), "aac", ConvertsProfileSeven: true);
        var log = new CollectingLogger();
        (await FragmentedMp4Segments.EnsureAsync(_directory, id, 1, packaging, log, CancellationToken.None)).Should().BeTrue(string.Join(" | ", log.Messages));
        log.Messages.Should().BeEmpty();

        var joined = await JoinedWithInitAsync(id, 1);
        var record = await RunAsync("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=codec_tag_string:stream_side_data=dv_profile,dv_bl_signal_compatibility_id,el_present_flag", "-of", "default=nw=1", joined);
        record.Should().Contain("codec_tag_string=hvc1").And.Contain("dv_profile=8").And.Contain("dv_bl_signal_compatibility_id=1").And.Contain("el_present_flag=0");
        (await RunAsync("ffmpeg", "-v", "error", "-i", joined, "-f", "null", "-")).Should().BeEmpty("the rewritten segment decodes");
        foreach (var stream in new[] { "v:0", "a:0" })
        {
            (await PresentationTimesAsync(joined, stream)).Should().Equal(await PresentationTimesAsync(transportStream, stream), (packaged, original) => Math.Abs(packaged - original) < 0.001);
        }

        var video = Path.Combine(_directory, "converted.hevc");
        var rpus = Path.Combine(_directory, "converted.rpu");
        await RunAsync("ffmpeg", "-v", "error", "-y", "-i", joined, "-map", "0:v:0", "-c", "copy", "-bsf:v", "hevc_mp4toannexb", "-f", "hevc", video);
        var types = DolbyVisionRpus.ReadRpuFile(await File.ReadAllBytesAsync(video, TestContext.Current.CancellationToken)).Select(nal => (nal[0] >> 1) & 0x3F).ToList();
        types.Count(type => type == DolbyVisionRpus.RpuNalType).Should().Be(12);
        types.Should().NotContain(DolbyVisionRpus.EnhancementLayerNalType);
        await RunAsync(ToolPaths.DoviTool, "extract-rpu", video, "-o", rpus);
        (await RunAsync(ToolPaths.DoviTool, "info", "-i", rpus, "--summary")).Should().Contain("Frames: 12").And.Contain("Profile: 8");
    }

    [Fact]
    public async Task FLAC_cut_into_NUT_segments_beside_H264_becomes_fLaC_in_fragmented_MP4_and_keeps_its_times()
    {
        var id = Guid.NewGuid();
        Assert.SkipUnless(await CutFlacIntoNutSegmentsAsync(id), "ffmpeg with libx264 and flac is not available.");

        var log = new CollectingLogger();
        (await FragmentedMp4Segments.EnsureAsync(_directory, id, 1, log, CancellationToken.None)).Should().BeTrue(string.Join(" | ", log.Messages));

        var joined = await JoinedWithInitAsync(id, 1);
        var tags = await RunAsync("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,codec_tag_string", "-of", "csv=p=0", joined);
        tags.Should().Contain("h264,avc1").And.Contain("flac,fLaC").And.NotContain("hvc1");
        (await PresentationTimesAsync(joined, "a:0")).First().Should().BeApproximately(2.0, 0.1);
        (await PresentationTimesAsync(joined, "v:0")).First().Should().BeApproximately(2.0, 0.1);
        (await RunAsync("ffmpeg", "-v", "error", "-i", joined, "-f", "null", "-")).Should().BeEmpty("the segment decodes");
    }

    [Fact]
    public async Task The_init_segment_is_cut_from_the_first_segment_the_encoder_has_written()
    {
        var id = Guid.NewGuid();
        Assert.SkipUnless(await EncodeHevcTransportStreamAsync(Path.Combine(_directory, $"{id}_5.ts")), "ffmpeg with libx265 is not available.");
        File.Copy(Path.Combine(_directory, $"{id}_5.ts"), Path.Combine(_directory, $"{id}_7.ts"));
        var transcoder = Substitute.For<ITranscodeService>();
        transcoder.EnsureSegmentAvailableAsync(id, 5, Arg.Any<CancellationToken>()).Returns(SegmentAvailability.Ready);
        transcoder.PackagingOf(id).Returns(FragmentedMp4Packaging.Plain);

        var built = await FragmentedMp4Segments.EnsureInitAsync(_directory, id, transcoder, NullLogger.Instance, CancellationToken.None);

        built.Should().BeTrue();
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.InitFileName(id))).Should().BeTrue();
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.SegmentFileName(id, 5))).Should().BeTrue();
        await transcoder.DidNotReceive().EnsureSegmentAvailableAsync(id, 7, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void The_first_written_segment_is_the_lowest_numbered_ts_file_of_the_stream()
    {
        var id = Guid.NewGuid();
        foreach (var name in new[] { $"{id}_12.ts", $"{id}_3.ts", $"{id}_1.ts.tmp", $"{id}_0.m4s", $"{id}_init.mp4", $"{Guid.NewGuid()}_0.ts" })
        {
            File.WriteAllBytes(Path.Combine(_directory, name), []);
        }

        FragmentedMp4Segments.FirstWrittenSegment(_directory, id).Should().Be(3);
        FragmentedMp4Segments.FirstWrittenSegment(_directory, Guid.NewGuid()).Should().BeNull();
    }

    [Fact]
    public async Task A_segment_that_is_not_on_disk_is_not_packaged()
    {
        var packaged = await FragmentedMp4Segments.EnsureAsync(_directory, Guid.NewGuid(), 0, NullLogger.Instance, CancellationToken.None);

        packaged.Should().BeFalse();
    }

    private sealed class CollectingLogger : ILogger
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private async Task<string> JoinedWithInitAsync(Guid id, int segment)
    {
        var joined = Path.Combine(_directory, $"joined_{segment}.mp4");
        await using var output = File.Create(joined);
        foreach (var part in new[] { FragmentedMp4Segments.InitFileName(id), FragmentedMp4Segments.SegmentFileName(id, segment) })
        {
            await using var input = File.OpenRead(Path.Combine(_directory, part));
            await input.CopyToAsync(output);
        }
        return joined;
    }

    private static async Task<List<double>> PresentationTimesAsync(string path, string stream)
    {
        var output = await RunAsync("ffprobe", "-v", "error", "-select_streams", stream, "-show_entries", "packet=pts_time", "-of", "csv=p=0", path);
        return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => double.Parse(line.TrimEnd(','), CultureInfo.InvariantCulture))
            .Order()
            .ToList();
    }

    private async Task<bool> ProfileSevenTransportStreamAsync(string path)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Streaming", "Fixtures");
        var source = Path.Combine(_directory, "profile7.mp4");
        await File.WriteAllBytesAsync(source, [.. await File.ReadAllBytesAsync(Path.Combine(fixtures, "profile7-init.mp4")), .. await File.ReadAllBytesAsync(Path.Combine(fixtures, "profile7-segment.m4s"))]);
        try
        {
            await RunAsync("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", source, "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", "-f", "mpegts", path);
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<bool> CutFlacIntoNutSegmentsAsync(Guid id)
    {
        try
        {
            await RunAsync("ffmpeg", "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc=size=320x180:rate=24:duration=4",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=4",
                "-c:v", "libx264", "-preset", "ultrafast", "-g", "24", "-c:a", "flac",
                "-f", "segment", "-segment_format", "nut", "-segment_times", "2", "-reset_timestamps", "0",
                Path.Combine(_directory, $"{id}_%d.ts"));
            var second = Path.Combine(_directory, $"{id}_1.ts");
            return File.Exists(second) && new FileInfo(second).Length > 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static Task<bool> EncodeHevcTransportStreamAsync(string path) =>
        EncodeHevcAsync(path, "mpegts", seconds: 2, "keyint=24:log-level=none");

    private static async Task<bool> EncodeHevcAsync(string path, string format, int seconds, string x265Parameters)
    {
        try
        {
            var output = await RunAsync("ffmpeg", "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", $"testsrc=size=320x180:rate=24:duration={seconds}",
                "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}",
                "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-x265-params", x265Parameters,
                "-c:a", "aac", "-f", format, path);
            return File.Exists(path) && new FileInfo(path).Length > 0 && !output.Contains("Unknown encoder");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<string> RunAsync(string fileName, params string[] arguments)
    {
        var info = new ProcessStartInfo { FileName = fileName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"{fileName} did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return await output + await error;
    }
}
