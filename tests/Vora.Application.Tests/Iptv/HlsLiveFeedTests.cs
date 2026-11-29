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
        new(upstream, IptvRequestPolicy.None, NullLogger.Instance);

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

        await Feed(upstream).CopyToAsync(Live, output, TestContext.Current.CancellationToken);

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

        await Feed(upstream).CopyToAsync(Live, output, TestContext.Current.CancellationToken);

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

        var copying = () => Feed(upstream).CopyToAsync(Live, output, cancel.Token);

        await copying.Should().ThrowAsync<OperationCanceledException>();
        upstream.Requests.Select(request => request.RequestUri?.AbsolutePath).Where(path => path?.EndsWith(".ts", StringComparison.Ordinal) == true)
            .Should().Equal("/live/seg_103.ts", "/live/seg_104.ts", "/live/seg_105.ts");
    }

    private static byte[] Encrypt(byte[] plain, byte[] key, long sequence)
    {
        var iv = new byte[16];
        for (var index = 0; index < 8; index++) iv[15 - index] = (byte)(sequence >> (8 * index));
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(plain, iv, PaddingMode.PKCS7);
    }
}
