using System.Diagnostics;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;
using Vora.Transcoding;
using static Vora.Infrastructure.Tests.Transcoding.TranscodeArgumentScenarios;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class WindowsQuickSyncFileTests : IDisposable
{
    private const string SkipReason = "Needs Windows with an Intel GPU and jellyfin-ffmpeg on PATH.";
    private const string MasteringDisplay = "hdr10=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1):max-cll=1000,400";

    private static readonly Lazy<HardwareAccelerator?> Intel = new(FindIntel);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-qsv-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');

    public WindowsQuickSyncFileTests()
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

    private static HardwareAccelerator? FindIntel()
    {
        if (!OperatingSystem.IsWindows() || !FfmpegTool.IsJellyfinBuild()) return null;
        return DxgiAdapters.Discover().FirstOrDefault(adapter => adapter.Vendor == GpuVendor.Intel) is { } adapter
            ? new HardwareAccelerator(HardwareAccelerationType.QuickSync, adapter.Id, adapter.Vendor, EncodesHdr: true)
            : null;
    }

    private static HardwareAccelerator RequireIntel()
    {
        Assert.SkipWhen(Intel.Value is null, SkipReason);
        return Intel.Value ?? throw new InvalidOperationException(SkipReason);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> SdrSourceAsync()
    {
        var source = $"{_root}/sdr.mkv";
        await FfmpegTool.RunAsync(Ct, "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25", "-f", "lavfi", "-i", "sine=frequency=440",
            "-t", "9", "-c:v", "libx264", "-preset", "ultrafast", "-g", "25", "-c:a", "aac", source);
        return source;
    }

    private async Task<string> HdrSourceAsync()
    {
        var source = $"{_root}/hdr.mkv";
        await FfmpegTool.RunAsync(Ct, "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25", "-f", "lavfi", "-i", "sine=frequency=440",
            "-t", "9", "-vf", "format=yuv420p,zscale=pin=bt709:tin=bt709:min=bt709:rin=tv:p=bt2020:t=smpte2084:m=bt2020nc:r=tv:npl=100,format=yuv420p10le",
            "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", $"keyint=25:log-level=error:{MasteringDisplay}",
            "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-c:a", "aac", source);
        return source;
    }

    private async Task<string> TranscodeAsync(string source, PlaybackDecisionVM decision, HardwareAccelerator? gpu, string name)
    {
        var hardware = gpu is null ? null : EncodeOn(gpu);
        var arguments = FFmpegTranscodeService.BuildFFmpegArguments(source, $"{_root}/{name}_%d.ts", $"{_root}/{name}.m3u8",
            decision, new ServerSetting(), hardware, SegmentLaunch.Uniform(0), JellyfinHost);
        await FfmpegTool.RunAsync(Ct, [.. arguments]);
        return $"{_root}/{name}_1.ts";
    }

    private static async Task<string> ProbeAsync(string file)
    {
        var startInfo = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,height,pix_fmt,color_transfer,profile", "-of", "csv=p=0", file })
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("ffprobe did not start");
        var output = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
    }

    private static async Task<double> MeanLumaAsync(string video)
    {
        var frame = await FfmpegTool.RunAsync(Ct, "-i", video, "-vf", "select='eq(n,10)',scale=64:36:flags=area,format=gray", "-frames:v", "1", "-f", "rawvideo", "-");
        frame.Should().NotBeEmpty();
        return frame.Average(value => (double)value);
    }

    [Fact]
    public async Task An_sdr_film_is_scaled_and_encoded_on_the_intel_gpu()
    {
        var intel = RequireIntel();

        var segment = await TranscodeAsync(await SdrSourceAsync(), Transcode(outputHeight: 720, bandwidthKbps: 4000), intel, "sdr");

        (await ProbeAsync(segment)).Should().StartWith("h264,").And.Contain(",720,yuv420p");
    }

    [Fact]
    public async Task Hdr_is_tone_mapped_on_the_intel_gpu_as_bright_as_the_cpu_does_it()
    {
        var intel = RequireIntel();
        var source = await HdrSourceAsync();

        var gpu = await TranscodeAsync(source, Transcode(hdr: "HDR10", outputHeight: 1080), intel, "qsv");
        var cpu = await TranscodeAsync(source, Transcode(hdr: "HDR10", outputHeight: 1080), null, "cpu");

        (await ProbeAsync(gpu)).Should().StartWith("h264,").And.Contain(",1080,yuv420p");
        (await MeanLumaAsync(gpu)).Should().BeApproximately(await MeanLumaAsync(cpu), 25);
    }

    [Fact]
    public async Task Hdr10_is_kept_as_10_bit_hevc_on_the_intel_gpu()
    {
        var intel = RequireIntel();
        var decision = Transcode(VideoCodec.Hevc, hdr: "HDR10", outputHeight: 720, bandwidthKbps: 8000);
        decision.OutputHdrType = "HDR10";

        var segment = await TranscodeAsync(await HdrSourceAsync(), decision, intel, "keep");

        (await ProbeAsync(segment)).Should().Be("hevc,Main 10,720,yuv420p10le,smpte2084");
    }

    [Fact]
    public async Task An_image_subtitle_is_burned_in_before_the_intel_gpu_encodes()
    {
        var intel = RequireIntel();
        var subtitle = $"{_root}/subs.sup";
        await File.WriteAllBytesAsync(subtitle, PgsSubtitleFile.WhiteBox(1920, 1080, 360, 810, 1200, 200, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), startEmpty: false), Ct);
        var source = $"{_root}/black.mkv";
        await FfmpegTool.RunAsync(Ct, "-f", "lavfi", "-i", "color=black:size=1920x1080:rate=25", "-f", "lavfi", "-i", "sine=frequency=440",
            "-t", "9", "-c:v", "libx264", "-preset", "ultrafast", "-g", "25", "-c:a", "aac", source);

        var segment = await TranscodeAsync(source, Transcode(outputHeight: 720, burnIn: true, externalSubtitle: subtitle), intel, "burn");

        (await ProbeAsync(segment)).Should().StartWith("h264,").And.Contain(",720,");
        (await FfmpegTool.BrightPixelsAsync(segment, 50, Ct)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task The_marker_scan_and_thumbnails_decode_on_the_intel_gpu()
    {
        var intel = RequireIntel();
        var source = await HdrSourceAsync();

        await FfmpegTool.RunAsync(Ct, [.. HardwareArguments.InitAndDecode(intel, keepFramesOnGpu: true), "-i", source,
            "-vf", $"{HardwareArguments.DownloadScaled(intel, 360)},blackdetect=d=0.5:pix_th=0.10", "-f", "null", "-"]);
        await FfmpegTool.RunAsync(Ct, [.. HardwareArguments.InitAndDecode(intel, keepFramesOnGpu: false), "-skip_frame", "nokey", "-i", source,
            "-vf", "fps=1/2,scale=320:-2,tile=2x2", "-frames:v", "1", $"{_root}/sprite.jpg"]);

        File.Exists($"{_root}/sprite.jpg").Should().BeTrue();
    }

    [Fact]
    public async Task Live_tv_and_recordings_encode_on_the_intel_gpu()
    {
        var intel = RequireIntel();
        var source = await SdrSourceAsync();
        var live = TimeshiftVideoArgumentsBuilder.Build(new LiveVideoEncode(41, 720, Deinterlace: true), intel);

        await FfmpegTool.RunAsync(Ct, [.. live.BeforeInput, "-i", source, "-t", "4", .. live.Video, "-an", "-f", "mpegts", $"{_root}/live.ts"]);
        await FfmpegTool.RunAsync(Ct, [.. DvrPostProcessingWorker.BuildFfmpegArgs(source, $"{_root}/recording.mp4", new ServerSetting(), intel)]);

        (await ProbeAsync($"{_root}/live.ts")).Should().StartWith("h264,High,720,");
        (await ProbeAsync($"{_root}/recording.mp4")).Should().StartWith("hevc,");
    }

    [Fact]
    public async Task The_hardware_tests_pass_on_the_intel_gpu()
    {
        var intel = RequireIntel();

        (await ProbeOutcome.RunFfmpegAsync(new HardwareProbe(HardwareAccelerationType.QuickSync, intel.Device).Arguments(), Ct)).Success.Should().BeTrue();
        (await ProbeOutcome.RunFfmpegAsync(new HardwareProbe(HardwareAccelerationType.QuickSync, intel.Device, Hdr10Bit: true).Arguments(), Ct)).Success.Should().BeTrue();
    }
}
