using System.Globalization;
using System.Text;
using Vora.Application.Settings;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

internal static class PlaybackArguments
{
    private const int SegmentSeconds = SegmentPlan.SegmentSeconds;

    public static List<string> Build(
        string sourceFile,
        string segmentPattern,
        string internalPlaylistPath,
        PlaybackDecisionVM decision,
        TranscodeOptions options,
        TranscodeHardware? hardware,
        SegmentLaunch launch,
        TranscodeHost host)
    {
        var args = Video(sourceFile, decision, options, hardware, launch, host);
        void Flag(string fragment) => args.AddRange(fragment.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        if (CopiesAudio(decision))
        {
            Flag("-c:a copy");
        }
        else
        {
            Flag(ConvertedAudioArguments(decision.TargetAudioCodec, decision.TargetAudioChannels));
        }

        if (launch.TimestampOffsetSeconds > 0.0)
        {
            Flag($"-output_ts_offset {Seconds(launch.TimestampOffsetSeconds)}");
        }

        if (launch.CutTimes is { } cutTimes)
        {
            Flag($"-f segment -segment_format {IntermediateFormat(decision)}");
            if (cutTimes.Count > 0)
            {
                Flag("-segment_times"); args.Add(string.Join(",", cutTimes.Select(Seconds)));
            }
            Flag("-segment_list"); args.Add(internalPlaylistPath);
            Flag("-segment_list_type flat");
            Flag($"-segment_start_number {launch.StartSegment} -reset_timestamps 0");
            args.Add(segmentPattern);
            return args;
        }

        Flag($"-f hls -hls_time {SegmentSeconds} -hls_playlist_type vod -hls_list_size 0");
        Flag("-hls_flags independent_segments+temp_file");
        Flag("-hls_segment_filename"); args.Add(segmentPattern);
        Flag($"-start_number {launch.StartSegment}");
        args.Add(internalPlaylistPath);

        return args;
    }

    public static List<string> Video(
        string sourceFile,
        PlaybackDecisionVM decision,
        TranscodeOptions options,
        TranscodeHardware? hardware,
        SegmentLaunch launch,
        TranscodeHost host)
    {
        var args = new List<string>();
        void Flag(string fragment) => args.AddRange(fragment.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        bool encodingVideo = !CopiesVideo(decision);

        var hdrType = decision.SourceHdrType;
        bool isHdrSource = !string.IsNullOrWhiteSpace(hdrType)
            && !string.Equals(hdrType, "SDR", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(hdrType, "None", StringComparison.OrdinalIgnoreCase);
        bool burnIn = encodingVideo && decision.RequiresSubtitleBurnIn;
        var decoder = encodingVideo ? hardware?.Accelerator : null;
        var encoder = encodingVideo && hardware is { Encode: true } ? hardware.Accelerator : null;
        var gpuPipeline = burnIn || decision.SourceIsTurned || encoder is null || !HardwareArguments.KeepsFramesOnGpu(encoder) ? null : encoder;
        if (decoder is { Type: HardwareAccelerationType.Rockchip } && gpuPipeline is null) decoder = null;

        bool wantsHdr = encodingVideo && isHdrSource && KeepsDynamicRange(decision.OutputHdrType);
        bool keepsHdr = KeepsHdr(decision, hardware);
        bool needsTonemap = encodingVideo && options.EnableHdrToneMapping && isHdrSource && !keepsHdr;
        bool encodeHevc = decision.TargetVideoCodec == VideoCodec.Hevc && (!wantsHdr || keepsHdr);

        bool gpuToneMapsSource = !decision.SourceIsTurned && !(gpuPipeline is { Type: HardwareAccelerationType.Nvidia } && IsHlg(hdrType));
        bool encoderTakesGpuFrames = encoder is null || HardwareArguments.KeepsFramesOnGpu(encoder);
        bool canTonemapOnGpu = gpuToneMapsSource && encoderTakesGpuFrames && (gpuPipeline is { Type: not HardwareAccelerationType.Nvidia }
            ? gpuPipeline.TonemapsOnGpu
            : host.CanUseGpuHdrTonemap);
        var resolvedTonemapQuality = ResolveTonemapQuality(options.HdrTonemapQuality, canTonemapOnGpu);
        var resolvedDownscale = ResolveDownscaleMode(options.HdrTranscodeDownscale, canTonemapOnGpu);
        bool downscaleForHdr = needsTonemap && resolvedDownscale == "Always";

        var scale = ScaleTarget.For(decision, downscaleForHdr);

        if (decoder is not null)
        {
            bool vulkan = gpuPipeline is not null && needsTonemap && UsesVulkanTonemap(gpuPipeline);
            args.AddRange(HardwareArguments.InitDevices(decoder, withVulkan: vulkan));
            args.AddRange(HardwareArguments.Decode(decoder, keepFramesOnGpu: gpuPipeline is not null));
            if (gpuPipeline is { Type: HardwareAccelerationType.Nvidia })
            {
                Flag("-filter_threads 0");
                Flag("-filter_complex_threads 0");
            }
        }

        if (launch.Seeks)
        {
            if (launch.FollowsKeyframes) Flag("-noaccurate_seek");
            Flag($"-ss {Seconds(launch.SeekSeconds)}");
        }
        Flag("-i"); args.Add(sourceFile);

        var externalSubtitle = burnIn ? SubtitleInput(decision.SelectedSubtitleExternalPath) : null;
        if (externalSubtitle is not null)
        {
            Flag("-isync 0");
            Flag("-i"); args.Add(externalSubtitle);
        }

        if (burnIn)
        {
            Flag("-filter_complex");
            args.Add(BurnInGraph(decision, externalSubtitle is not null, CpuFilters(options, needsTonemap, scale), UploadFilters(encoder, keepsHdr)));
            Flag("-map [v]");
        }
        else if (decision.SelectedVideoStreamIndex.HasValue)
        {
            Flag($"-map 0:{decision.SelectedVideoStreamIndex.Value}");
        }
        if (decision.SelectedAudioStreamIndex.HasValue)
        {
            Flag($"-map 0:{decision.SelectedAudioStreamIndex.Value}");
        }
        Flag("-sn");

        if (!encodingVideo)
        {
            Flag("-c:v copy");
        }
        else
        {
            if (encoder is not null)
            {
                args.AddRange(EncoderArguments(encoder, encodeHevc, options, decision));
                if (keepsHdr) args.AddRange(HdrOutputArguments(decision.OutputHdrType));
            }
            else
            {
                string swPreset = options.TranscodeQuality switch { 1 => "superfast", 2 => "medium", 3 => "veryslow", _ => "veryfast" };
                Flag(encodeHevc ? "-c:v libx265" : "-c:v libx264");
                Flag($"-preset {swPreset}");
            }

            if (!encodeHevc && gpuPipeline is null && encoder is null or { Type: HardwareAccelerationType.Nvidia })
            {
                Flag("-pix_fmt yuv420p");
            }

            Flag("-force_key_frames"); args.Add($"expr:gte(t,n_forced*{SegmentSeconds})");

            if (!burnIn)
            {
                var filters = gpuPipeline is not null
                    ? GpuFilters(gpuPipeline, options, host.HasJellyfinFfmpeg && gpuToneMapsSource, needsTonemap, isHdrSource, encodeHevc, scale, resolvedTonemapQuality)
                    : [.. CpuFilters(options, needsTonemap, scale), .. UploadFilters(encoder, keepsHdr)];
                if (filters.Count > 0)
                {
                    Flag("-vf"); args.Add(string.Join(",", filters));
                }
            }

            if (decision.BandwidthKbps > 0)
            {
                args.AddRange(RateArguments(encoder, decision.BandwidthKbps, encodeHevc));
            }
        }

        return args;
    }

    public static bool CopiesAudio(PlaybackDecisionVM decision) =>
        AudioCopyStrategy(decision)
        && (HlsAudio.CanCopy(decision.SourceAudioCodec) || (decision.CopiesFragmentedMp4Audio && HlsAudio.OnlyInFragmentedMp4(decision.SourceAudioCodec)));

    public static bool AudioCopyStrategy(PlaybackDecisionVM decision) =>
        decision.Decision == StreamingState.DirectPlay
        || decision.Decision == StreamingState.Remux
        || decision.AudioStrategy == "Copy"
        || decision.AudioStrategy == "DirectStream";

    public static bool CopiesVideo(PlaybackDecisionVM decision) =>
        decision.Decision == StreamingState.DirectPlay
        || decision.Decision == StreamingState.Remux
        || decision.VideoStrategy == "Copy"
        || decision.VideoStrategy == "DirectStream";

    public static string IntermediateFormat(PlaybackDecisionVM decision) =>
        decision.CopiesFragmentedMp4Audio && CopiesAudio(decision) && !HlsAudio.CanCopy(decision.SourceAudioCodec) ? "nut" : "mpegts";

    private static string Seconds(double seconds) => seconds.ToString("0.000", CultureInfo.InvariantCulture);

    public static bool KeepsHdr(PlaybackDecisionVM decision, TranscodeHardware? hardware) =>
        WantsHdr(decision)
        && hardware is { Encode: true, Accelerator.EncodesHdr: true };

    public static bool WantsHdr(PlaybackDecisionVM decision) =>
        !CopiesVideo(decision)
        && !decision.RequiresSubtitleBurnIn
        && decision.TargetVideoCodec == VideoCodec.Hevc
        && KeepsDynamicRange(decision.OutputHdrType)
        && KeepsDynamicRange(decision.SourceHdrType);

    public static bool KeepsDynamicRange(string? hdrType) =>
        !string.IsNullOrWhiteSpace(hdrType)
        && !string.Equals(hdrType, "SDR", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(hdrType, "None", StringComparison.OrdinalIgnoreCase);

    private static bool IsHlg(string? hdrType) => hdrType?.Contains("HLG", StringComparison.OrdinalIgnoreCase) == true;

    private static List<string> HdrOutputArguments(string? outputHdr) =>
    [
        "-profile:v", "main10",
        "-color_primaries", "bt2020",
        "-color_trc", IsHlg(outputHdr) ? "arib-std-b67" : "smpte2084",
        "-colorspace", "bt2020nc",
        "-color_range", "tv",
    ];

    private static List<string> EncoderArguments(HardwareAccelerator encoder, bool encodeHevc, TranscodeOptions options, PlaybackDecisionVM decision)
    {
        switch (encoder.Type)
        {
            case HardwareAccelerationType.Nvidia:
                var nvencPreset = options.TranscodeQuality switch { 1 => "p2", 2 => "p6", 3 => "p7", _ => "p4" };
                var nvenc = new List<string> { "-c:v", encodeHevc ? "hevc_nvenc" : "h264_nvenc", "-preset", nvencPreset, "-tune", "hq", "-forced-idr", "1" };
                if (options.EnableHevcOptimization && encodeHevc) nvenc.AddRange(["-rc", "vbr", "-cq", "28", "-qmin", "28", "-qmax", "34"]);
                return nvenc;
            case HardwareAccelerationType.QuickSync:
                var qsvPreset = options.TranscodeQuality switch { 1 => "veryfast", 2 => "slow", 3 => "veryslow", _ => "medium" };
                var qsv = new List<string> { "-c:v", encodeHevc ? "hevc_qsv" : "h264_qsv", "-preset", qsvPreset, "-forced_idr", "1" };
                if (decision.BandwidthKbps <= 0) qsv.AddRange(["-global_quality", "23"]);
                return qsv;
            case HardwareAccelerationType.Amf:
                return AmfArguments(encodeHevc, options, decision);
            case HardwareAccelerationType.Rockchip:
                var rkmpp = new List<string> { "-c:v", encodeHevc ? "hevc_rkmpp" : "h264_rkmpp" };
                if (decision.BandwidthKbps <= 0) rkmpp.AddRange(["-rc_mode", "CQP", "-qp_init", "23"]);
                return rkmpp;
            default:
                return ["-c:v", encodeHevc ? "hevc_vaapi" : "h264_vaapi"];
        }
    }

    private static List<string> AmfArguments(bool encodeHevc, TranscodeOptions options, PlaybackDecisionVM decision)
    {
        var quality = options.TranscodeQuality switch { 1 => "speed", 2 or 3 => "quality", _ => "balanced" };
        var amf = new List<string> { "-c:v", encodeHevc ? "hevc_amf" : "h264_amf", "-usage", "transcoding", "-quality", quality };
        if (encodeHevc) amf.AddRange(["-header_insertion_mode", "idr", "-gops_per_idr", "1"]);
        if (decision.BandwidthKbps <= 0) amf.AddRange(["-rc", "cqp", "-qp_i", "23", "-qp_p", "23"]);
        return amf;
    }

    public static List<string> RateArguments(HardwareAccelerator? encoder, int maxKbps, bool encodeHevc)
    {
        int target = TargetBitrate.FromCap(maxKbps);
        switch (encoder?.Type)
        {
            case null:
                return ["-maxrate", Kbps(maxKbps), "-bufsize", Kbps(maxKbps * 2)];
            case HardwareAccelerationType.QuickSync:
                if (!encodeHevc) target = Math.Max(target, QuickSyncMinimumH264Kbps);
                return ["-b:v", Kbps(target), "-maxrate", Kbps(Math.Max(maxKbps, target + 1)), "-rc_init_occupancy", Kbps(target * 2), "-bufsize", Kbps(target * 4)];
            case HardwareAccelerationType.Amf:
                return ["-rc", "vbr_peak", "-b:v", Kbps(target), "-maxrate", Kbps(maxKbps), "-bufsize", Kbps(maxKbps * 2)];
            case HardwareAccelerationType.Vaapi or HardwareAccelerationType.Rockchip:
                return ["-rc_mode", "VBR", "-b:v", Kbps(target), "-maxrate", Kbps(maxKbps), "-bufsize", Kbps(maxKbps * 2)];
            default:
                return ["-b:v", Kbps(target), "-maxrate", Kbps(maxKbps), "-bufsize", Kbps(maxKbps * 2)];
        }
    }

    private const int QuickSyncMinimumH264Kbps = 1000;

    private static string Kbps(int value) => value.ToString(CultureInfo.InvariantCulture) + "k";

    private static bool UsesVulkanTonemap(HardwareAccelerator gpu) =>
        gpu.Type != HardwareAccelerationType.Nvidia && gpu.Vendor != GpuVendor.Intel && gpu.HasVulkanInterop;

    private static List<string> GpuFilters(
        HardwareAccelerator gpu,
        TranscodeOptions options,
        bool hasCudaTonemap,
        bool needsTonemap,
        bool isHdrSource,
        bool encodeHevc,
        ScaleTarget? scale,
        string tonemapQuality)
    {
        var chain = new List<string>();
        if (gpu.Type == HardwareAccelerationType.Rockchip)
        {
            var sizing = scale is { } rga ? $"{rga.Sized}:" : string.Empty;
            if (needsTonemap)
            {
                chain.AddRange([$"scale_rkrga={sizing}format=p010", "hwdownload", "format=p010le", BuildHdrTonemapCpuChain(tonemapQuality, options.TonemappingAlgorithm), "format=nv12"]);
            }
            else
            {
                chain.Add($"scale_rkrga={sizing}format=nv12");
            }
            return chain;
        }

        if (gpu.QuickSyncOnWindows)
        {
            var sizing = scale is { } qsv ? $"{qsv.QuickSync}:" : string.Empty;
            var format = needsTonemap || !(encodeHevc && isHdrSource) ? "nv12" : "p010";
            chain.Add(needsTonemap ? $"vpp_qsv={sizing}format={format}:tonemap=1" : $"vpp_qsv={sizing}format={format}");
            return chain;
        }

        if (gpu.Type == HardwareAccelerationType.Nvidia)
        {
            if (needsTonemap && scale is { } tonemapScale) chain.Add($"scale_cuda={tonemapScale.Cuda}:format=p010le");
            if (needsTonemap && hasCudaTonemap)
            {
                chain.Add($"tonemap_cuda=tonemap={options.TonemappingAlgorithm}:format=nv12:peak=1000");
            }
            else if (needsTonemap)
            {
                chain.AddRange(["hwdownload", "format=p010le", BuildHdrTonemapCpuChain(tonemapQuality, options.TonemappingAlgorithm)]);
            }
            else
            {
                chain.Add($"scale_cuda={scale?.Cuda ?? "iw:ih"}:format={(encodeHevc ? "p010le" : "nv12")}");
            }
            return chain;
        }

        if (needsTonemap && UsesVulkanTonemap(gpu))
        {
            chain.Add(HardwareArguments.VulkanTonemap(options.TonemappingAlgorithm, scale?.Sized));
        }
        else if (needsTonemap)
        {
            if (scale is { } vaapiScale) chain.Add($"scale_vaapi={vaapiScale.Sized}");
            if (gpu.Vendor == GpuVendor.Intel)
            {
                chain.Add("tonemap_vaapi=format=nv12:p=bt709:t=bt709:m=bt709");
            }
            else
            {
                chain.AddRange(["hwdownload", "format=p010le", BuildHdrTonemapCpuChain(tonemapQuality, options.TonemappingAlgorithm), "format=nv12", "hwupload"]);
            }
        }
        else
        {
            var format = encodeHevc && isHdrSource ? "p010" : "nv12";
            chain.Add(scale is { } sized ? $"scale_vaapi={sized.Sized}:format={format}" : $"scale_vaapi=format={format}");
        }

        if (gpu.Type == HardwareAccelerationType.QuickSync)
        {
            chain.AddRange(["hwmap=derive_device=qsv", "format=qsv"]);
        }
        return chain;
    }

    private static List<string> CpuFilters(TranscodeOptions options, bool needsTonemap, ScaleTarget? scale)
    {
        var chain = new List<string>();
        if (scale is { } cpuScale) chain.Add(cpuScale.Cpu);
        if (needsTonemap)
        {
            chain.Add($"zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap={options.TonemappingAlgorithm}:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p");
        }
        return chain;
    }

    private static List<string> UploadFilters(HardwareAccelerator? encoder, bool keepsHdr) => encoder?.Type switch
    {
        HardwareAccelerationType.Vaapi => [keepsHdr ? "format=p010le" : "format=nv12", "hwupload"],
        HardwareAccelerationType.QuickSync or HardwareAccelerationType.Rockchip => [keepsHdr ? "format=p010le" : "format=nv12"],
        HardwareAccelerationType.Amf => [keepsHdr ? "format=p010le" : "format=nv12"],
        _ => []
    };

    private const string SubtitleCanvasFit =
        "scale2ref=w='trunc(main_w*min(iw/main_w,ih/main_h)/2)*2':h='trunc(main_h*min(iw/main_w,ih/main_h)/2)*2'";

    private static string BurnInGraph(PlaybackDecisionVM decision, bool externalSubtitle, List<string> before, List<string> after)
    {
        var video = decision.SelectedVideoStreamIndex is { } videoIndex ? $"0:{videoIndex}" : "0:v:0";
        var subtitle = externalSubtitle
            ? "1:s:0"
            : decision.SelectedSubtitleStreamIndex is { } subtitleIndex ? $"0:{subtitleIndex}" : "0:s:0";

        var graph = new StringBuilder();
        var main = video;
        if (before.Count > 0)
        {
            graph.Append('[').Append(video).Append(']').AppendJoin(',', before).Append("[main];");
            main = "main";
        }
        graph.Append('[').Append(subtitle).Append("][").Append(main).Append(']').Append(SubtitleCanvasFit).Append("[sub][base];");
        graph.Append("[base][sub]overlay=x=(W-w)/2:y=H-h:eof_action=pass:repeatlast=0");
        if (after.Count > 0) graph.Append(',').AppendJoin(',', after);
        return graph.Append("[v]").ToString();
    }

    public static string ConvertedAudioArguments(AudioCodec codec, int channels)
    {
        if (codec == AudioCodec.Aac) return channels > 2 ? $"-c:a aac -ac {channels} -b:a 384k" : "-c:a aac -ac 2 -b:a 192k";
        return channels > 2
            ? $"-c:a ac3 -ac {Math.Min(channels, HlsAudio.DolbyDigitalChannels)} -b:a 640k"
            : "-c:a ac3 -ac 2 -b:a 192k";
    }

    public static string? SubtitleInput(string? externalPath)
    {
        if (string.IsNullOrWhiteSpace(externalPath)) return null;
        if (!string.Equals(Path.GetExtension(externalPath), ".sub", StringComparison.OrdinalIgnoreCase)) return externalPath;

        return new[] { ".idx", ".IDX" }
            .Select(extension => Path.ChangeExtension(externalPath, extension))
            .FirstOrDefault(File.Exists) ?? externalPath;
    }

    private static string ResolveTonemapQuality(string setting, bool canTonemapOnGpu)
    {
        if (!string.Equals(setting, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            return setting;
        }
        return canTonemapOnGpu ? "Quality" : "Fast";
    }

    private static string ResolveDownscaleMode(string setting, bool canTonemapOnGpu)
    {
        if (!string.Equals(setting, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            return setting;
        }
        return canTonemapOnGpu ? "Never" : "Always";
    }

    private static string BuildHdrTonemapCpuChain(string quality, string algorithm)
    {
        switch (quality)
        {
            case "Off":
                return "format=yuv420p";
            case "Fast":
                return "zscale=p=bt709:t=bt709:m=bt709:r=tv:d=ordered,format=yuv420p";
            case "Quality":
            default:
                return $"zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap={algorithm}:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p";
        }
    }
}
