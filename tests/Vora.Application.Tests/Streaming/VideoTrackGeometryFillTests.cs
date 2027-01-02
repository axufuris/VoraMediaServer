using Vora.Application.Analysis.Results;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;

namespace Vora.Application.Tests.Streaming;

public class VideoTrackGeometryFillTests
{
    private static MediaPartStreamInfoDto Part(string? hdrType, int? width = null, string filePath = "/movies/minions.mkv") => new()
    {
        Id = Guid.NewGuid(),
        FilePath = filePath,
        VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), StreamIndex = 0, Codec = "hevc", HdrType = hdrType, Width = width, Height = width is null ? null : 1540 }],
    };

    [Fact]
    public void A_part_scanned_before_sizes_were_stored_is_read_again()
    {
        VideoTrackGeometryFill.IsMissing(Part("HDR10")).Should().BeTrue();
        VideoTrackGeometryFill.IsMissing(Part("HDR10", width: 3840)).Should().BeFalse();
        VideoTrackGeometryFill.IsMissing(Part("HDR10", filePath: "")).Should().BeFalse();
    }

    [Fact]
    public void Stores_the_size_and_frame_rate_the_probe_found()
    {
        var part = Part("HDR10Plus");

        var updates = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 3840, 1540, 23.976, "HDR10")]);

        var track = part.VideoTracks[0];
        updates.Should().Equal(new VideoTrackGeometry(track.Id, 3840, 1540, 23.976, "HDR10Plus"));
        track.Width.Should().Be(3840);
        track.Height.Should().Be(1540);
        track.HdrType.Should().Be("HDR10Plus");
    }

    [Fact]
    public void Corrects_a_bare_dolby_vision_label_while_it_is_there()
    {
        var part = Part("DoVi");

        var updates = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 3840, 1540, 23.976, null)]);

        updates.Single().HdrType.Should().BeNull();
        part.VideoTracks[0].HdrType.Should().BeNull();
    }

    [Fact]
    public void A_dolby_vision_track_scanned_before_profiles_were_stored_is_read_again()
    {
        var part = Part("DoVi/HDR10", width: 3840);

        VideoTrackGeometryFill.IsMissing(part).Should().BeTrue();
        part.VideoTracks[0].DolbyVisionProfile = 7;
        VideoTrackGeometryFill.IsMissing(part).Should().BeFalse();
        VideoTrackGeometryFill.IsMissing(Part("HDR10", width: 3840)).Should().BeFalse();
    }

    [Fact]
    public void Stores_the_dolby_vision_profile_the_probe_found()
    {
        var part = Part("DoVi/HDR10", width: 3840);

        var updates = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 3840, 2160, 23.976, "DoVi/HDR10", 7)]);

        updates.Single().DolbyVisionProfile.Should().Be(7);
        part.VideoTracks[0].DolbyVisionProfile.Should().Be(7);
    }

    [Fact]
    public void Leaves_a_track_the_probe_said_nothing_about()
    {
        var part = Part("HDR10");

        VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(4, 3840, 1540, 24, null), new VideoStreamFacts(0, null, null, null, null)]).Should().BeEmpty();
        part.VideoTracks[0].Width.Should().BeNull();
    }

    private static MediaPartStreamInfoDto Trailer(string container, string codec = "hevc", string? codecTag = null) => new()
    {
        Id = Guid.NewGuid(),
        FilePath = $"/movies/minions-trailer.{container}",
        Container = container,
        VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), StreamIndex = 0, Codec = codec, CodecTag = codecTag, Width = 1920, Height = 1080, Rotation = 0 }],
    };

    [Fact]
    public void An_hevc_track_in_mp4_scanned_before_marks_were_stored_is_read_again()
    {
        VideoTrackGeometryFill.IsMissing(Trailer("mp4")).Should().BeTrue();
        VideoTrackGeometryFill.IsMissing(Trailer("m4v")).Should().BeTrue();
        VideoTrackGeometryFill.IsMissing(Trailer("mov")).Should().BeTrue();
        VideoTrackGeometryFill.IsMissing(Trailer("mp4", codecTag: "hev1")).Should().BeFalse();
        VideoTrackGeometryFill.IsMissing(Trailer("mp4", codecTag: "")).Should().BeFalse();
        VideoTrackGeometryFill.IsMissing(Trailer("mkv")).Should().BeFalse();
        VideoTrackGeometryFill.IsMissing(Trailer("mp4", codec: "h264")).Should().BeFalse();
    }

    [Fact]
    public void Stores_the_mark_the_probe_found()
    {
        var part = Trailer("mp4");

        var updates = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 1920, 1080, 23.976, null, CodecTag: "hev1")]);

        var track = part.VideoTracks[0];
        updates.Should().Equal(new VideoTrackGeometry(track.Id, 1920, 1080, 23.976, null, null, "hev1", 0));
        track.CodecTag.Should().Be("hev1");
        VideoTrackGeometryFill.IsMissing(part).Should().BeFalse();
    }

    [Fact]
    public void A_track_the_probe_found_no_mark_on_is_not_read_again_on_every_play()
    {
        var part = Trailer("mp4");

        VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 1920, 1080, 23.976, null)]).Single().CodecTag.Should().BeEmpty();
        VideoTrackGeometryFill.IsMissing(part).Should().BeFalse();
    }

    [Fact]
    public void Stores_the_mark_even_when_the_probe_could_not_read_the_size()
    {
        var part = Trailer("mp4");

        var updates = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, null, null, null, null, CodecTag: "hev1")]);

        updates.Single().Should().Be(new VideoTrackGeometry(part.VideoTracks[0].Id, 1920, 1080, null, null, null, "hev1", 0));
    }

    [Fact]
    public void Keeps_a_mark_already_stored()
    {
        var part = Trailer("mp4", codecTag: "hvc1");
        part.VideoTracks[0].Width = null;

        VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 1920, 1080, 24, null, CodecTag: "hev1")]).Single().CodecTag.Should().Be("hvc1");
    }

    [Fact]
    public void A_phone_video_scanned_before_its_turn_was_stored_is_read_once()
    {
        var part = Part(null, width: 3840, filePath: "/family/IMG_0001.mov");
        part.Container = "mov";
        part.VideoTracks[0].Codec = "h264";

        VideoTrackGeometryFill.IsMissing(part).Should().BeTrue();
        var update = VideoTrackGeometryFill.Apply(part, [new VideoStreamFacts(0, 3840, 1540, 30, null, Rotation: 90)]).Should().ContainSingle().Subject;

        update.Rotation.Should().Be(90);
        part.VideoTracks[0].Rotation.Should().Be(90);
        VideoTrackGeometryFill.IsMissing(part).Should().BeFalse();
    }
}
