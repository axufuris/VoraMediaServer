using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class FlacInHlsDecisionTests
{
    private static ClientDevice Chrome() => new()
    {
        DeviceType = "Browser",
        MaxAudioChannels = 6,
        MaxVideoBitDepth = 10,
        SupportedVideoCodecs = ["h264", "hevc"],
        SupportedAudioCodecs = ["aac", "opus", "flac", "mp3"],
        SupportedContainers = ["mp4", "webm"],
        SupportedHdrFormats = []
    };

    private static MediaStreamInfoDto FlacConcert(string videoCodec = "h264", int height = 1080) => new()
    {
        Id = Guid.NewGuid(),
        Parts =
        [
            new()
            {
                Id = Guid.NewGuid(),
                Container = "mkv",
                Resolution = $"{height}p",
                OverallBitrate = 9_000_000,
                VideoTracks =
                [
                    new()
                    {
                        Id = Guid.NewGuid(), Codec = videoCodec, IsDefault = true,
                        Width = height * 16 / 9, Height = height, FrameRate = 23.976,
                        Bitrate = 8_000_000, BitDepth = 8, HdrType = "SDR"
                    }
                ],
                AudioTracks =
                [
                    new() { Id = Guid.NewGuid(), Codec = "flac", Channels = 2, IsDefault = true, Language = "eng" }
                ]
            }
        ]
    };

    private static Task<StreamDecisionDto> DecideAsync(MediaStreamInfoDto media, string[]? hlsAudioCodecs, int maxResolution = 0)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { StreamingProfile = StreamingProfile.ClientPreference });

        return new BestPathDecisionManager(settings).DetermineBestPathAsync(
            Chrome(), media, 0, "test",
            requestedMaxResolution: maxResolution,
            hlsVideoCodecs: ["h264", "hevc"],
            hlsAudioCodecs: hlsAudioCodecs);
    }

    [Fact]
    public async Task A_player_that_takes_FLAC_in_HLS_gets_it_copied_beside_the_copied_videoAsync()
    {
        var decision = await DecideAsync(FlacConcert(), ["flac"]);

        decision.Strategy.Should().Be(StreamStrategy.Remux);
        decision.TargetContainer.Should().Be("hls");
        decision.TargetAudioCodec.Should().Be("flac");
        decision.Reasons.Should().Contain("Audio: 'flac' is copied into the HLS stream, which goes out as fragmented MP4.");
    }

    [Fact]
    public async Task A_player_that_does_not_say_it_takes_FLAC_in_HLS_gets_it_convertedAsync()
    {
        var decision = await DecideAsync(FlacConcert(), null);

        decision.AudioStrategy.Should().Be("Transcode");
        decision.TargetAudioCodec.Should().NotBe("flac");
        decision.Reasons.Should().Contain("Audio Transcode: 'flac' cannot be copied to HLS MPEG-TS.");
    }

    [Fact]
    public async Task FLAC_is_converted_when_the_video_beside_it_is_convertedAsync()
    {
        var decision = await DecideAsync(FlacConcert(height: 2160), ["flac"], maxResolution: 1080);

        decision.VideoStrategy.Should().Be("Transcode");
        decision.AudioStrategy.Should().Be("Transcode");
        decision.TargetAudioCodec.Should().NotBe("flac");
        decision.Reasons.Should().Contain("Audio Transcode: 'flac' is copied into HLS only beside copied video, and the video is converted.");
    }

    [Theory]
    [InlineData("flac", true)]
    [InlineData("FLAC", true)]
    [InlineData("aac", false)]
    [InlineData("opus", false)]
    [InlineData(null, false)]
    public void Only_FLAC_rides_in_fragmented_MP4_and_only_when_the_player_names_it(string? codec, bool rides)
    {
        AudioPlayback.RidesInFragmentedMp4(codec, ["flac"]).Should().Be(rides);
        AudioPlayback.RidesInFragmentedMp4(codec, null).Should().BeFalse();
        AudioPlayback.RidesInFragmentedMp4(codec, ["aac"]).Should().BeFalse();
    }
}
