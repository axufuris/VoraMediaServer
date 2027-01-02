using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using static Vora.Infrastructure.Tests.Transcoding.TranscodeArgumentScenarios;

namespace Vora.Infrastructure.Tests.Transcoding;

public class TranscodeArgumentTests
{
    private const string HlsTail = " -c:a copy -f hls -hls_time 4 -hls_playlist_type vod -hls_list_size 0 -hls_flags independent_segments+temp_file -hls_segment_filename /transcode/heat_%d.ts -start_number 0 /transcode/_ffmpeg_heat.m3u8";
    private const string Input = "-i /media/movies/Heat (1995)/Heat.mkv -map 0:0 -map 0:1 -sn";
    private const string Keyframes = "-force_key_frames expr:gte(t,n_forced*4)";
    private const string Vaapi = "-init_hw_device vaapi=va:/dev/dri/renderD128 -filter_hw_device va";
    private const string QuickSync = "-init_hw_device vaapi=va:/dev/dri/renderD128 -init_hw_device qsv=qs@va -filter_hw_device va";
    private const string Fit = "scale2ref=w='trunc(main_w*min(iw/main_w,ih/main_h)/2)*2':h='trunc(main_h*min(iw/main_w,ih/main_h)/2)*2'";
    private const string Overlay = "overlay=x=(W-w)/2:y=H-h:eof_action=pass:repeatlast=0";
    private const string BurnInScaled = $"-i /media/movies/Heat (1995)/Heat.mkv -filter_complex [0:0]scale=-2:720[main];[0:3][main]{Fit}[sub][base];[base][sub]{Overlay}";

    [Fact]
    public void A_cpu_transcode_encodes_with_x264()
    {
        Build(Transcode(), hardware: null, JellyfinHost)
            .Should().Be($"{Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Nvidia_decoding_with_a_cpu_encode_decodes_with_cuda()
    {
        Build(Transcode(), DecodeOn(Nvidia), JellyfinHost)
            .Should().Be($"-hwaccel cuda {Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Nvidia_keeps_frames_on_the_gpu_from_decode_to_nvenc()
    {
        Build(Transcode(), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"-hwaccel cuda -hwaccel_output_format cuda -filter_threads 0 -filter_complex_threads 0 {Input} -c:v h264_nvenc -preset p4 -tune hq -forced-idr 1 {Keyframes} -vf scale_cuda=iw:ih:format=nv12" + HlsTail);
    }

    [Fact]
    public void Nvidia_hevc_scales_on_the_gpu_and_caps_the_bitrate()
    {
        Build(Transcode(VideoCodec.Hevc, outputHeight: 1080, bandwidthKbps: 8000), EncodeOn(Nvidia with { Device = "0" }), JellyfinHost)
            .Should().Be($"-hwaccel cuda -hwaccel_output_format cuda -hwaccel_device 0 -filter_threads 0 -filter_complex_threads 0 {Input} -c:v hevc_nvenc -preset p4 -tune hq -forced-idr 1 -rc vbr -cq 28 -qmin 28 -qmax 34 {Keyframes} -vf scale_cuda=-2:1080:format=p010le -b:v 6800k -maxrate 8000k -bufsize 16000k" + HlsTail);
    }

    [Fact]
    public void Nvidia_tonemaps_hdr_with_cuda_on_jellyfin_ffmpeg()
    {
        Build(Transcode(hdr: "HDR10", outputHeight: 1080), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"-hwaccel cuda -hwaccel_output_format cuda -filter_threads 0 -filter_complex_threads 0 {Input} -c:v h264_nvenc -preset p4 -tune hq -forced-idr 1 {Keyframes} -vf scale_cuda=-2:1080:format=p010le,tonemap_cuda=tonemap=hable:format=nv12:peak=1000" + HlsTail);
    }

    [Fact]
    public void Nvidia_without_a_gpu_tonemap_downloads_and_tonemaps_on_the_cpu()
    {
        Build(Transcode(hdr: "HDR10"), EncodeOn(Nvidia), PlainHost)
            .Should().Be($"-hwaccel cuda -hwaccel_output_format cuda -filter_threads 0 -filter_complex_threads 0 {Input} -c:v h264_nvenc -preset p4 -tune hq -forced-idr 1 {Keyframes} -vf scale_cuda=-2:1080:format=p010le,hwdownload,format=p010le,zscale=p=bt709:t=bt709:m=bt709:r=tv:d=ordered,format=yuv420p" + HlsTail);
    }

    [Fact]
    public void A_cpu_transcode_tonemaps_hdr_with_zscale()
    {
        Build(Transcode(hdr: "HDR10", outputHeight: 1080), hardware: null, JellyfinHost)
            .Should().Be($"{Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes} -vf scale=-2:1080,zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p" + HlsTail);
    }

    [Fact]
    public void Nvidia_burns_image_subtitles_in_with_an_overlay_after_scaling()
    {
        Build(Transcode(outputHeight: 720, burnIn: true), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"-hwaccel cuda {BurnInScaled}[v] -map [v] -map 0:1 -sn -c:v h264_nvenc -preset p4 -tune hq -forced-idr 1 -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void The_cpu_burns_image_subtitles_in_with_an_overlay_after_scaling()
    {
        Build(Transcode(outputHeight: 720, burnIn: true), hardware: null, JellyfinHost)
            .Should().Be($"{BurnInScaled}[v] -map [v] -map 0:1 -sn -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Hdr_is_tonemapped_before_the_subtitles_go_on()
    {
        Build(Transcode(hdr: "HDR10", outputHeight: 1080, burnIn: true), hardware: null, JellyfinHost)
            .Should().Be($"-i /media/movies/Heat (1995)/Heat.mkv -filter_complex [0:0]scale=-2:1080,zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p[main];[0:3][main]{Fit}[sub][base];[base][sub]{Overlay}[v] -map [v] -map 0:1 -sn -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void An_external_vobsub_is_a_second_input_kept_on_the_videos_clock_after_a_seek()
    {
        Build(Transcode(burnIn: true, externalSubtitle: "/media/movies/Heat (1995)/Heat.en.sub"), hardware: null, JellyfinHost, startSegment: 10)
            .Should().Be($"-ss 40.000 -i /media/movies/Heat (1995)/Heat.mkv -isync 0 -i /media/movies/Heat (1995)/Heat.en.sub -filter_complex [1:s:0][0:0]{Fit}[sub][base];[base][sub]{Overlay}[v] -map [v] -map 0:1 -sn -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes} -c:a copy -output_ts_offset 40.000 -f hls -hls_time 4 -hls_playlist_type vod -hls_list_size 0 -hls_flags independent_segments+temp_file -hls_segment_filename /transcode/heat_%d.ts -start_number 10 /transcode/_ffmpeg_heat.m3u8");
    }

    [Fact]
    public void A_remux_after_a_seek_copies_video_without_touching_the_gpu()
    {
        Build(DirectStream(), EncodeOn(Nvidia), JellyfinHost, startSegment: 10)
            .Should().Be("-ss 40.000 -i /media/movies/Heat (1995)/Heat.mkv -map 0:0 -map 0:2 -sn -c:v copy -c:a ac3 -ac 6 -b:a 640k -output_ts_offset 40.000 -f hls -hls_time 4 -hls_playlist_type vod -hls_list_size 0 -hls_flags independent_segments+temp_file -hls_segment_filename /transcode/heat_%d.ts -start_number 10 /transcode/_ffmpeg_heat.m3u8");
    }

    [Fact]
    public void Quick_sync_decodes_with_vaapi_and_maps_the_frames_to_the_qsv_encoder()
    {
        Build(Transcode(), EncodeOn(IntelQuickSync), JellyfinHost)
            .Should().Be($"{QuickSync} -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v h264_qsv -preset medium -forced_idr 1 -global_quality 23 {Keyframes} -vf scale_vaapi=format=nv12,hwmap=derive_device=qsv,format=qsv" + HlsTail);
    }

    [Fact]
    public void Quick_sync_tonemaps_hdr_on_the_intel_gpu_and_caps_the_bitrate()
    {
        Build(Transcode(hdr: "HDR10", outputHeight: 1080, bandwidthKbps: 8000), EncodeOn(IntelQuickSync), PlainHost)
            .Should().Be($"{QuickSync} -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v h264_qsv -preset medium -forced_idr 1 {Keyframes} -vf scale_vaapi=w=-2:h=1080,tonemap_vaapi=format=nv12:p=bt709:t=bt709:m=bt709,hwmap=derive_device=qsv,format=qsv -b:v 6800k -maxrate 8000k -rc_init_occupancy 13600k -bufsize 27200k" + HlsTail);
    }

    [Fact]
    public void Vaapi_scales_and_encodes_hevc_on_the_gpu()
    {
        Build(Transcode(VideoCodec.Hevc, outputHeight: 720), EncodeOn(IntelVaapi), JellyfinHost)
            .Should().Be($"{Vaapi} -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v hevc_vaapi {Keyframes} -vf scale_vaapi=w=-2:h=720:format=nv12" + HlsTail);
    }

    [Fact]
    public void Amd_tonemaps_hdr_through_vulkan_when_the_gpu_supports_it()
    {
        Build(Transcode(hdr: "HDR10"), EncodeOn(AmdVaapiWithVulkan), PlainHost)
            .Should().Be($"-init_hw_device vaapi=va:/dev/dri/renderD128 -init_hw_device vulkan=vk@va -filter_hw_device va -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v h264_vaapi {Keyframes} -vf hwmap=derive_device=vulkan,format=vulkan,libplacebo=format=nv12:tonemapping=hable:colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv,hwmap=derive_device=vaapi,format=vaapi,scale_vaapi=format=nv12" + HlsTail);
    }

    [Fact]
    public void Amd_without_vulkan_tonemaps_on_the_cpu_between_gpu_decode_and_encode()
    {
        Build(Transcode(hdr: "HDR10"), EncodeOn(AmdVaapi), JellyfinHost)
            .Should().Be($"{Vaapi} -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v h264_vaapi {Keyframes} -vf scale_vaapi=w=-2:h=1080,hwdownload,format=p010le,zscale=p=bt709:t=bt709:m=bt709:r=tv:d=ordered,format=yuv420p,format=nv12,hwupload" + HlsTail);
    }

    [Fact]
    public void Quick_sync_burns_subtitles_in_on_the_cpu_and_encodes_on_the_gpu()
    {
        Build(Transcode(outputHeight: 720, burnIn: true), EncodeOn(IntelQuickSync), JellyfinHost)
            .Should().Be($"{QuickSync} -hwaccel vaapi {BurnInScaled},format=nv12[v] -map [v] -map 0:1 -sn -c:v h264_qsv -preset medium -forced_idr 1 -global_quality 23 {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Vaapi_uploads_the_cpu_frames_after_burning_subtitles_in()
    {
        Build(Transcode(outputHeight: 720, burnIn: true), EncodeOn(AmdVaapi), JellyfinHost)
            .Should().Be($"{Vaapi} -hwaccel vaapi {BurnInScaled},format=nv12,hwupload[v] -map [v] -map 0:1 -sn -c:v h264_vaapi {Keyframes}" + HlsTail);
    }

    private const string Nvenc = "-hwaccel cuda -hwaccel_output_format cuda -filter_threads 0 -filter_complex_threads 0";
    private const string H264Nvenc = "-c:v h264_nvenc -preset p4 -tune hq -forced-idr 1";

    [Fact]
    public void Nvidia_scales_a_wide_film_to_the_exact_size_that_fits_the_screen()
    {
        Build(Transcode(outputWidth: 2560, outputHeight: 1026, sourceWidth: 3840, sourceHeight: 1540), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"{Nvenc} {Input} {H264Nvenc} {Keyframes} -vf scale_cuda=2560:1026:format=nv12" + HlsTail);
    }

    [Fact]
    public void Nvidia_tonemaps_at_the_exact_output_size()
    {
        Build(Transcode(hdr: "HDR10", outputWidth: 2560, outputHeight: 1026, sourceWidth: 3840, sourceHeight: 1540), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"{Nvenc} {Input} {H264Nvenc} {Keyframes} -vf scale_cuda=2560:1026:format=p010le,tonemap_cuda=tonemap=hable:format=nv12:peak=1000" + HlsTail);
    }

    [Fact]
    public void An_output_the_size_of_the_source_is_not_scaled()
    {
        Build(Transcode(outputWidth: 1920, outputHeight: 800, sourceWidth: 1920, sourceHeight: 800), EncodeOn(Nvidia), JellyfinHost)
            .Should().Be($"{Nvenc} {Input} {H264Nvenc} {Keyframes} -vf scale_cuda=iw:ih:format=nv12" + HlsTail);
    }

    [Fact]
    public void The_hdr_downscale_fits_the_exact_size_into_1080p_keeping_its_shape()
    {
        Build(Transcode(hdr: "HDR10", outputWidth: 3840, outputHeight: 1600, sourceWidth: 3840, sourceHeight: 1600), EncodeOn(Nvidia), PlainHost)
            .Should().Be($"{Nvenc} {Input} {H264Nvenc} {Keyframes} -vf scale_cuda=1920:800:format=p010le,hwdownload,format=p010le,zscale=p=bt709:t=bt709:m=bt709:r=tv:d=ordered,format=yuv420p" + HlsTail);
    }

    [Fact]
    public void Vaapi_scales_to_the_exact_size()
    {
        Build(Transcode(outputWidth: 1920, outputHeight: 800, sourceWidth: 3840, sourceHeight: 1600), EncodeOn(IntelVaapi), JellyfinHost)
            .Should().Be($"{Vaapi} -hwaccel vaapi -hwaccel_output_format vaapi {Input} -c:v h264_vaapi {Keyframes} -vf scale_vaapi=w=1920:h=800:format=nv12" + HlsTail);
    }

    [Fact]
    public void Amd_tonemaps_through_vulkan_at_the_exact_size()
    {
        Build(Transcode(hdr: "HDR10", outputWidth: 1920, outputHeight: 800, sourceWidth: 3840, sourceHeight: 1600), EncodeOn(AmdVaapiWithVulkan), PlainHost)
            .Should().Contain("libplacebo=w=1920:h=800:format=nv12:tonemapping=hable");
    }

    [Fact]
    public void The_cpu_scales_to_the_exact_size()
    {
        Build(Transcode(outputWidth: 1280, outputHeight: 534, sourceWidth: 3840, sourceHeight: 1600), hardware: null, JellyfinHost)
            .Should().Be($"{Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes} -vf scale=1280:534" + HlsTail);
    }

    [Fact]
    public void Nvidia_aims_below_the_cap_with_a_buffer_of_two_seconds_at_the_cap()
    {
        Build(Transcode(bandwidthKbps: 10000), EncodeOn(Nvidia), JellyfinHost)
            .Should().Contain("-b:v 8500k -maxrate 10000k -bufsize 20000k");
    }

    [Fact]
    public void Vaapi_asks_for_variable_bitrate_under_the_cap()
    {
        Build(Transcode(bandwidthKbps: 10000), EncodeOn(AmdVaapi), JellyfinHost)
            .Should().Contain("-rc_mode VBR -b:v 8500k -maxrate 10000k -bufsize 20000k");
    }

    [Fact]
    public void Quick_sync_keeps_its_h264_bitrate_at_the_encoders_floor()
    {
        Build(Transcode(bandwidthKbps: 800), EncodeOn(IntelQuickSync), JellyfinHost)
            .Should().Contain("-b:v 1000k -maxrate 1001k -rc_init_occupancy 2000k -bufsize 4000k");
    }

    [Fact]
    public void The_cpu_caps_its_quality_based_encode_with_a_two_second_buffer()
    {
        Build(Transcode(bandwidthKbps: 10000), hardware: null, JellyfinHost)
            .Should().Contain("-maxrate 10000k -bufsize 20000k")
            .And.NotContain("-b:v");
    }

    [Fact]
    public void The_buffer_no_longer_follows_the_throttle_setting()
    {
        Build(Transcode(bandwidthKbps: 10000), EncodeOn(Nvidia), JellyfinHost, settings: new ServerSetting { TranscoderThrottleBuffer = 300 })
            .Should().Contain("-bufsize 20000k");
    }

    [Fact]
    public void Vaapi_decoding_with_a_cpu_encode_hands_frames_to_x264()
    {
        Build(Transcode(), DecodeOn(IntelVaapi), JellyfinHost)
            .Should().Be($"{Vaapi} -hwaccel vaapi {Input} -c:v libx264 -preset veryfast -pix_fmt yuv420p {Keyframes}" + HlsTail);
    }

    [Fact]
    public void Nvidia_hands_hlg_to_the_cpu_because_its_tone_map_turns_it_almost_black()
    {
        Build(Transcode(hdr: "HLG", outputHeight: 1080), EncodeOn(Nvidia), JellyfinHost)
            .Should().Contain("-vf scale_cuda=-2:1080:format=p010le,hwdownload,format=p010le,zscale=").And.NotContain("tonemap_cuda");
    }

    [Fact]
    public void A_video_stored_on_its_side_is_turned_on_the_cpu_at_its_upright_size()
    {
        var decision = Transcode(outputWidth: 404, outputHeight: 720, sourceWidth: 2160, sourceHeight: 3840);
        decision.SourceIsTurned = true;

        Build(decision, EncodeOn(Nvidia), JellyfinHost).Should().Contain("-vf scale=404:720").And.NotContain("-hwaccel_output_format").And.Contain("h264_nvenc");
        Build(decision, EncodeOn(AmdVaapi), JellyfinHost).Should().Contain("-vf scale=404:720,format=nv12,hwupload");
        Build(decision, EncodeOn(IntelQuickSync), JellyfinHost).Should().Contain("-vf scale=404:720,format=nv12");
    }

    [Fact]
    public void A_turned_video_that_keeps_hdr_reaches_the_encoder_in_10_bit()
    {
        var decision = Transcode(VideoCodec.Hevc, hdr: "HLG", outputHeight: 1080);
        decision.OutputHdrType = "HLG";
        decision.SourceIsTurned = true;

        Build(decision, EncodeOn(AmdVaapi with { EncodesHdr = true }), JellyfinHost).Should().Contain("format=p010le,hwupload").And.NotContain("zscale");
    }
}
