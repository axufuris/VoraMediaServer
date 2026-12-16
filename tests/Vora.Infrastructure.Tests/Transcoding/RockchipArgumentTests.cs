using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;
using static Vora.Infrastructure.Tests.Transcoding.TranscodeArgumentScenarios;

namespace Vora.Infrastructure.Tests.Transcoding;

public class RockchipArgumentTests
{
    private const string Mpp = "/dev/mpp_service";
    private const string Init = "-init_hw_device rkmpp=rk -filter_hw_device rk";
    private const string Decode = "-hwaccel rkmpp -hwaccel_output_format drm_prime";
    private const string Keyframes = "-force_key_frames expr:gte(t,n_forced*4)";
    private const string Input = "-i /media/movies/Heat (1995)/Heat.mkv -map 0:0 -map 0:1 -sn";
    private const string HlsTail = " -c:a copy -f hls -hls_time 4 -hls_playlist_type vod -hls_list_size 0 -hls_flags independent_segments+temp_file -hls_segment_filename /transcode/heat_%d.ts -start_number 0 /transcode/_ffmpeg_heat.m3u8";

    private static readonly HardwareAccelerator Rockchip = new(HardwareAccelerationType.Rockchip, Mpp, GpuVendor.Rockchip);
    private static readonly GpuDevice Board = new(Mpp, "Rockchip video processor", GpuVendor.Rockchip);

    [Fact]
    public void Frames_stay_on_the_chip_from_decode_to_the_encoder()
    {
        Build(Transcode(), EncodeOn(Rockchip), PlainHost)
            .Should().Be($"{Init} {Decode} {Input} -c:v h264_rkmpp -rc_mode CQP -qp_init 23 {Keyframes} -vf scale_rkrga=format=nv12" + HlsTail);
    }

    [Fact]
    public void A_capped_stream_is_resized_by_rga_and_held_to_a_variable_bitrate()
    {
        Build(Transcode(VideoCodec.Hevc, outputHeight: 720, bandwidthKbps: 8000), EncodeOn(Rockchip), PlainHost)
            .Should().Be($"{Init} {Decode} {Input} -c:v hevc_rkmpp {Keyframes} -vf scale_rkrga=w=-2:h=720:format=nv12 -rc_mode VBR -b:v 6800k -maxrate 8000k -bufsize 16000k" + HlsTail);
    }

    [Fact]
    public void Hdr_is_scaled_on_the_chip_and_tone_mapped_on_the_cpu()
    {
        Build(Transcode(hdr: "HDR10"), EncodeOn(Rockchip), PlainHost)
            .Should().Be($"{Init} {Decode} {Input} -c:v h264_rkmpp -rc_mode CQP -qp_init 23 {Keyframes} -vf scale_rkrga=w=-2:h=1080:format=p010,hwdownload,format=p010le,zscale=p=bt709:t=bt709:m=bt709:r=tv:d=ordered,format=yuv420p,format=nv12" + HlsTail);
    }

    [Fact]
    public void An_hdr_request_for_hevc_is_never_kept_in_hdr_because_the_encoder_is_8_bit()
    {
        var decision = Transcode(VideoCodec.Hevc, hdr: "HDR10");
        decision.OutputHdrType = "HDR10";

        var args = Build(decision, EncodeOn(Rockchip), PlainHost);

        args.Should().Contain("-c:v h264_rkmpp").And.NotContain("main10");
    }

    [Fact]
    public void Burned_in_subtitles_decode_on_the_cpu_and_still_encode_on_the_chip()
    {
        var args = Build(Transcode(burnIn: true, outputHeight: 720), EncodeOn(Rockchip), PlainHost);

        args.Should().NotContain("-hwaccel").And.NotContain("init_hw_device")
            .And.Contain("-filter_complex").And.Contain("format=nv12[v]").And.Contain("-c:v h264_rkmpp");
    }

    [Fact]
    public void A_transcode_past_the_gpu_limit_runs_wholly_on_the_cpu()
    {
        Build(Transcode(), DecodeOn(Rockchip), PlainHost)
            .Should().Be($"{Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Live_tv_encodes_on_the_chip()
    {
        var arguments = TimeshiftVideoArgumentsBuilder.Build(new LiveVideoEncode(41, 720, Deinterlace: true), Rockchip);

        arguments.BeforeInput.Should().Equal("-init_hw_device", "rkmpp=rk", "-filter_hw_device", "rk");
        arguments.Video.Take(8).Should().Equal("-vf", "yadif,scale=-2:'min(ih,720)',format=nv12", "-c:v", "h264_rkmpp", "-rc_mode", "CQP", "-qp_init", "28");
        arguments.OnGpu.Should().BeTrue();
    }

    [Fact]
    public void A_recording_is_converted_on_the_chip()
    {
        var args = string.Join(" ", DvrPostProcessingWorker.BuildFfmpegArgs("/dvr/in.ts", "/dvr/out.mp4", new ServerSetting(), Rockchip));

        args.Should().Contain("-vf yadif=deint=interlaced,format=nv12 -c:v hevc_rkmpp -rc_mode CQP -qp_init 28");
    }

    [Fact]
    public void Playback_info_names_the_chip_for_decode_and_encode()
    {
        var summary = TranscodeSummary.From(Build(Transcode(), EncodeOn(Rockchip), PlainHost).Split(' '));

        summary.EncodeHardware.Should().Be("Rockchip");
        summary.DecodeHardwareName.Should().Be("Rockchip");
    }

    [Fact]
    public void The_chip_is_found_by_its_media_processor_device()
    {
        var present = Path.GetTempFileName();
        try
        {
            GpuDeviceDiscovery.FindRockchip(present).Should().ContainSingle().Which.Vendor.Should().Be(GpuVendor.Rockchip);
            GpuDeviceDiscovery.FindRockchip(present + ".none").Should().BeEmpty();
        }
        finally
        {
            File.Delete(present);
        }
    }

    [Fact]
    public async Task Auto_picks_the_chip_after_testing_it_and_never_probes_it_for_hdr()
    {
        var runs = new List<string>();
        var service = Service(runs, _ => true, Board);

        var resolved = await service.ResolveAsync(HardwareAccelerationType.Auto, "Auto", TestContext.Current.CancellationToken);

        resolved.Should().Be(Rockchip);
        runs.Should().ContainSingle().Which.Should().Contain("scale_rkrga=w=640:h=360:format=nv12").And.Contain("h264_rkmpp");
    }

    [Fact]
    public async Task A_chip_that_fails_its_test_leaves_the_transcode_on_the_cpu()
    {
        var service = Service([], _ => false, Board);

        (await service.ResolveAsync(HardwareAccelerationType.Auto, "Auto", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Choosing_rockchip_on_a_machine_without_one_says_which_devices_to_pass_in()
    {
        var result = await Service([], _ => true).TestAsync(HardwareAccelerationType.Rockchip, "Auto", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("No Rockchip GPU").And.Contain("/dev/mpp_service");
    }

    private static HardwareCapabilityService Service(List<string> runs, Func<string, bool> works, params GpuDevice[] devices) =>
        new(NullLogger<HardwareCapabilityService>.Instance, () => devices, (args, _) =>
        {
            var command = string.Join(" ", args);
            runs.Add(command);
            return Task.FromResult(new ProbeOutcome(works(command), works(command) ? string.Empty : "mpp init failed", TimeSpan.FromSeconds(0.5)));
        }, Vora.Transcoding.HardwareHost.Linux);
}
