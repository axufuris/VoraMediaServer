using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using static Vora.Application.Tests.Iptv.TransportStreamSample;

namespace Vora.Application.Tests.Iptv;

public sealed class LiveCaptionTrackTests : IDisposable
{
    private const long Second = TransportStreamJoiner.ClockRate;
    private const int FramesPerSegment = 120;
    private const long SegmentTicks = FramesPerSegment * FrameTicks;
    private const long OutputStart = 126_000;
    private const long JoinedVideoStart = 900_000 + ReorderTicks;

    private static readonly LiveSubtitles English = new("https://cdn.example.com/subs.m3u8", "English", "en");

    private readonly string _session = Path.Combine(Path.GetTempPath(), "vora-captions-" + Guid.NewGuid().ToString("N"));

    public LiveCaptionTrackTests() => Directory.CreateDirectory(_session);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_session, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private LiveCaptionTrack Track() => new(_session, "index.m3u8", English, NullLogger.Instance);

    private void WriteSegment(int number, long outputStart) =>
        File.WriteAllBytes(Path.Combine(_session, $"seg_{number:000}.ts"), Segment(outputStart, FramesPerSegment));

    private void WritePlaylist(int firstSequence, IEnumerable<int> segments, int? discontinuityBefore = null)
    {
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:4\n#EXT-X-MEDIA-SEQUENCE:{firstSequence}\n");
        foreach (var number in segments)
        {
            if (number == discontinuityBefore) playlist.Append("#EXT-X-DISCONTINUITY\n");
            playlist.Append($"#EXTINF:4.000000,\nseg_{number:000}.ts\n");
        }
        File.WriteAllText(Path.Combine(_session, "index.m3u8"), playlist.ToString());
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_session, name));

    private static LiveCaptionCue Cue(double fromSeconds, double toSeconds, string text) =>
        new(JoinedVideoStart + (long)(fromSeconds * Second), JoinedVideoStart + (long)(toSeconds * Second), "align:start", text);

    [Fact]
    public async Task Each_video_segment_gets_a_webvtt_segment_holding_its_captions_on_the_output_clock()
    {
        var track = Track();
        var run = track.BeginRun();
        run.Started(JoinedVideoStart);
        run.Add([Cue(1, 2, "First line"), Cue(5, 6.5, "Second line"), Cue(7.5, 8.5, "Across the cut")]);
        for (var number = 0; number < 3; number++) WriteSegment(number, OutputStart + number * SegmentTicks);
        WritePlaylist(0, [0, 1, 2]);

        await track.UpdateAsync(TestContext.Current.CancellationToken);

        track.HasPlaylist.Should().BeTrue();
        Read("subs.m3u8").Should().Be("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:4\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:4.000000,\nsub_000.vtt\n#EXTINF:4.000000,\nsub_001.vtt\n#EXTINF:4.000000,\nsub_002.vtt\n");
        var firstPicture = OutputStart + ReorderTicks;
        Read("sub_000.vtt").Should().Be($"WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:{firstPicture},LOCAL:00:00:00.000\n\n00:00:01.000 --> 00:00:02.000 align:start\nFirst line\n");
        Read("sub_001.vtt").Should().Be($"WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:{firstPicture + SegmentTicks},LOCAL:00:00:00.000\n\n00:00:01.000 --> 00:00:02.500 align:start\nSecond line\n\n00:00:03.500 --> 00:00:04.000 align:start\nAcross the cut\n", "a caption across a cut is split there, so no player shows it twice");
        Read("sub_002.vtt").Should().Be($"WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:{firstPicture + 2 * SegmentTicks},LOCAL:00:00:00.000\n\n00:00:00.000 --> 00:00:00.500 align:start\nAcross the cut\n");
    }

    [Fact]
    public async Task A_restarted_ffmpeg_gets_its_own_clock_after_the_discontinuity()
    {
        var track = Track();
        var first = track.BeginRun();
        first.Started(JoinedVideoStart);
        first.Add([Cue(1, 2, "Before the restart")]);
        WriteSegment(0, OutputStart);
        WriteSegment(1, OutputStart + SegmentTicks);
        WritePlaylist(0, [0, 1]);
        await track.UpdateAsync(TestContext.Current.CancellationToken);

        var second = track.BeginRun();
        second.Started(JoinedVideoStart);
        second.Add([Cue(1, 2, "After the restart")]);
        WriteSegment(2, OutputStart);
        WritePlaylist(0, [0, 1, 2], discontinuityBefore: 2);
        await track.UpdateAsync(TestContext.Current.CancellationToken);

        Read("subs.m3u8").Should().Contain("#EXT-X-DISCONTINUITY\n#EXTINF:4.000000,\nsub_002.vtt\n");
        Read("sub_000.vtt").Should().Contain("00:00:01.000 --> 00:00:02.000 align:start\nBefore the restart\n");
        Read("sub_002.vtt").Should().Be($"WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:{OutputStart + ReorderTicks},LOCAL:00:00:00.000\n\n00:00:01.000 --> 00:00:02.000 align:start\nAfter the restart\n");
    }

    [Fact]
    public async Task A_run_without_subtitles_still_gets_empty_segments_so_the_playlists_line_up()
    {
        var track = Track();
        track.BeginRun();
        WriteSegment(0, OutputStart);
        WritePlaylist(0, [0]);

        await track.UpdateAsync(TestContext.Current.CancellationToken);

        Read("sub_000.vtt").Should().Be($"WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:{OutputStart + ReorderTicks},LOCAL:00:00:00.000\n");
    }

    [Fact]
    public async Task A_segment_not_yet_on_disk_ends_the_subtitle_playlist_until_it_arrives()
    {
        var track = Track();
        track.BeginRun().Started(JoinedVideoStart);
        WriteSegment(0, OutputStart);
        WritePlaylist(0, [0, 1]);

        await track.UpdateAsync(TestContext.Current.CancellationToken);
        Read("subs.m3u8").Should().EndWith("sub_000.vtt\n").And.NotContain("sub_001");

        WriteSegment(1, OutputStart + SegmentTicks);
        await track.UpdateAsync(TestContext.Current.CancellationToken);
        Read("subs.m3u8").Should().EndWith("sub_000.vtt\n#EXTINF:4.000000,\nsub_001.vtt\n");
    }

    [Fact]
    public async Task Segments_that_leave_a_rolling_window_take_their_subtitles_with_them()
    {
        var track = Track();
        track.BeginRun().Started(JoinedVideoStart);
        for (var number = 0; number < 4; number++) WriteSegment(number, OutputStart + number * SegmentTicks);
        WritePlaylist(0, [0, 1, 2]);
        await track.UpdateAsync(TestContext.Current.CancellationToken);

        WritePlaylist(2, [2, 3]);
        await track.UpdateAsync(TestContext.Current.CancellationToken);

        File.Exists(Path.Combine(_session, "sub_000.vtt")).Should().BeFalse();
        File.Exists(Path.Combine(_session, "sub_001.vtt")).Should().BeFalse();
        Read("subs.m3u8").Should().Contain("#EXT-X-MEDIA-SEQUENCE:2\n").And.Contain("sub_002.vtt").And.Contain("sub_003.vtt");
    }

    [Fact]
    public async Task A_caption_sent_twice_by_overlapping_upstream_segments_is_written_once()
    {
        var track = Track();
        var run = track.BeginRun();
        run.Started(JoinedVideoStart);
        run.Add([Cue(1, 2, "Once")]);
        run.Add([Cue(1, 2, "Once")]);
        WriteSegment(0, OutputStart);
        WritePlaylist(0, [0]);

        await track.UpdateAsync(TestContext.Current.CancellationToken);

        Read("sub_000.vtt").Split("Once").Should().HaveCount(2);
    }
}
