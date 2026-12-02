using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Worker.SelfTest;

namespace Vora.Worker.Tests.SelfTest;

public sealed class TranscodeTestTests : IDisposable
{
    private const string Source = "/tmp/vora-worker/self-test/source.mkv";
    private const string Target = "/tmp/vora-worker/self-test";

    private static readonly HardwareAccelerator Nvidia = new(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-worker-segments-" + Guid.NewGuid().ToString("N"));

    public TranscodeTestTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void The_decision_is_the_one_the_server_makes_for_a_720p_h264_transcode()
    {
        var mediaItemId = Guid.NewGuid();

        var decision = TranscodeTest.Decision(mediaItemId, 10.02);

        decision.MediaItemId.Should().Be(mediaItemId);
        decision.Decision.Should().Be(StreamingState.Transcode);
        decision.VideoStrategy.Should().Be("Transcode");
        decision.AudioStrategy.Should().Be("Transcode");
        decision.TargetContainer.Should().Be("hls");
        decision.TargetVideoCodec.Should().Be(VideoCodec.H264);
        decision.TargetAudioCodec.Should().Be(AudioCodec.Aac);
        decision.TargetAudioChannels.Should().Be(2);
        decision.OutputHdrType.Should().Be("SDR");
        (decision.OutputWidth, decision.OutputHeight).Should().Be((1280, 720));
        (decision.SourceWidth, decision.SourceHeight).Should().Be((1920, 1080));
        (decision.SelectedVideoStreamIndex, decision.SelectedAudioStreamIndex).Should().Be((0, 1));
        decision.SourceDurationSeconds.Should().Be(10.02);
        decision.StartPositionSeconds.Should().Be(0);
        PlaybackArguments.CopiesVideo(decision).Should().BeFalse();
    }

    [Fact]
    public void The_job_uses_the_servers_even_four_second_plan_names_and_default_options()
    {
        var decision = TranscodeTest.Decision(Guid.NewGuid(), 10.02);
        var plan = TranscodeTest.Plan(decision);

        var cpu = TranscodeTest.Job(decision, Source, Target, plan, encoder: null);
        var gpu = TranscodeTest.Job(decision, Source, Target, plan, Nvidia);

        plan.Count.Should().Be(3);
        plan.FollowsKeyframes.Should().BeFalse();
        cpu.Launch.Should().Be(SegmentLaunch.Uniform(0));
        cpu.SegmentPattern.Should().Be(Path.Combine(Target, $"{decision.MediaItemId}_%d.ts"));
        cpu.InternalPlaylistPath.Should().Be(Path.Combine(Target, $"_ffmpeg_{decision.MediaItemId}.m3u8"));
        cpu.Options.Should().Be(TranscodeOptions.From(new ServerSetting()));
        cpu.Hardware.Should().BeNull();
        gpu.Hardware.Should().Be(new TranscodeHardware(Nvidia, Encode: true));
    }

    [Fact]
    public void The_cpu_job_builds_the_servers_arguments_for_a_scaled_h264_and_aac_transcode()
    {
        var decision = TranscodeTest.Decision(Guid.NewGuid(), 10);
        var job = TranscodeTest.Job(decision, Source, Target, TranscodeTest.Plan(decision), encoder: null);

        using var run = new LocalTranscodeExecutor(NullLogger.Instance).Prepare(job);

        var arguments = string.Join(" ", run.Arguments);
        arguments.Should().Contain($"-i {Source} -map 0:0 -map 0:1 -sn -c:v libx264 -preset veryfast");
        arguments.Should().Contain("-vf scale=1280:720 -maxrate 4000k -bufsize 8000k -c:a aac -ac 2 -b:a 192k");
        arguments.Should().Contain("-f hls -hls_time 4 -hls_playlist_type vod");
        arguments.Should().Contain("-start_number 0");
        arguments.Should().NotContain("-hwaccel");
    }

    [Fact]
    public void The_nvidia_job_decodes_scales_and_encodes_on_the_gpu()
    {
        var decision = TranscodeTest.Decision(Guid.NewGuid(), 10);
        var job = TranscodeTest.Job(decision, Source, Target, TranscodeTest.Plan(decision), Nvidia);

        using var run = new LocalTranscodeExecutor(NullLogger.Instance).Prepare(job);

        var arguments = string.Join(" ", run.Arguments);
        arguments.Should().StartWith("-hwaccel cuda -hwaccel_output_format cuda");
        arguments.Should().Contain("-c:v h264_nvenc");
        arguments.Should().Contain("-vf scale_cuda=1280:720:format=nv12 -b:v 3400k -maxrate 4000k -bufsize 8000k");
    }

    [Fact]
    public void Only_finished_segments_of_this_run_are_counted()
    {
        var mediaItemId = Guid.NewGuid();
        foreach (var name in new[] { $"{mediaItemId}_0.ts", $"{mediaItemId}_1.ts", $"{mediaItemId}_2.ts.tmp", $"{mediaItemId}.m3u8", $"{Guid.NewGuid()}_0.ts", $"{mediaItemId}_x.ts" })
        {
            File.WriteAllText(Path.Combine(_root, name), "x");
        }

        TranscodeTest.CountSegments(_root, mediaItemId).Should().Be(2);
    }

    [Fact]
    public void The_stderr_tail_is_ffmpegs_last_twelve_lines()
    {
        var stderr = string.Join("\r\n", Enumerable.Range(1, 20).Select(line => $"line {line}")) + "\r\n";

        TranscodeTest.Tail(stderr).Should().Equal(Enumerable.Range(9, 12).Select(line => $"line {line}"));
        TranscodeTest.Tail(null).Should().BeEmpty();
    }

    [Fact]
    public void A_zero_reading_is_not_a_measurement()
    {
        TranscodeTest.Measured(0).Should().BeNull("FFmpeg reports fps=0 until a run has lasted a second");
        TranscodeTest.Measured(null).Should().BeNull();
        TranscodeTest.Measured(88.4).Should().Be(88.4);
    }

    [Fact]
    public void The_test_clip_is_a_1080p_h264_and_aac_matroska_file_with_video_then_audio()
    {
        var arguments = string.Join(" ", TestClip.Arguments("source.mkv"));

        arguments.Should().Contain("-f lavfi -i testsrc2=size=1920x1080:rate=30 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 10");
        arguments.Should().Contain("-map 0:v:0 -map 1:a:0 -c:v libx264");
        arguments.Should().Contain("-c:a aac -ac 2");
        arguments.Should().EndWith("source.mkv");
    }
}
