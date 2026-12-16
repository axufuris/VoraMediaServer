using Microsoft.Extensions.Logging.Abstractions;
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

public class WindowsGpuArgumentTests
{
    private const string QsvInit = "-init_hw_device d3d11va=dx:1 -init_hw_device qsv=qs@dx -filter_hw_device qs";
    private const string QsvDecode = "-hwaccel qsv -hwaccel_output_format qsv -hwaccel_device qs";
    private const string AmfInit = "-init_hw_device d3d11va=dx:2 -filter_hw_device dx";
    private const string D3D11Decode = "-hwaccel d3d11va -hwaccel_device dx";
    private const string QsvH264 = "-c:v h264_qsv -preset medium -forced_idr 1";
    private const string AmfH264 = "-c:v h264_amf -usage transcoding -quality balanced";
    private const string Keyframes = "-force_key_frames expr:gte(t,n_forced*4)";
    private const string Input = "-i /media/movies/Heat (1995)/Heat.mkv -map 0:0 -map 0:1 -sn";
    private const string HlsTail = " -c:a copy -f hls -hls_time 4 -hls_playlist_type vod -hls_list_size 0 -hls_flags independent_segments+temp_file -hls_segment_filename /transcode/heat_%d.ts -start_number 0 /transcode/_ffmpeg_heat.m3u8";
    private const string Hdr10Out = "-profile:v main10 -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc -color_range tv";

    private static readonly HardwareAccelerator IntelOnWindows = new(HardwareAccelerationType.QuickSync, "dxgi:1", GpuVendor.Intel);
    private static readonly HardwareAccelerator AmdOnWindows = new(HardwareAccelerationType.Amf, "dxgi:2", GpuVendor.Amd);
    private static readonly GpuDevice IntelAdapter = new("dxgi:1", "Intel(R) UHD Graphics 770", GpuVendor.Intel);
    private static readonly GpuDevice AmdAdapter = new("dxgi:2", "AMD Radeon RX 7600", GpuVendor.Amd);
    private static readonly GpuDevice NvidiaGpu = new("0", "NVIDIA GeForce RTX 5080", GpuVendor.Nvidia);

    private readonly List<string> _runs = [];
    private Func<string, bool> _works = _ => true;

    private static PlaybackDecisionVM KeepingHdr()
    {
        var decision = Transcode(VideoCodec.Hevc, hdr: "HDR10", outputHeight: 1080, bandwidthKbps: 8000);
        decision.OutputHdrType = "HDR10";
        return decision;
    }

    [Fact]
    public void Quick_sync_keeps_frames_on_the_intel_gpu_from_decode_to_the_encoder()
    {
        Build(Transcode(), EncodeOn(IntelOnWindows), JellyfinHost)
            .Should().Be($"{QsvInit} {QsvDecode} {Input} {QsvH264} -global_quality 23 {Keyframes} -vf vpp_qsv=format=nv12" + HlsTail);
    }

    [Fact]
    public void Quick_sync_scales_with_vpp_and_caps_the_bitrate()
    {
        Build(Transcode(outputHeight: 720, bandwidthKbps: 8000), EncodeOn(IntelOnWindows), JellyfinHost)
            .Should().Be($"{QsvInit} {QsvDecode} {Input} {QsvH264} {Keyframes} -vf vpp_qsv=w=-1:h=720:format=nv12 -b:v 6800k -maxrate 8000k -rc_init_occupancy 13600k -bufsize 27200k" + HlsTail);
    }

    [Fact]
    public void Quick_sync_scales_to_an_exact_size_when_the_width_is_known()
    {
        Build(Transcode(outputWidth: 1920, outputHeight: 800, sourceWidth: 3840, sourceHeight: 1600), EncodeOn(IntelOnWindows), JellyfinHost)
            .Should().Contain("-vf vpp_qsv=w=1920:h=800:format=nv12");
    }

    [Fact]
    public void Quick_sync_tone_maps_hdr_inside_vpp()
    {
        Build(Transcode(hdr: "HDR10", outputHeight: 1080), EncodeOn(IntelOnWindows), PlainHost)
            .Should().Be($"{QsvInit} {QsvDecode} {Input} {QsvH264} -global_quality 23 {Keyframes} -vf vpp_qsv=w=-1:h=1080:format=nv12:tonemap=1" + HlsTail);
    }

    [Fact]
    public void Quick_sync_keeps_hdr10_as_10_bit_hevc()
    {
        Build(KeepingHdr(), EncodeOn(IntelOnWindows with { EncodesHdr = true }), JellyfinHost)
            .Should().Be($"{QsvInit} {QsvDecode} {Input} -c:v hevc_qsv -preset medium -forced_idr 1 {Hdr10Out} {Keyframes} -vf vpp_qsv=w=-1:h=1080:format=p010 -b:v 6800k -maxrate 8000k -rc_init_occupancy 13600k -bufsize 27200k" + HlsTail);
    }

    [Fact]
    public void Quick_sync_burns_subtitles_in_on_the_cpu_from_frames_decoded_by_direct3d()
    {
        var args = Build(Transcode(outputHeight: 720, burnIn: true), EncodeOn(IntelOnWindows), JellyfinHost);

        args.Should().StartWith($"{QsvInit} {D3D11Decode} -i ")
            .And.Contain("overlay=").And.Contain("format=nv12[v] -map [v]").And.Contain(QsvH264)
            .And.NotContain("vpp_qsv").And.NotContain("hwaccel_output_format");
    }

    [Fact]
    public void Quick_sync_decoding_for_a_cpu_encode_brings_frames_back_to_memory()
    {
        Build(Transcode(), DecodeOn(IntelOnWindows), JellyfinHost)
            .Should().Be($"{QsvInit} {D3D11Decode} {Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Amf_decodes_with_direct3d_and_encodes_frames_from_memory()
    {
        Build(Transcode(), EncodeOn(AmdOnWindows), JellyfinHost)
            .Should().Be($"{AmfInit} {D3D11Decode} {Input} {AmfH264} -rc cqp -qp_i 23 -qp_p 23 {Keyframes} -vf format=nv12" + HlsTail);
    }

    [Fact]
    public void Amf_hevc_repeats_its_headers_at_every_keyframe_and_holds_a_peak_bitrate()
    {
        Build(Transcode(VideoCodec.Hevc, outputHeight: 720, bandwidthKbps: 8000), EncodeOn(AmdOnWindows), JellyfinHost)
            .Should().Be($"{AmfInit} {D3D11Decode} {Input} -c:v hevc_amf -usage transcoding -quality balanced -header_insertion_mode idr -gops_per_idr 1 {Keyframes} -vf scale=-2:720,format=nv12 -rc vbr_peak -b:v 6800k -maxrate 8000k -bufsize 16000k" + HlsTail);
    }

    [Fact]
    public void Amf_tone_maps_hdr_on_the_cpu_at_1080p()
    {
        var args = Build(Transcode(hdr: "HDR10"), EncodeOn(AmdOnWindows), JellyfinHost);

        args.Should().Contain("-vf scale=-2:1080,zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable")
            .And.Contain("format=yuv420p,format=nv12").And.Contain(AmfH264);
    }

    [Fact]
    public void Amf_keeps_hdr10_as_10_bit_hevc_from_memory()
    {
        Build(KeepingHdr(), EncodeOn(AmdOnWindows with { EncodesHdr = true }), JellyfinHost)
            .Should().Be($"{AmfInit} {D3D11Decode} {Input} -c:v hevc_amf -usage transcoding -quality balanced -header_insertion_mode idr -gops_per_idr 1 {Hdr10Out} {Keyframes} -vf scale=-2:1080,format=p010le -rc vbr_peak -b:v 6800k -maxrate 8000k -bufsize 16000k" + HlsTail);
    }

    [Fact]
    public void Amf_burns_subtitles_in_on_the_cpu()
    {
        Build(Transcode(outputHeight: 720, burnIn: true), EncodeOn(AmdOnWindows), JellyfinHost)
            .Should().StartWith($"{AmfInit} {D3D11Decode} -i ").And.Contain("format=nv12[v] -map [v]").And.Contain(AmfH264);
    }

    [Fact]
    public void The_transcode_quality_setting_picks_the_amf_preset()
    {
        string QualityFor(int setting) => Build(Transcode(), EncodeOn(AmdOnWindows), JellyfinHost, settings: new ServerSetting { TranscodeQuality = setting });

        QualityFor(1).Should().Contain("-quality speed");
        QualityFor(0).Should().Contain("-quality balanced");
        QualityFor(3).Should().Contain("-quality quality");
    }

    [Fact]
    public void Playback_info_names_the_windows_gpus()
    {
        var intel = TranscodeSummary.From(Build(Transcode(hdr: "HDR10"), EncodeOn(IntelOnWindows), PlainHost).Split(' '));
        var amd = TranscodeSummary.From(Build(Transcode(), EncodeOn(AmdOnWindows), JellyfinHost).Split(' '));

        intel.EncodeHardware.Should().Be("Intel Quick Sync");
        intel.DecodeHardwareName.Should().Be("Intel Quick Sync");
        intel.ToneMapping.Should().Be("Quick Sync (GPU)");
        amd.EncodeHardware.Should().Be("AMD AMF");
        amd.DecodeHardwareName.Should().Be("Direct3D 11");
    }

    [Fact]
    public void The_marker_scan_downloads_scaled_frames_from_each_windows_gpu()
    {
        string.Join(" ", HardwareArguments.InitAndDecode(IntelOnWindows, keepFramesOnGpu: true)).Should().Be($"{QsvInit} {QsvDecode}");
        HardwareArguments.DownloadScaled(IntelOnWindows, 240).Should().Be("vpp_qsv=w=-1:h=240:format=nv12,hwdownload,format=nv12");
        string.Join(" ", HardwareArguments.InitAndDecode(AmdOnWindows, keepFramesOnGpu: true)).Should().Be($"{AmfInit} {D3D11Decode}");
        HardwareArguments.DownloadScaled(AmdOnWindows, 240).Should().Be("scale=-2:240,format=nv12");
    }

    [Fact]
    public void Thumbnails_decode_on_the_windows_gpus_into_memory()
    {
        string.Join(" ", HardwareArguments.InitAndDecode(IntelOnWindows, keepFramesOnGpu: false)).Should().Be($"{QsvInit} {D3D11Decode}");
        string.Join(" ", HardwareArguments.InitAndDecode(AmdOnWindows, keepFramesOnGpu: false)).Should().Be($"{AmfInit} {D3D11Decode}");
    }

    [Fact]
    public void Live_tv_encodes_on_the_intel_gpu_it_was_given()
    {
        var arguments = TimeshiftVideoArgumentsBuilder.Build(new LiveVideoEncode(41, 720, Deinterlace: true), IntelOnWindows);

        string.Join(" ", arguments.BeforeInput).Should().Be(QsvInit);
        arguments.Video.Take(4).Should().Equal("-vf", "yadif,scale=-2:'min(ih,720)',format=nv12", "-c:v", "h264_qsv");
        arguments.OnGpu.Should().BeTrue();
    }

    [Fact]
    public void Live_tv_encodes_with_amf()
    {
        var arguments = TimeshiftVideoArgumentsBuilder.Build(new LiveVideoEncode(41, 720, Deinterlace: true), AmdOnWindows);

        string.Join(" ", arguments.BeforeInput).Should().Be(AmfInit);
        string.Join(" ", arguments.Video).Should().StartWith("-vf yadif,scale=-2:'min(ih,720)',format=nv12 -c:v h264_amf -usage transcoding -quality speed -rc cqp -qp_i 28 -qp_p 28 -profile:v high -level 41");
        arguments.Encoder.Should().Be("AMD AMF");
    }

    [Fact]
    public void A_recording_is_converted_with_amf()
    {
        var args = string.Join(" ", DvrPostProcessingWorker.BuildFfmpegArgs("C:/dvr/in.ts", "C:/dvr/out.mp4", new ServerSetting(), AmdOnWindows));

        args.Should().StartWith(AmfInit).And.Contain("-vf yadif=deint=interlaced,format=nv12 -c:v hevc_amf -usage transcoding -quality balanced -rc cqp -qp_i 28 -qp_p 28");
    }

    [Fact]
    public void A_recording_is_converted_on_the_intel_gpu_it_was_given()
    {
        var args = string.Join(" ", DvrPostProcessingWorker.BuildFfmpegArgs("C:/dvr/in.ts", "C:/dvr/out.mp4", new ServerSetting(), IntelOnWindows));

        args.Should().StartWith(QsvInit).And.Contain("-c:v hevc_qsv");
    }

    [Fact]
    public void The_quick_sync_tests_upload_into_a_qsv_frame_pool_on_the_chosen_adapter()
    {
        string.Join(" ", new HardwareProbe(HardwareAccelerationType.QuickSync, "dxgi:1").Arguments())
            .Should().Be($"-hide_banner -nostdin -loglevel error {QsvInit} -f lavfi -i testsrc2=size=1280x720:rate=30 -t 2 -vf format=nv12,hwupload=extra_hw_frames=64,format=qsv -c:v h264_qsv -f null -");
        string.Join(" ", new HardwareProbe(HardwareAccelerationType.QuickSync, "dxgi:1", Hdr10Bit: true).Arguments())
            .Should().Contain("-vf format=p010le,hwupload=extra_hw_frames=64,format=qsv -c:v hevc_qsv -profile:v main10");
    }

    [Fact]
    public void The_amf_tests_encode_on_the_chosen_adapter()
    {
        string.Join(" ", new HardwareProbe(HardwareAccelerationType.Amf, "dxgi:2").Arguments())
            .Should().Be($"-hide_banner -nostdin -loglevel error {AmfInit} -f lavfi -i testsrc2=size=1280x720:rate=30 -t 2 -vf format=nv12 -c:v h264_amf -usage transcoding -f null -");
        string.Join(" ", new HardwareProbe(HardwareAccelerationType.Amf, "dxgi:2", Hdr10Bit: true).Arguments())
            .Should().Contain("-vf format=p010le -c:v hevc_amf -usage transcoding -profile:v main10");
    }

    [Fact]
    public void Direct3d_adapters_become_intel_and_amd_devices_and_the_rest_are_left_out()
    {
        var devices = DxgiAdapters.Devices(
        [
            new DxgiAdapterDescription(0, "NVIDIA GeForce RTX 5080", 0x10de, 0),
            new DxgiAdapterDescription(1, "Intel(R) UHD Graphics 770", 0x8086, 0),
            new DxgiAdapterDescription(2, "AMD Radeon RX 7600", 0x1002, 0),
            new DxgiAdapterDescription(3, "Microsoft Basic Render Driver", 0x1414, 2),
            new DxgiAdapterDescription(4, "Some software adapter", 0x8086, 2),
        ]);

        devices.Should().Equal(IntelAdapter, AmdAdapter);
        devices.Should().OnlyContain(device => device.IsDxgiAdapter && !device.IsRenderNode);
    }

    [Theory]
    [InlineData("dxgi:1", 1)]
    [InlineData("dxgi:12", 12)]
    [InlineData("dxgi:", null)]
    [InlineData("dxgi:-1", null)]
    [InlineData("1", null)]
    [InlineData("/dev/dri/renderD128", null)]
    [InlineData(null, null)]
    public void A_direct3d_device_is_read_only_from_its_own_form(string? device, int? index)
    {
        DxgiAdapter.IndexOf(device).Should().Be(index);
    }

    [Fact]
    public async Task Auto_on_windows_tries_nvidia_then_intel_then_amd()
    {
        _works = command => command.Contains("h264_amf");

        var resolved = await Service(NvidiaGpu, AmdAdapter, IntelAdapter).ResolveAsync(HardwareAccelerationType.Auto, "Auto", Ct);

        resolved.Should().Be(AmdOnWindows);
        _runs.Select(Encoder).Should().Equal("h264_nvenc", "h264_qsv", "h264_amf", "hevc_amf");
    }

    [Fact]
    public async Task Auto_on_windows_takes_intel_quick_sync_and_tests_10_bit_hevc()
    {
        _works = command => command.Contains("_qsv");

        var resolved = await Service(IntelAdapter).ResolveAsync(HardwareAccelerationType.Auto, "Auto", Ct);

        resolved.Should().Be(IntelOnWindows with { EncodesHdr = true });
    }

    [Fact]
    public async Task A_chosen_adapter_is_used_as_it_is()
    {
        var resolved = await Service(IntelAdapter, AmdAdapter).ResolveAsync(HardwareAccelerationType.Auto, "dxgi:2", Ct);

        resolved.Should().Be(AmdOnWindows with { EncodesHdr = true });
        _runs.Should().OnlyContain(run => run.Contains("d3d11va=dx:2"));
    }

    [Fact]
    public async Task Choosing_quick_sync_finds_the_intel_adapter_among_others()
    {
        var resolved = await Service(NvidiaGpu, AmdAdapter, IntelAdapter).ResolveAsync(HardwareAccelerationType.QuickSync, "Auto", Ct);

        resolved.Should().Be(IntelOnWindows with { EncodesHdr = true });
    }

    [Fact]
    public async Task Choosing_amf_on_a_pc_without_an_amd_gpu_says_so()
    {
        var result = await Service(IntelAdapter).TestAsync(HardwareAccelerationType.Amf, "Auto", Ct);

        result.Success.Should().BeFalse();
        result.Message.Should().Be("No AMD GPU was found on this PC. Check that the AMD Software (Adrenalin) graphics driver is installed.");
        _runs.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failing_quick_sync_test_points_at_the_intel_driver()
    {
        _works = _ => false;

        var result = await Service(IntelAdapter).TestAsync(HardwareAccelerationType.QuickSync, "Auto", Ct);

        result.Message.Should().StartWith("Intel Quick Sync failed: ").And.EndWith(" Check that the Intel graphics driver is installed and the Intel graphics is turned on in the PC's firmware settings.");
    }

    [Fact]
    public async Task A_passing_amf_test_names_the_adapter()
    {
        var result = await Service(AmdAdapter).TestAsync(HardwareAccelerationType.Amf, "Auto", Ct);

        result.Success.Should().BeTrue();
        result.Message.Should().StartWith("AMD AMF on dxgi:2. It encoded a 2-second test clip in 0.5 s.");
    }

    private static string Encoder(string command)
    {
        var parts = command.Split(' ');
        return parts[Array.IndexOf(parts, "-c:v") + 1];
    }

    private HardwareCapabilityService Service(params GpuDevice[] devices) =>
        new(NullLogger<HardwareCapabilityService>.Instance, () => devices, (args, _) =>
        {
            var command = string.Join(" ", args);
            _runs.Add(command);
            return Task.FromResult(new ProbeOutcome(_works(command), _works(command) ? string.Empty : "Error creating a MFX session: -9.", TimeSpan.FromSeconds(0.5)));
        }, HardwareHost.Windows);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
