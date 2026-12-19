using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class DvrRecordingArgumentsTests
{
    private const string StreamUrl = "http://provider.example.com:8080/live/viewer/example-password/1001.ts";

    [Fact]
    public void A_recording_of_a_free_channel_reads_the_stream_as_before()
    {
        var info = DvrRecordingService.BuildRecordingProcessInfo(new LiveInput("https://iptv.example.com/news.ts"), IptvRequestPolicy.None);

        info.ArgumentList.Should().Equal(
            "-hide_banner",
            "-nostats",
            "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-i", "https://iptv.example.com/news.ts",
            "-fflags", "+genpts",
            "-c", "copy",
            "-f", "mpegts",
            "pipe:1");
    }

    [Fact]
    public void A_recording_sends_the_provider_s_user_agent_and_referer()
    {
        var policy = new IptvRequestPolicy("IPTVSmartersPro", "https://portal.example.com/", null);

        var info = DvrRecordingService.BuildRecordingProcessInfo(new LiveInput(StreamUrl), policy);

        info.ArgumentList.Should().Equal(
            "-hide_banner",
            "-nostats",
            "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-user_agent", "IPTVSmartersPro",
            "-headers", "Referer: https://portal.example.com/\r\n",
            "-i", StreamUrl,
            "-fflags", "+genpts",
            "-c", "copy",
            "-f", "mpegts",
            "pipe:1");
    }

    [Fact]
    public void A_recording_of_a_joined_hls_stream_reads_it_from_standard_input()
    {
        var joined = DvrRecordingService.BuildRecordingProcessInfo(new LiveInput("https://cdn.example.com/live/news.m3u8", Hls: true, Joined: true), IptvRequestPolicy.None);
        var given = DvrRecordingService.BuildRecordingProcessInfo(new LiveInput("https://cdn.example.com/live/news.m3u8", Hls: true), IptvRequestPolicy.None);

        joined.ArgumentList.Should().Equal("-hide_banner", "-nostats", "-loglevel", "warning", "-f", "mpegts", "-i", "pipe:0", "-fflags", "+genpts", "-c", "copy", "-f", "mpegts", "pipe:1");
        joined.RedirectStandardInput.Should().BeTrue();
        given.RedirectStandardInput.Should().BeFalse("FFmpeg reads the provider itself");
    }

    [Fact]
    public void A_recording_of_a_stream_with_its_audio_in_a_playlist_of_its_own_reads_the_video_and_the_audio_as_two_inputs()
    {
        var input = new LiveInput("https://cdn.example.com/abc/3321280/playlist.m3u8", "https://cdn.example.com/abc/audio/en.m3u8", Hls: true);

        var info = DvrRecordingService.BuildRecordingProcessInfo(input, IptvRequestPolicy.None);

        info.ArgumentList.Should().Equal(
            "-hide_banner",
            "-nostats",
            "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-rw_timeout", "4000000",
            "-http_persistent", "0",
            "-extension_picky", "0",
            "-i", "https://cdn.example.com/abc/3321280/playlist.m3u8",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-rw_timeout", "4000000",
            "-http_persistent", "0",
            "-extension_picky", "0",
            "-i", "https://cdn.example.com/abc/audio/en.m3u8",
            "-map", "0:v:0",
            "-map", "1:a:0",
            "-fflags", "+genpts",
            "-c", "copy",
            "-f", "mpegts",
            "pipe:1");
    }
}
