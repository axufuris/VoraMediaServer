using System.Text.Json;
using Vora.Api.Endpoints;

namespace Vora.Api.Tests;

public class ClientPlaybackSettingsKeyStepTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private static ClientPlaybackSettingsDto Parse(string json) =>
        JsonSerializer.Deserialize<ClientPlaybackSettingsDto>(json, Options) ?? new ClientPlaybackSettingsDto();

    [Fact]
    public void The_steps_the_web_saves_come_back_from_the_blob()
    {
        var parsed = Parse("""{"bitrate":8000,"maxResolution":1080,"maxAudioChannels":6,"skipBackSeconds":30,"skipForwardSeconds":15,"volumeStepPercent":10}""");

        (parsed.SkipBackSeconds, parsed.SkipForwardSeconds, parsed.VolumeStepPercent).Should().Be((30, 15, 10));
        parsed.Bitrate.Should().Be(8000);
    }

    [Fact]
    public void A_blob_written_before_the_steps_existed_gets_the_player_defaults()
    {
        var legacy = Parse("""{"bitrate":8000,"maxResolution":1080,"maxAudioChannels":6}""");
        var fresh = new ClientPlaybackSettingsDto();

        (legacy.SkipBackSeconds, legacy.SkipForwardSeconds, legacy.VolumeStepPercent).Should().Be((10, 30, 5));
        (fresh.SkipBackSeconds, fresh.SkipForwardSeconds, fresh.SeekStepSeconds, fresh.VolumeStepPercent).Should().Be((10, 30, 10, 5));
    }

    [Fact]
    public void A_blob_from_a_tv_app_keeps_its_steps_beside_its_sound_toggles()
    {
        var parsed = Parse("""{"SkipBackSeconds":15,"SkipForwardSeconds":5,"VolumeStepPercent":2,"soundOnClick":false}""");

        (parsed.SkipBackSeconds, parsed.SkipForwardSeconds, parsed.VolumeStepPercent, parsed.SoundOnClick).Should().Be((15, 5, 2, false));
    }
}
