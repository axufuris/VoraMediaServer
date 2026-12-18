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
}
