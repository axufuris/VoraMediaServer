using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using static Vora.Application.Tests.Iptv.TransportStreamSample;

namespace Vora.Application.Tests.Iptv;

public class HlsLiveFeedTests
{
    private const int Frames = 128;
    private const long SegmentTicks = Frames * FrameTicks;
    private const string Live = "https://cdn.example.com/live/channel.m3u8";

    private sealed class Received(int cancelAfterWrites, CancellationTokenSource cancel) : MemoryStream
    {
        private int _writes;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer, cancellationToken);
            if (++_writes == cancelAfterWrites) await cancel.CancelAsync();
        }
    }

    private static HlsLiveFeed Feed(StubUpstream upstream) =>
        new(upstream, IptvRequestPolicy.None, Substitute.For<ILiveSegmentRemuxer>(), NullLogger.Instance);

    private static string Playlist(long firstSequence, int count, bool ended, string? key = null)
    {
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXT-X-MEDIA-SEQUENCE:{firstSequence}\n");
        if (key is not null) playlist.Append($"#EXT-X-KEY:METHOD=AES-128,URI=\"{key}\"\n");
        for (var index = 0; index < count; index++) playlist.Append($"#EXTINF:4.267,\nseg_{firstSequence + index}.ts\n");
        if (ended) playlist.Append("#EXT-X-ENDLIST\n");
        return playlist.ToString();
    }

    private static Func<Uri, bool> Path(string name) => uri => uri.AbsolutePath.EndsWith("/" + name, StringComparison.Ordinal);

    [Fact]
    public async Task A_segment_that_cannot_be_read_is_skipped_and_the_next_one_follows_without_a_hole()
    {
        var start = 400 * TransportStreamJoiner.ClockRate;
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), Playlist(0, 4, ended: true), "application/vnd.apple.mpegurl")
            .OnBytes(Path("seg_0.ts"), Segment(start, Frames), "video/mp2t")
            .OnBytes(Path("seg_1.ts"), Segment(start + SegmentTicks, Frames), "video/mp2t")
            .OnBytes(Path("seg_3.ts"), Segment(start + 3 * SegmentTicks, Frames), "video/mp2t");
        using var output = new MemoryStream();

        await Feed(upstream).CopyToAsync(Live, null, output, TestContext.Current.CancellationToken);

        var video = Timestamps(output.ToArray()).Where(pes => pes.Pid == VideoPid).Select(pes => pes.Decode ?? 0).ToList();
        video.Should().HaveCount(3 * Frames);
        video.Zip(video.Skip(1)).Select(pair => pair.Second - pair.First).Max().Should().BeLessThanOrEqualTo(FrameTicks + ReorderTicks, "the missing segment leaves no hole");
        upstream.Requests.Select(request => request.RequestUri?.AbsolutePath).Should().Contain("/live/seg_2.ts");
    }

    [Fact]
    public async Task Encrypted_segments_are_decrypted_with_the_key_and_their_number_as_the_iv()
    {
        var key = RandomNumberGenerator.GetBytes(16);
        var plain = new[] { Segment(TransportStreamJoiner.ClockRate, Frames), Segment(TransportStreamJoiner.ClockRate + SegmentTicks, Frames) };
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), Playlist(41, 2, ended: true, key: "https://keys.example.com/k.key"), "application/vnd.apple.mpegurl")
            .OnBytes(Path("k.key"), key, "application/octet-stream")
            .OnBytes(Path("seg_41.ts"), Encrypt(plain[0], key, 41), "video/mp2t")
            .OnBytes(Path("seg_42.ts"), Encrypt(plain[1], key, 42), "video/mp2t");
        using var output = new MemoryStream();

        await Feed(upstream).CopyToAsync(Live, null, output, TestContext.Current.CancellationToken);

        output.Length.Should().Be(plain[0].Length + plain[1].Length);
        Timestamps(output.ToArray()).Count(pes => pes.Pid == VideoPid).Should().Be(2 * Frames);
        upstream.Requests.Count(request => request.RequestUri?.AbsolutePath == "/k.key").Should().Be(1, "the key is fetched once");
    }

    [Fact]
    public async Task A_live_playlist_is_read_from_three_segments_before_its_end()
    {
        var upstream = new StubUpstream().On(Path("channel.m3u8"), Playlist(100, 6, ended: false), "application/vnd.apple.mpegurl");
        for (var sequence = 100; sequence < 106; sequence++)
        {
            upstream.OnBytes(Path($"seg_{sequence}.ts"), Segment(TransportStreamJoiner.ClockRate + (sequence - 100) * SegmentTicks, Frames), "video/mp2t");
        }
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var output = new Received(3, cancel);

        var copying = () => Feed(upstream).CopyToAsync(Live, null, output, cancel.Token);

        await copying.Should().ThrowAsync<OperationCanceledException>();
        upstream.Requests.Select(request => request.RequestUri?.AbsolutePath).Where(path => path?.EndsWith(".ts", StringComparison.Ordinal) == true)
            .Should().Equal("/live/seg_103.ts", "/live/seg_104.ts", "/live/seg_105.ts");
    }

    private sealed class Pairing : ILiveSegmentRemuxer
    {
        public List<(byte[] Video, byte[]? Audio)> Calls { get; } = [];

        public Task<byte[]?> ToTransportStreamAsync(LiveSegmentPart video, LiveSegmentPart? audio, CancellationToken cancellationToken = default)
        {
            Calls.Add(([.. video.Initialization ?? [], .. video.Data], audio is null ? null : [.. audio.Initialization ?? [], .. audio.Data]));
            return Task.FromResult<byte[]?>(Segment(TransportStreamJoiner.ClockRate + (Calls.Count - 1) * SegmentTicks, Frames));
        }
    }

    [Fact]
    public async Task Undated_video_segments_are_remuxed_with_the_audio_segment_of_the_same_number()
    {
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXT-X-MAP:URI=\"v.mp4\"\n#EXTINF:4,\nv_7.m4s\n#EXTINF:4,\nv_8.m4s\n#EXT-X-ENDLIST\n", "application/vnd.apple.mpegurl")
            .On(Path("audio.m3u8"), "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-MAP:URI=\"a.mp4\"\n#EXTINF:4,\na_7.m4s\n#EXTINF:4,\na_8.m4s\n#EXT-X-ENDLIST\n", "application/vnd.apple.mpegurl")
            .OnBytes(Path("v.mp4"), [10], "video/mp4")
            .OnBytes(Path("v_7.m4s"), [17], "video/mp4")
            .OnBytes(Path("v_8.m4s"), [18], "video/mp4")
            .OnBytes(Path("a.mp4"), [20], "audio/mp4")
            .OnBytes(Path("a_7.m4s"), [27], "audio/mp4")
            .OnBytes(Path("a_8.m4s"), [28], "audio/mp4");
        var remuxer = new Pairing();
        using var output = new MemoryStream();

        await new HlsLiveFeed(upstream, IptvRequestPolicy.None, remuxer, NullLogger.Instance)
            .CopyToAsync(Live, "https://cdn.example.com/live/audio.m3u8", output, TestContext.Current.CancellationToken);

        remuxer.Calls.Select(call => call.Video).Should().BeEquivalentTo(new[] { new byte[] { 10, 17 }, new byte[] { 10, 18 } }, options => options.WithStrictOrdering());
        remuxer.Calls.Select(call => call.Audio).Should().BeEquivalentTo(new[] { new byte[] { 20, 27 }, new byte[] { 20, 28 } }, options => options.WithStrictOrdering());
        Timestamps(output.ToArray()).Count(pes => pes.Pid == VideoPid).Should().Be(2 * Frames, "both remuxed segments are joined");
        upstream.Requests.Count(request => request.RequestUri?.AbsolutePath == "/live/v.mp4").Should().Be(1, "the init section is fetched once");
    }

    [Fact]
    public void Packed_audio_carries_its_start_in_an_id3_timestamp()
    {
        byte[] owner = [.. "com.apple.streaming.transportStreamTimestamp"u8, 0];
        byte[] timestamp = [0, 0, 0, 0, 0x5E, 0x23, 0x05, 0x78];
        var frameSize = owner.Length + timestamp.Length;
        byte[] tag = [(byte)'I', (byte)'D', (byte)'3', 4, 0, 0, 0, 0, 0, (byte)(10 + frameSize), (byte)'P', (byte)'R', (byte)'I', (byte)'V', 0, 0, 0, (byte)frameSize, 0, 0, .. owner, .. timestamp, 0xFF, 0xF1];

        PackedAudio.StartTicks(tag).Should().Be(0x5E230578);
        PackedAudio.StartTicks([0xFF, 0xF1, 0x50, 0x80, 0x02, 0x1F, 0xFC]).Should().BeNull("plain ADTS has no tag");
    }

    private static byte[] Encrypt(byte[] plain, byte[] key, long sequence)
    {
        var iv = new byte[16];
        for (var index = 0; index < 8; index++) iv[15 - index] = (byte)(sequence >> (8 * index));
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(plain, iv, PaddingMode.PKCS7);
    }

    private sealed class Captions : ILiveCaptionSink
    {
        public long? Start { get; private set; }
        public List<LiveCaptionCue> Cues { get; } = [];

        public void Started(long joinedVideoStart) => Start ??= joinedVideoStart;

        public void Add(IReadOnlyList<LiveCaptionCue> cues) => Cues.AddRange(cues);
    }

    [Fact]
    public async Task Subtitle_segments_are_read_beside_their_video_and_put_on_the_joined_clock()
    {
        var start = 400 * TransportStreamJoiner.ClockRate;
        const string subtitles = "#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:4.267,\nsub_0.vtt\n#EXTINF:4.267,\nsub_1.vtt\n#EXT-X-ENDLIST\n";
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), Playlist(0, 2, ended: true), "application/vnd.apple.mpegurl")
            .On(Path("subs.m3u8"), subtitles, "application/vnd.apple.mpegurl")
            .OnBytes(Path("seg_0.ts"), Segment(start, Frames), "video/mp2t")
            .OnBytes(Path("seg_1.ts"), Segment(start + SegmentTicks, Frames), "video/mp2t")
            .On(Path("sub_0.vtt"), "WEBVTT\n\n00:06:41.000 --> 00:06:42.000 line:90%\nOn the channel clock\n", "text/vtt")
            .On(Path("sub_1.vtt"), "WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:36000000,LOCAL:00:00:00.000\n\n00:00:05.500 --> 00:00:06.000\nMapped\n", "text/vtt");
        var captions = new Captions();
        using var output = new MemoryStream();

        await Feed(upstream).CopyToAsync(Live, null, output, TestContext.Current.CancellationToken, "https://cdn.example.com/live/subs.m3u8", captions);

        var second = TransportStreamJoiner.ClockRate;
        captions.Start.Should().Be(10 * second + ReorderTicks);
        captions.Cues.Should().Equal(
            new LiveCaptionCue(11 * second, 12 * second, "line:90%", "On the channel clock"),
            new LiveCaptionCue(15 * second + second / 2, 16 * second, string.Empty, "Mapped"));
    }

    [Fact]
    public async Task Without_a_caption_sink_the_subtitle_playlist_is_never_asked_for()
    {
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), Playlist(0, 1, ended: true), "application/vnd.apple.mpegurl")
            .OnBytes(Path("seg_0.ts"), Segment(400 * TransportStreamJoiner.ClockRate, Frames), "video/mp2t");
        using var output = new MemoryStream();

        await Feed(upstream).CopyToAsync(Live, null, output, TestContext.Current.CancellationToken, "https://cdn.example.com/live/subs.m3u8");

        upstream.Requests.Select(request => request.RequestUri?.AbsolutePath).Should().NotContain("/live/subs.m3u8");
    }

    private static string Dated(long firstSequence, string prefix, string extension) =>
        $"#EXTM3U\n#EXT-X-TARGETDURATION:5\n#EXT-X-MEDIA-SEQUENCE:{firstSequence}\n#EXT-X-PROGRAM-DATE-TIME:2026-12-04T00:09:38.899Z\n#EXTINF:5,\n{prefix}{firstSequence}.{extension}\n#EXTINF:5,\n{prefix}{firstSequence + 1}.{extension}\n#EXT-X-ENDLIST\n";

    [Fact]
    public async Task Audio_and_subtitle_segments_numbered_apart_from_the_video_are_paired_with_it_by_date()
    {
        var upstream = new StubUpstream()
            .On(Path("channel.m3u8"), Dated(7, "v_", "ts"), "application/vnd.apple.mpegurl")
            .On(Path("audio.m3u8"), Dated(8, "a_", "ts"), "application/vnd.apple.mpegurl")
            .On(Path("subs.m3u8"), Dated(6, "s_", "vtt"), "application/vnd.apple.mpegurl")
            .OnBytes(Path("v_7.ts"), [17], "video/mp2t")
            .OnBytes(Path("v_8.ts"), [18], "video/mp2t")
            .OnBytes(Path("a_8.ts"), [27], "video/mp2t")
            .OnBytes(Path("a_9.ts"), [28], "video/mp2t")
            .On(Path("s_6.vtt"), "WEBVTT\n\n00:00:01.500 --> 00:00:02.000\nFirst\n", "text/vtt")
            .On(Path("s_7.vtt"), "WEBVTT\n\n00:00:07.000 --> 00:00:07.500\nSecond\n", "text/vtt");
        var remuxer = new Pairing();
        var captions = new Captions();
        using var output = new MemoryStream();

        await new HlsLiveFeed(upstream, IptvRequestPolicy.None, remuxer, NullLogger.Instance)
            .CopyToAsync(Live, "https://cdn.example.com/live/audio.m3u8", output, TestContext.Current.CancellationToken, "https://cdn.example.com/live/subs.m3u8", captions);

        remuxer.Calls.Select(call => call.Video).Should().BeEquivalentTo(new[] { new byte[] { 17 }, new byte[] { 18 } }, options => options.WithStrictOrdering());
        remuxer.Calls.Select(call => call.Audio).Should().BeEquivalentTo(new[] { new byte[] { 27 }, new byte[] { 28 } }, options => options.WithStrictOrdering());
        var second = TransportStreamJoiner.ClockRate;
        captions.Cues.Should().Equal(
            new LiveCaptionCue(10 * second + second / 2, 11 * second, string.Empty, "First"),
            new LiveCaptionCue(16 * second, 16 * second + second / 2, string.Empty, "Second"));
    }
}
