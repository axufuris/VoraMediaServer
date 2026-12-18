using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class ProfileSevenDecisionTests
{
    private static ClientDevice AndroidTv(List<int>? decoderProfiles = null) => new()
    {
        DeviceType = "Android TV",
        MaxAudioChannels = 6,
        MaxVideoBitDepth = 10,
        SupportedVideoCodecs = ["h264", "hevc"],
        SupportedAudioCodecs = ["aac", "ac3", "eac3", "truehd", "flac"],
        SupportedContainers = ["mkv", "mp4"],
        SupportedHdrFormats = ["HDR10", "DOLBYVISION"],
        DolbyVisionProfiles = decoderProfiles ?? [5, 8]
    };

    private static MediaStreamInfoDto BluRayRip(string audioCodec = "eac3", int? profile = 7) => new()
    {
        Id = Guid.NewGuid(),
        Parts =
        [
            new()
            {
                Id = Guid.NewGuid(),
                Container = "mkv",
                Resolution = "2160p",
                OverallBitrate = 40_000_000,
                VideoTracks =
                [
                    new()
                    {
                        Id = Guid.NewGuid(), Codec = "hevc", IsDefault = true,
                        Width = 3840, Height = 2160, FrameRate = 23.976,
                        Bitrate = 36_000_000, BitDepth = 10, HdrType = "DoVi/HDR10", DolbyVisionProfile = profile
                    }
                ],
                AudioTracks =
                [
                    new() { Id = Guid.NewGuid(), Codec = audioCodec, Channels = 6, IsDefault = true, Language = "eng" }
                ]
            }
        ]
    };

    private static Task<StreamDecisionDto> DecideAsync(MediaStreamInfoDto media, ClientDevice client, bool hlsDolbyVision = true, bool converts = true, StreamingProfile profile = StreamingProfile.ClientPreference)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { StreamingProfile = profile });

        return new BestPathDecisionManager(settings).DetermineBestPathAsync(
            client, media, 0, "test",
            hlsVideoCodecs: ["h264", "hevc"],
            hlsDolbyVision: hlsDolbyVision,
            convertsDolbyVisionProfile7: converts);
    }

    [Fact]
    public async Task Profile_7_on_a_player_that_decodes_8_is_copied_into_HLS_as_Dolby_VisionAsync()
    {
        var decision = await DecideAsync(BluRayRip(), AndroidTv());

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.TargetContainer.Should().Be("hls");
        decision.VideoStrategy.Should().Be("DirectStream");
        decision.OutputHdrType.Should().Be("DoVi/HDR10");
        decision.Reasons.Should().Contain(reason => reason.StartsWith("Remux: This player shows Dolby Vision profile 7 only as profile 8.1"))
            .And.Contain(reason => reason.StartsWith("Dolby Vision: Profile 7 is rewritten as profile 8.1"));
    }

    [Fact]
    public async Task Without_the_conversion_profile_7_plays_from_the_file_as_HDR10Async()
    {
        var decision = await DecideAsync(BluRayRip(), AndroidTv(), converts: false);

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.OutputHdrType.Should().Be("HDR10");
    }

    [Fact]
    public async Task A_player_that_does_not_take_Dolby_Vision_in_HLS_plays_profile_7_as_HDR10Async()
    {
        var decision = await DecideAsync(BluRayRip(), AndroidTv(), hlsDolbyVision: false);

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.OutputHdrType.Should().Be("HDR10");
    }

    [Fact]
    public async Task A_player_that_decodes_profile_7_plays_the_file_as_it_isAsync()
    {
        var decision = await DecideAsync(BluRayRip(), AndroidTv([5, 7, 8]));

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.OutputHdrType.Should().Be("DoVi/HDR10");
    }

    [Fact]
    public async Task Lossless_audio_that_HLS_cannot_carry_is_not_given_up_for_Dolby_VisionAsync()
    {
        var decision = await DecideAsync(BluRayRip("truehd"), AndroidTv());

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.TargetAudioCodec.Should().Be("truehd");
        decision.OutputHdrType.Should().Be("HDR10");
    }

    [Fact]
    public async Task The_Direct_profile_plays_profile_7_from_the_file_as_HDR10Async()
    {
        var decision = await DecideAsync(BluRayRip(), AndroidTv(), profile: StreamingProfile.DirectStreamPreference);

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.OutputHdrType.Should().Be("HDR10");
    }

    [Fact]
    public async Task Profile_8_is_not_remuxed_for_the_conversionAsync()
    {
        var decision = await DecideAsync(BluRayRip(profile: 8), AndroidTv());

        decision.Strategy.Should().Be(StreamStrategy.DirectPlay);
        decision.OutputHdrType.Should().Be("DoVi/HDR10");
    }

    [Fact]
    public async Task A_stream_that_is_HLS_anyway_keeps_profile_7_as_8_1Async()
    {
        var client = AndroidTv();
        client.SupportedContainers = ["mp4"];

        var decision = await DecideAsync(BluRayRip(), client);

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.OutputHdrType.Should().Be("DoVi/HDR10");
        decision.Reasons.Should().Contain(reason => reason.StartsWith("Remux: Container 'mkv' unsupported"))
            .And.NotContain(reason => reason.StartsWith("Remux: This player shows Dolby Vision profile 7"));
    }
}
