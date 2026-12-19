using System.Buffers.Binary;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class MatroskaTrackOrderDecisionTests
{
    private static ClientDevice Player(string deviceType) => new()
    {
        DeviceType = deviceType, MaxAudioChannels = 6, MaxVideoBitDepth = 10,
        SupportedVideoCodecs = ["h264", "hevc", "vp9", "av1"], SupportedAudioCodecs = ["aac", "ac3", "eac3", "opus", "flac", "mp3"],
        SupportedContainers = ["mp4", "webm", "mkv", "hls"], SupportedHdrFormats = ["HDR10", "HLG"]
    };

    private static readonly AudioOutputRequest Output = new(6, 0, PlaysAnyLayout: false, CanSwitchTracks: true);

    private static MediaStreamInfoDto Film(bool tracksAfterClusters, string container = "mkv", string codec = "hevc") => new()
    {
        Id = Guid.NewGuid(),
        Parts =
        [
            new MediaPartStreamInfoDto
            {
                Id = Guid.NewGuid(), Container = container, OverallBitrate = 12_000_000, TracksAfterClusters = tracksAfterClusters,
                VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = codec, IsDefault = true, Width = 3840, Height = 2160, FrameRate = 23.976, BitDepth = 10, HdrType = "HDR10", StreamIndex = 0 }],
                AudioTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = "eac3", Channels = 6, IsDefault = true, Language = "eng", StreamIndex = 1 }],
            }
        ]
    };

    private static Task<StreamDecisionDto> DecideAsync(ClientDevice client, MediaStreamInfoDto media, StreamingProfile profile)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { StreamingProfile = profile });
        return new BestPathDecisionManager(settings).DetermineBestPathAsync(client, media, 0, "None", audioOutput: Output);
    }

    public static TheoryData<StreamingProfile> Profiles() => new(Enum.GetValues<StreamingProfile>());

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task A_matroska_file_with_its_tracks_after_the_first_cluster_is_copied_into_hls(StreamingProfile profile)
    {
        var decision = await DecideAsync(Player("AndroidTV"), Film(tracksAfterClusters: true), profile);

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.VideoStrategy.Should().Be("DirectStream");
        decision.AudioStrategy.Should().Be("DirectStream");
        decision.TargetContainer.Should().Be("hls");
        decision.TargetVideoCodec.Should().Be("hevc");
        decision.Reasons.Should().Contain(MatroskaTrackOrder.RemuxReason);
    }

    [Theory]
    [InlineData("Android")]
    [InlineData("Android TV")]
    [InlineData("Fire TV")]
    public async Task Every_android_player_gets_the_copy(string deviceType)
    {
        (await DecideAsync(Player(deviceType), Film(tracksAfterClusters: true), StreamingProfile.DirectStreamPreference)).Strategy.Should().Be(StreamStrategy.Remux);
    }

    [Theory]
    [InlineData("Desktop")]
    [InlineData("Roku")]
    [InlineData("Browser")]
    public async Task Players_that_follow_the_seek_head_still_play_the_file(string deviceType)
    {
        foreach (var profile in Enum.GetValues<StreamingProfile>())
        {
            var decision = await DecideAsync(Player(deviceType), Film(tracksAfterClusters: true, codec: "h264"), profile);

            decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
            decision.Reasons.Should().NotContain(MatroskaTrackOrder.RemuxReason);
        }
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task A_file_with_its_tracks_up_front_still_plays_from_the_file(StreamingProfile profile)
    {
        var decision = await DecideAsync(Player("AndroidTV"), Film(tracksAfterClusters: false), profile);

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.Reasons.Should().NotContain(MatroskaTrackOrder.RemuxReason);
    }

    [Theory]
    [InlineData("mkv", true)]
    [InlineData("MKV", true)]
    [InlineData("webm", true)]
    [InlineData("mk3d", true)]
    [InlineData("mp4", false)]
    [InlineData("avi", false)]
    [InlineData(null, false)]
    public void Only_matroska_containers_are_read(string? container, bool read)
    {
        MatroskaTrackOrder.IsMatroska(container).Should().Be(read);
    }

    [Fact]
    public void A_missing_file_is_not_marked()
    {
        var media = new MediaStreamInfoDto { Parts = [new MediaPartStreamInfoDto { Container = "mkv", FilePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mkv") }] };

        MatroskaTrackOrder.Mark(media);

        media.Parts[0].TracksAfterClusters.Should().BeFalse();
    }

    [Fact]
    public void A_file_rewritten_in_place_is_read_again()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mkv");
        var writtenAt = new DateTime(2009, 7, 17, 0, 0, 0, DateTimeKind.Utc);
        byte[] tracks = Element(0x1654AE6B, Element(0xAE, Element(0xD7, new byte[] { 1 })));
        byte[] cluster = Element(0x1F43B675, Element(0xE7, new byte[] { 0 }), new byte[64]);
        try
        {
            File.WriteAllBytes(path, Matroska(cluster, tracks));
            File.SetLastWriteTimeUtc(path, writtenAt);
            var late = new MediaStreamInfoDto { Parts = [new MediaPartStreamInfoDto { Container = "mkv", FilePath = path }] };
            MatroskaTrackOrder.Mark(late);

            File.WriteAllBytes(path, Matroska(tracks, cluster));
            File.SetLastWriteTimeUtc(path, writtenAt);
            var upFront = new MediaStreamInfoDto { Parts = [new MediaPartStreamInfoDto { Container = "mkv", FilePath = path }] };
            MatroskaTrackOrder.Mark(upFront);

            late.Parts[0].TracksAfterClusters.Should().BeTrue();
            upFront.Parts[0].TracksAfterClusters.Should().BeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Matroska(params byte[][] segmentChildren) =>
        [.. Element(0x1A45DFA3, Element(0x4286, new byte[] { 1 })), .. Element(0x18538067, segmentChildren)];

    private static byte[] Element(uint id, params byte[][] children)
    {
        byte[] body = [.. children.SelectMany(child => child)];
        var size = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)body.Length);
        size[0] = 0x01;
        var idBytes = new List<byte>();
        for (uint value = id; value > 0; value >>= 8) idBytes.Insert(0, (byte)value);
        return [.. idBytes, .. size, .. body];
    }
}
