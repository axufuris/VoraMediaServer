using Vora.Application.Posters;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Posters;

public class OverlayPartFactsTests
{
    private static MediaAudioTrack Track(int streamIndex, string codec) => new() { StreamIndex = streamIndex, Codec = codec, Channels = 6, Language = "eng" };

    [Fact]
    public void Tied_tracks_give_the_same_badge_in_whatever_order_they_are_listed()
    {
        var part = Guid.NewGuid();
        var listed = new MediaPart { Id = part, FilePath = "/movies/a.mkv", AudioTracks = [Track(1, "eac3"), Track(2, "ac3")] };
        var probed = new MediaPart { Id = part, FilePath = "/movies/a.mkv", AudioTracks = [Track(2, "ac3"), Track(1, "eac3")] };

        OverlayPartFacts.Of([probed]).Should().Be(OverlayPartFacts.Of([listed]));
        OverlayPartFacts.Of([listed]).AudioCodec.Should().Be("eac3");
    }

    [Fact]
    public void Tied_tracks_across_versions_give_the_same_badge_in_whatever_order_the_versions_come()
    {
        var first = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), FilePath = "/movies/a.mkv", AudioTracks = [Track(1, "ac3")] };
        var second = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), FilePath = "/movies/b.mkv", AudioTracks = [Track(1, "eac3")] };

        OverlayPartFacts.Of([second, first]).AudioCodec.Should().Be("ac3");
        OverlayPartFacts.Of([first, second]).AudioCodec.Should().Be("ac3");
    }
}
