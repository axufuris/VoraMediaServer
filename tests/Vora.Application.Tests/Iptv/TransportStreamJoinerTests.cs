using Vora.Application.Iptv;
using static Vora.Application.Tests.Iptv.TransportStreamSample;

namespace Vora.Application.Tests.Iptv;

public class TransportStreamJoinerTests
{
    private const int Frames = 128;
    private const long SegmentTicks = Frames * FrameTicks;
    private const long StartTicks = 10 * TransportStreamJoiner.ClockRate;
    private const long Wrap = 1L << 33;

    private static byte[] Join(TransportStreamJoiner joiner, byte[] segment, bool discontinuity = false)
    {
        joiner.TryJoin(segment, discontinuity, out var joined).Should().BeTrue();
        return joined.ToArray();
    }

    private static long FirstVideoDecode(byte[] segment) =>
        Timestamps(segment).First(pes => pes.Pid == VideoPid).Decode ?? throw new InvalidOperationException("no DTS");

    private static long EndOf(byte[] segment)
    {
        var timestamps = Timestamps(segment);
        var video = timestamps.Where(pes => pes.Pid == VideoPid).Max(pes => pes.Presentation) + FrameTicks;
        var audio = timestamps.Where(pes => pes.Pid == AudioPid).Select(pes => pes.Presentation + AudioPesTicks).DefaultIfEmpty(0).Max();
        return Math.Max(video, audio);
    }

    [Fact]
    public void A_caption_time_on_the_channel_clock_moves_with_the_segment_it_came_with()
    {
        var joiner = new TransportStreamJoiner();
        var start = 1_000 * TransportStreamJoiner.ClockRate;
        joiner.OnJoinedClock(start).Should().BeNull("nothing is joined yet");

        Join(joiner, Segment(start, Frames));

        joiner.OnJoinedClock(start + TransportStreamJoiner.ClockRate).Should().Be(StartTicks + TransportStreamJoiner.ClockRate);
        joiner.VideoStart.Should().Be(StartTicks + ReorderTicks, "the first picture is shown after its decode time");
    }

    [Fact]
    public void After_a_clip_change_captions_follow_the_new_clip_and_the_first_picture_stays_where_the_session_began()
    {
        var joiner = new TransportStreamJoiner();
        var content = Join(joiner, Segment(500 * TransportStreamJoiner.ClockRate, Frames));
        var advertStart = 7 * TransportStreamJoiner.ClockRate;
        Join(joiner, Segment(advertStart, Frames), discontinuity: true);

        joiner.OnJoinedClock(advertStart + 900).Should().Be(EndOf(content) + 900);
        joiner.VideoStart.Should().Be(StartTicks + ReorderTicks);
    }

    [Fact]
    public void A_caption_time_written_past_the_33_bit_wrap_lands_beside_the_segment()
    {
        var joiner = new TransportStreamJoiner();
        var start = Wrap - TransportStreamJoiner.ClockRate;
        Join(joiner, Segment(start, Frames));

        joiner.OnJoinedClock(start + 2 * TransportStreamJoiner.ClockRate).Should().Be(StartTicks + 2 * TransportStreamJoiner.ClockRate);
        joiner.OnJoinedClock(TransportStreamJoiner.ClockRate).Should().Be(StartTicks + 2 * TransportStreamJoiner.ClockRate, "the same instant after the clock wrapped");
    }

    [Fact]
    public void The_first_picture_of_a_written_segment_is_read_from_its_presentation_times()
    {
        TransportStreamJoiner.FirstVideoPresentation(Segment(126_000, Frames)).Should().Be(126_000 + ReorderTicks);
        TransportStreamJoiner.FirstVideoPresentation(Segment(126_000, Frames, withAudio: true)[..(188 * 2)]).Should().BeNull("no picture in the program tables alone");
    }

    [Fact]
    public void A_continuous_stream_starts_at_ten_seconds_and_keeps_its_spacing()
    {
        var joiner = new TransportStreamJoiner();
        var first = Join(joiner, Segment(1_000 * TransportStreamJoiner.ClockRate, Frames));
        var second = Join(joiner, Segment(1_000 * TransportStreamJoiner.ClockRate + SegmentTicks, Frames));

        FirstVideoDecode(first).Should().Be(StartTicks);
        FirstVideoDecode(second).Should().Be(StartTicks + SegmentTicks);
        joiner.Realigned.Should().BeFalse();
        Timestamps(second).Where(pes => pes.Pid == AudioPid).First().Presentation.Should().Be(StartTicks + SegmentTicks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_clip_that_restarts_its_clock_is_placed_straight_after_the_previous_one(bool tagged)
    {
        var joiner = new TransportStreamJoiner();
        var content = Join(joiner, Segment(500 * TransportStreamJoiner.ClockRate, Frames));
        var advert = Join(joiner, Segment(TransportStreamJoiner.ClockRate, Frames, audioLead: 1_500), tagged);

        joiner.Realigned.Should().BeTrue();
        var advertTimestamps = Timestamps(advert);
        advertTimestamps.Min(pes => pes.Decode ?? pes.Presentation).Should().Be(EndOf(content));
        var videoStart = advertTimestamps.First(pes => pes.Pid == VideoPid).Decode;
        var audioStart = advertTimestamps.First(pes => pes.Pid == AudioPid).Presentation;
        (videoStart - audioStart).Should().Be(1_500, "the clip's own audio and video keep their relation");
    }

    [Fact]
    public void A_lost_segment_leaves_no_hole()
    {
        var joiner = new TransportStreamJoiner();
        var before = Join(joiner, Segment(200 * TransportStreamJoiner.ClockRate, Frames));
        joiner.MarkGap();
        var after = Join(joiner, Segment(200 * TransportStreamJoiner.ClockRate + 2 * SegmentTicks, Frames));

        FirstVideoDecode(after).Should().Be(EndOf(before));
    }

    [Fact]
    public void Audio_that_runs_past_the_video_is_not_overlapped_by_the_next_clip()
    {
        var joiner = new TransportStreamJoiner();
        var content = Join(joiner, Segment(300 * TransportStreamJoiner.ClockRate, Frames, audioTail: 30_000));
        var next = Join(joiner, Segment(TransportStreamJoiner.ClockRate, Frames), discontinuity: true);

        var lastAudio = Timestamps(content).Where(pes => pes.Pid == AudioPid).Max(pes => pes.Presentation);
        Timestamps(next).Where(pes => pes.Pid == AudioPid).Min(pes => pes.Presentation)
            .Should().BeGreaterThanOrEqualTo(lastAudio + AudioPesTicks, "the last audio packet holds four frames");
    }

    [Fact]
    public void The_33_bit_clock_wrapping_inside_a_clip_stays_continuous()
    {
        var joiner = new TransportStreamJoiner();
        var start = Wrap - SegmentTicks / 2;
        Join(joiner, Segment(start, Frames));
        var across = Join(joiner, Segment(start + SegmentTicks, Frames));

        joiner.Realigned.Should().BeFalse();
        FirstVideoDecode(across).Should().Be(StartTicks + SegmentTicks);
    }

    [Fact]
    public void Continuity_counters_carry_on_from_one_segment_to_the_next()
    {
        var joiner = new TransportStreamJoiner();
        var joined = Join(joiner, Segment(TransportStreamJoiner.ClockRate, Frames)).Concat(Join(joiner, Segment(TransportStreamJoiner.ClockRate, Frames), discontinuity: true)).ToArray();

        foreach (var pid in new[] { 0, VideoPid, AudioPid })
        {
            var counters = Packets(joined).Where(packet => packet.Pid == pid && packet.HasPayload).Select(packet => packet.ContinuityCounter).ToList();
            counters.Zip(counters.Skip(1)).Should().OnlyContain(pair => pair.Second == ((pair.First + 1) & 0x0F), $"PID {pid} counts on");
        }
    }

    [Fact]
    public void The_clock_reference_moves_with_the_timestamps()
    {
        var joiner = new TransportStreamJoiner();
        Join(joiner, Segment(500 * TransportStreamJoiner.ClockRate, Frames));
        var advert = Join(joiner, Segment(TransportStreamJoiner.ClockRate, Frames), discontinuity: true);

        Packets(advert).Single(packet => packet.ClockReference is not null).ClockReference.Should().Be(FirstVideoDecode(advert));
    }

    [Fact]
    public void Probing_tells_whether_a_segment_carries_audio()
    {
        TransportStreamJoiner.Probe(Segment(0, 30)).Should().Be(new TransportStreamJoiner.Contents(HasVideo: true, HasAudio: true));
        TransportStreamJoiner.Probe(Segment(0, 30, withAudio: false)).Should().Be(new TransportStreamJoiner.Contents(HasVideo: true, HasAudio: false));
    }

    [Fact]
    public void Something_that_is_not_a_transport_stream_is_refused()
    {
        var notTs = "<html>gone</html>"u8.ToArray().Concat(new byte[1000]).ToArray();

        TransportStreamJoiner.Probe(notTs).Should().BeNull();
        new TransportStreamJoiner().TryJoin(notTs, discontinuity: false, out _).Should().BeFalse();
    }

    [Fact]
    public void A_segment_with_leading_bytes_is_joined_from_its_first_packet()
    {
        var segment = new byte[] { 0x00, 0x01, 0x02 }.Concat(Segment(TransportStreamJoiner.ClockRate, 30)).ToArray();

        new TransportStreamJoiner().TryJoin(segment, discontinuity: false, out var joined).Should().BeTrue();

        joined.Offset.Should().Be(3);
        joined.Count.Should().Be(segment.Length - 3);
    }
}
