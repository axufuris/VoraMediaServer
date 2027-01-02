using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class TurnedVideoDecisionTests
{
    private static Task<StreamDecisionDto> DecideAsync(int? rotation, string[] containers, int maxWidth = 3840, int maxHeight = 2160)
    {
        var client = new ClientDevice
        {
            DeviceType = "Android", MaxAudioChannels = 2, MaxVideoBitDepth = 10,
            SupportedVideoCodecs = ["h264", "hevc"], SupportedAudioCodecs = ["aac"], SupportedContainers = [.. containers]
        };
        var media = new MediaStreamInfoDto
        {
            Id = Guid.NewGuid(),
            Parts =
            [
                new MediaPartStreamInfoDto
                {
                    Id = Guid.NewGuid(), Container = "mov", OverallBitrate = 40_000_000,
                    VideoTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = "h264", IsDefault = true, Width = 3840, Height = 2160, Rotation = rotation, FrameRate = 30, BitDepth = 8, StreamIndex = 0 }],
                    AudioTracks = [new TrackStreamInfoDto { Id = Guid.NewGuid(), Codec = "aac", Channels = 2, IsDefault = true, StreamIndex = 1 }],
                }
            ]
        };
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting());
        return new BestPathDecisionManager(settings).DetermineBestPathAsync(client, media, 0, "None", requestedMaxResolution: maxHeight, requestedMaxWidth: maxWidth);
    }

    [Fact]
    public async Task A_turned_video_still_plays_from_its_own_file()
    {
        (await DecideAsync(90, ["mov"])).Strategy.Should().Be(StreamStrategy.DirectPlay);
    }

    [Theory]
    [InlineData(null, "DirectStream")]
    [InlineData(0, "DirectStream")]
    [InlineData(90, "Transcode")]
    [InlineData(180, "Transcode")]
    [InlineData(270, "Transcode")]
    public async Task A_turned_video_is_converted_where_an_upright_one_is_copied_into_hls(int? rotation, string videoStrategy)
    {
        (await DecideAsync(rotation, ["webm"])).VideoStrategy.Should().Be(videoStrategy);
    }

    [Theory]
    [InlineData(0, 1280, 720)]
    [InlineData(90, 404, 720)]
    [InlineData(180, 1280, 720)]
    public async Task The_output_has_the_shape_the_viewer_sees(int rotation, int width, int height)
    {
        var decision = await DecideAsync(rotation, ["mov"], 1280, 720);

        (decision.OutputWidth, decision.OutputHeight).Should().Be((width, height));
    }
}
