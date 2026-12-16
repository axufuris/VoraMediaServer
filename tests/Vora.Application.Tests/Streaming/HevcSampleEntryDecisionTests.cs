using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class HevcSampleEntryDecisionTests
{
    private static ClientDevice AppleTv(string deviceType = "Apple TV") => new()
    {
        DeviceType = deviceType, MaxAudioChannels = 6, MaxVideoBitDepth = 10,
        SupportedVideoCodecs = ["h264", "hevc"], SupportedAudioCodecs = ["aac", "ac3", "eac3", "mp3", "flac"],
        SupportedContainers = ["mp4", "m4v", "mov", "hls"], SupportedHdrFormats = ["HDR10", "HLG"]
    };

    private static ClientDevice ShieldTv() => new()
    {
        DeviceType = "AndroidTV", MaxAudioChannels = 6, MaxVideoBitDepth = 10,
        SupportedVideoCodecs = ["h264", "hevc", "vp9", "av1"], SupportedAudioCodecs = ["aac", "ac3", "eac3", "opus", "flac", "mp3"],
        SupportedContainers = ["mp4", "webm", "mkv", "hls"], SupportedHdrFormats = ["HDR10", "HLG"]
    };

    private static readonly AudioOutputRequest AppleOutput = new(6, 0, PlaysAnyLayout: false, CanSwitchTracks: false);
    private static readonly AudioOutputRequest TvOutput = new(6, 0, PlaysAnyLayout: false, CanSwitchTracks: true);

    private static MediaStreamInfoDto Trailer(string container, string? codecTag, string codec = "hevc") => new()
    {
        Id = Guid.NewGuid(),
        Parts =
        [
            new MediaPartStreamInfoDto
            {
                Id = Guid.NewGuid(), Container = container, OverallBitrate = 12_000_000,
                VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = codec, CodecTag = codecTag, IsDefault = true, Width = 1920, Height = 1080, FrameRate = 23.976, BitDepth = 8, StreamIndex = 0 }],
                AudioTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = "aac", Channels = 2, IsDefault = true, Language = "eng", StreamIndex = 1 }],
            }
        ]
    };

    private static Task<StreamDecisionDto> DecideAsync(ClientDevice client, MediaStreamInfoDto media, StreamingProfile profile, AudioOutputRequest output)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { StreamingProfile = profile });
        return new BestPathDecisionManager(settings).DetermineBestPathAsync(client, media, 0, "None", audioOutput: output);
    }

    public static TheoryData<StreamingProfile> Profiles() => new(Enum.GetValues<StreamingProfile>());

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task An_Apple_player_gets_hevc_marked_hev1_in_mp4_copied_into_hls_not_the_file(StreamingProfile profile)
    {
        var decision = await DecideAsync(AppleTv(), Trailer("mp4", "hev1"), profile, AppleOutput);

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.VideoStrategy.Should().Be("DirectStream");
        decision.AudioStrategy.Should().Be("DirectStream");
        decision.TargetContainer.Should().Be("hls");
        decision.TargetVideoCodec.Should().Be("hevc");
        decision.Reasons.Should().Contain("Remux: Apple players refuse HEVC marked 'hev1' in MP4. Copying it to HLS, marked 'hvc1'.");
        HlsSegmentFormat.UsesFragmentedMp4("Apple TV", VideoCodec.Hevc).Should().BeTrue();
    }

    [Theory]
    [InlineData("iPhone", "m4v", "hev1")]
    [InlineData("iPad", "mov", "HEV1")]
    [InlineData("Mac", "mp4", "dvhe")]
    public async Task Every_Apple_player_and_every_mp4_family_container_takes_the_same_path(string deviceType, string container, string codecTag)
    {
        var decision = await DecideAsync(AppleTv(deviceType), Trailer(container, codecTag), StreamingProfile.DirectStreamPreference, AppleOutput);

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.VideoStrategy.Should().Be("DirectStream");
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task An_Apple_player_plays_hevc_marked_hvc1_from_the_file(StreamingProfile profile)
    {
        (await DecideAsync(AppleTv(), Trailer("mp4", "hvc1"), profile, AppleOutput)).Strategy.Should().Be(StreamStrategy.DirectPlay);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_track_whose_mark_is_not_known_plays_as_it_did(string? codecTag)
    {
        (await DecideAsync(AppleTv(), Trailer("mp4", codecTag), StreamingProfile.DirectStreamPreference, AppleOutput)).Strategy.Should().Be(StreamStrategy.DirectPlay);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task Other_players_still_play_hev1_from_the_file(StreamingProfile profile)
    {
        (await DecideAsync(ShieldTv(), Trailer("mp4", "hev1"), profile, TvOutput)).Strategy.Should().Be(StreamStrategy.DirectPlay);
    }

    [Fact]
    public async Task Only_mp4_family_containers_are_judged_by_the_mark()
    {
        (await DecideAsync(ShieldTv(), Trailer("mkv", "hev1"), StreamingProfile.DirectStreamPreference, TvOutput)).Strategy.Should().Be(StreamStrategy.DirectPlay);

        var apple = await DecideAsync(AppleTv(), Trailer("mkv", "hev1"), StreamingProfile.DirectStreamPreference, AppleOutput);
        apple.Strategy.Should().Be(StreamStrategy.Remux);
        apple.Reasons.Should().Contain("Remux: Container 'mkv' unsupported. Copying streams to HLS.");
        apple.Reasons.Should().NotContain(reason => reason.Contains("Apple players refuse", StringComparison.Ordinal));
    }

    [Fact]
    public async Task H264_is_never_judged_by_the_mark()
    {
        (await DecideAsync(AppleTv(), Trailer("mp4", "hev1", codec: "h264"), StreamingProfile.DirectStreamPreference, AppleOutput)).Strategy.Should().Be(StreamStrategy.DirectPlay);
    }

    [Theory]
    [InlineData("Apple TV", "mp4", "hevc", "hev1", true)]
    [InlineData("apple tv", "MOV", "HEVC", " hev1 ", true)]
    [InlineData("Apple TV", "mp4", "hevc", "hvc1", false)]
    [InlineData("Apple TV", "mp4", "hevc", null, false)]
    [InlineData("Apple TV", "mkv", "hevc", "hev1", false)]
    [InlineData("Apple TV", "mp4", "h264", "hev1", false)]
    [InlineData("AndroidTV", "mp4", "hevc", "hev1", false)]
    [InlineData("Browser", "mp4", "hevc", "hev1", false)]
    public void Apple_refuses_only_hev1_or_dvhe_hevc_in_mp4(string deviceType, string container, string codec, string? codecTag, bool refused)
    {
        HevcSampleEntry.AppleRefuses(deviceType, container, codec, codecTag).Should().Be(refused);
    }
}
