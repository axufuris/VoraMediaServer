using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class LiveSegmentRemuxerTests : IDisposable
{
    private const double SegmentSeconds = 2;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-remux-" + Guid.NewGuid().ToString("N"));
    private readonly FfmpegSegmentRemuxer _remuxer = new(NullLogger<FfmpegSegmentRemuxer>.Instance);

    public LiveSegmentRemuxerTests()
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

    [Fact]
    public async Task A_fragmented_mp4_video_segment_and_its_audio_segment_become_one_transport_stream_on_their_own_clock()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=8",
            "-f", "lavfi", "-i", "sine=duration=8",
            "-map", "0:v", "-map", "1:a",
            "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-force_key_frames", "expr:gte(t,n_forced*2)",
            "-c:a", "aac",
            "-f", "hls", "-hls_time", "2", "-hls_playlist_type", "vod", "-hls_segment_type", "fmp4",
            "-var_stream_map", "v:0,agroup:aud a:0,agroup:aud", "-master_pl_name", "master.m3u8",
            "-hls_fmp4_init_filename", "init.mp4",
            "-hls_segment_filename", MuxerPath.For(Path.Combine(_root, "stream_%v", "seg_%d.m4s")), MuxerPath.For(Path.Combine(_root, "stream_%v", "index.m3u8")));

        var video = new LiveSegmentPart(await File.ReadAllBytesAsync(Path.Combine(_root, "stream_0", "seg_2.m4s"), cancellationToken), await File.ReadAllBytesAsync(Path.Combine(_root, "stream_0", "init_0.mp4"), cancellationToken));
        var audio = new LiveSegmentPart(await File.ReadAllBytesAsync(Path.Combine(_root, "stream_1", "seg_2.m4s"), cancellationToken), await File.ReadAllBytesAsync(Path.Combine(_root, "stream_1", "init_1.mp4"), cancellationToken));

        var stream = await _remuxer.ToTransportStreamAsync(video, audio, cancellationToken);

        stream.Should().NotBeNull();
        var contents = TransportStreamJoiner.Probe(stream ?? []);
        contents.Should().Be(new TransportStreamJoiner.Contents(HasVideo: true, HasAudio: true, Aligned: true));
        var (videoStart, audioStart) = FirstTimestamps(stream ?? []);
        videoStart.Should().BeApproximately(2 * SegmentSeconds, 0.2, "the third segment starts four seconds in");
        audioStart.Should().BeApproximately(videoStart, 0.1);
    }

    [Fact]
    public async Task Packed_audio_is_placed_at_the_time_in_its_id3_tag()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var videoFile = Path.Combine(_root, "video.ts");
        var audioFile = Path.Combine(_root, "audio.aac");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=2",
            "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-output_ts_offset", "300", "-f", "mpegts", videoFile);
        await FfmpegTool.RunAsync(cancellationToken, "-f", "lavfi", "-i", "sine=duration=2", "-c:a", "aac", "-f", "adts", audioFile);
        var videoStart = FirstTimestamps(await File.ReadAllBytesAsync(videoFile, cancellationToken)).Video;
        var packed = Id3Timestamp((long)Math.Round(videoStart * TransportStreamJoiner.ClockRate)).Concat(await File.ReadAllBytesAsync(audioFile, cancellationToken)).ToArray();

        var stream = await _remuxer.ToTransportStreamAsync(new LiveSegmentPart(await File.ReadAllBytesAsync(videoFile, cancellationToken)), new LiveSegmentPart(packed), cancellationToken);

        stream.Should().NotBeNull();
        var (video, audio) = FirstTimestamps(stream ?? []);
        video.Should().BeApproximately(videoStart, 0.001);
        audio.Should().BeApproximately(videoStart, 0.05, "the sound starts where its tag says, not at zero");
    }

    private static byte[] Id3Timestamp(long ticks)
    {
        byte[] owner = [.. "com.apple.streaming.transportStreamTimestamp"u8, 0];
        var timestamp = new byte[8];
        for (var index = 0; index < 8; index++) timestamp[7 - index] = (byte)(ticks >> (8 * index));
        var frameSize = owner.Length + timestamp.Length;
        return [(byte)'I', (byte)'D', (byte)'3', 4, 0, 0, 0, 0, 0, (byte)(10 + frameSize), (byte)'P', (byte)'R', (byte)'I', (byte)'V', 0, 0, 0, (byte)frameSize, 0, 0, .. owner, .. timestamp];
    }

    private static (double Video, double Audio) FirstTimestamps(byte[] stream)
    {
        double? video = null, audio = null;
        var programMap = -1;
        var kinds = new Dictionary<int, byte>();
        for (var at = 0; at + 188 <= stream.Length; at += 188)
        {
            var pid = ((stream[at + 1] & 0x1F) << 8) | stream[at + 2];
            var control = (stream[at + 3] >> 4) & 3;
            if ((stream[at + 1] & 0x40) == 0 || (control & 1) == 0) continue;
            var payload = (control & 2) != 0 ? at + 5 + stream[at + 4] : at + 4;
            if (pid == 0)
            {
                var section = payload + 1 + stream[payload];
                programMap = ((stream[section + 10] & 0x1F) << 8) | stream[section + 11];
            }
            else if (pid == programMap)
            {
                var section = payload + 1 + stream[payload];
                var end = section + 3 + (((stream[section + 1] & 0x0F) << 8) | stream[section + 2]) - 4;
                for (var entry = section + 12 + (((stream[section + 10] & 0x0F) << 8) | stream[section + 11]); entry + 5 <= end; entry += 5 + (((stream[entry + 3] & 0x0F) << 8) | stream[entry + 4]))
                {
                    kinds[((stream[entry + 1] & 0x1F) << 8) | stream[entry + 2]] = stream[entry];
                }
            }
            else if (kinds.TryGetValue(pid, out var kind) && stream[payload] == 0 && stream[payload + 1] == 0 && stream[payload + 2] == 1 && (stream[payload + 7] & 0x80) != 0)
            {
                var seconds = (((long)(stream[payload + 9] & 0x0E) << 29) | ((long)stream[payload + 10] << 22) | ((long)(stream[payload + 11] & 0xFE) << 14) | ((long)stream[payload + 12] << 7) | ((long)stream[payload + 13] >> 1)) / 90_000.0;
                if (kind == 0x1B) video = Math.Min(video ?? seconds, seconds);
                else if (kind == 0x0F) audio = Math.Min(audio ?? seconds, seconds);
            }
        }
        return (video ?? double.NaN, audio ?? double.NaN);
    }
}
