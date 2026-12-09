using Vora.Application.Iptv;
using Vora.Domain.Entities.Iptv;

namespace Vora.Application.Tests.Iptv;

public class TimeshiftProcessTests
{
    private const string StreamUrl = "https://iptv.example.com/action24.ts";
    private const string Playlist = "/transcode/timeshift/p/s/index.m3u8";
    private const string Segments = "/transcode/timeshift/p/s/seg_%03d.ts";

    private static List<string> Arguments(TimeshiftVideoArguments video, IptvRequestPolicy? policy = null, string streamUrl = StreamUrl, bool rollingWindow = false)
    {
        using var process = IptvManager.BuildTimeshiftProcess(new LiveInput(streamUrl), policy ?? IptvRequestPolicy.None, Playlist, Segments, video, rollingWindow);
        return [.. process.StartInfo.ArgumentList];
    }

    [Fact]
    public void A_live_remux_copies_the_video_into_a_short_rolling_window_with_the_provider_s_headers()
    {
        var policy = new IptvRequestPolicy("IPTVSmartersPro", "https://portal.example.com/", null);

        Arguments(TimeshiftVideoArguments.Copy, policy, rollingWindow: true).Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-user_agent", "IPTVSmartersPro",
            "-headers", "Referer: https://portal.example.com/\r\n",
            "-i", StreamUrl,
            "-c:v", "copy",
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "128k",
            "-f", "hls",
            "-hls_time", "2",
            "-hls_list_size", "10",
            "-hls_flags", "delete_segments+append_list+temp_file+omit_endlist",
            "-hls_segment_filename", Segments,
            Playlist);
    }

    [Fact]
    public void A_provider_s_user_agent_and_referer_go_before_the_input()
    {
        var policy = new IptvRequestPolicy("IPTVSmartersPro", "https://portal.example.com/", null);

        Arguments(TimeshiftVideoArguments.Copy, policy).Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-user_agent", "IPTVSmartersPro",
            "-headers", "Referer: https://portal.example.com/\r\n",
            "-i", StreamUrl,
            "-c:v", "copy",
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "128k",
            "-f", "hls",
            "-hls_time", "2",
            "-hls_list_size", "0",
            "-hls_flags", "append_list+temp_file+omit_endlist",
            "-hls_segment_filename", Segments,
            Playlist);
    }

    [Fact]
    public void An_hls_stream_gives_up_on_a_segment_its_server_does_not_answer_within_four_seconds_and_takes_segments_of_any_name()
    {
        using var process = IptvManager.BuildTimeshiftProcess(new LiveInput("https://cdn.example.com/live/news.m3u8", Hls: true), IptvRequestPolicy.None, Playlist, Segments, TimeshiftVideoArguments.Copy);

        process.StartInfo.ArgumentList.Take(16).Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-rw_timeout", "4000000",
            "-http_persistent", "0",
            "-extension_picky", "0");
    }

    [Fact]
    public void A_joined_hls_stream_is_read_from_standard_input_as_one_transport_stream()
    {
        var policy = new IptvRequestPolicy("IPTVSmartersPro", null, null);
        using var process = IptvManager.BuildTimeshiftProcess(new LiveInput("https://cdn.example.com/live/news.m3u8", Hls: true, Joined: true), policy, Playlist, Segments, TimeshiftVideoArguments.Copy);

        process.StartInfo.ArgumentList.Take(8).Should().Equal("-hide_banner", "-nostats", "-loglevel", "warning", "-f", "mpegts", "-i", "pipe:0");
        process.StartInfo.ArgumentList.Should().NotContain("-reconnect").And.NotContain("-user_agent").And.NotContain("https://cdn.example.com/live/news.m3u8");
        process.StartInfo.RedirectStandardInput.Should().BeTrue();
        LiveInput.ReadsStandardInput(process.StartInfo).Should().BeTrue();
    }

    [Fact]
    public void A_transport_stream_or_tuner_keeps_waiting_for_its_first_bytes()
    {
        Arguments(TimeshiftVideoArguments.Copy).Should().NotContain("-rw_timeout").And.NotContain("-http_persistent").And.NotContain("-extension_picky");
    }

    [Fact]
    public void A_stream_with_its_audio_in_a_playlist_of_its_own_is_read_as_two_inputs_each_reconnecting_with_the_provider_s_headers()
    {
        var policy = new IptvRequestPolicy("IPTVSmartersPro", null, null);
        var input = new LiveInput("https://cdn.example.com/abc/3321280/playlist.m3u8", "https://cdn.example.com/abc/audio/en.m3u8", Hls: true);

        using var process = IptvManager.BuildTimeshiftProcess(input, policy, Playlist, Segments, TimeshiftVideoArguments.Copy);

        process.StartInfo.ArgumentList.Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-rw_timeout", "4000000",
            "-http_persistent", "0",
            "-extension_picky", "0",
            "-user_agent", "IPTVSmartersPro",
            "-i", "https://cdn.example.com/abc/3321280/playlist.m3u8",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-rw_timeout", "4000000",
            "-http_persistent", "0",
            "-extension_picky", "0",
            "-user_agent", "IPTVSmartersPro",
            "-i", "https://cdn.example.com/abc/audio/en.m3u8",
            "-map", "0:v:0",
            "-map", "1:a:0",
            "-c:v", "copy",
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "128k",
            "-f", "hls",
            "-hls_time", "2",
            "-hls_list_size", "0",
            "-hls_flags", "append_list+temp_file+omit_endlist",
            "-hls_segment_filename", Segments,
            Playlist);
    }

    [Fact]
    public void A_playlist_login_reaches_ffmpeg_only_for_a_stream_on_the_playlist_s_own_host()
    {
        var policy = new IptvRequestPolicy(null, null, new IptvBasicCredentials("iptv.example.com", 443, "viewer", "example-password"));

        Arguments(TimeshiftVideoArguments.Copy, policy).Should().Contain("https://viewer:example-password@iptv.example.com/action24.ts")
            .And.NotContain("-headers");
        Arguments(TimeshiftVideoArguments.Copy, policy, "https://cdn.example.net/action24.ts").Should().Contain("https://cdn.example.net/action24.ts")
            .And.NotContain(a => a.Contains("example-password"));
    }

    [Fact]
    public void A_copy_copies_the_video_and_encodes_stereo_aac()
    {
        Arguments(TimeshiftVideoArguments.Copy).Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-i", StreamUrl,
            "-c:v", "copy",
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "128k",
            "-f", "hls",
            "-hls_time", "2",
            "-hls_list_size", "0",
            "-hls_flags", "append_list+temp_file+omit_endlist",
            "-hls_segment_filename", Segments,
            Playlist);
    }

    [Fact]
    public void An_encode_puts_the_device_setup_before_the_input_and_the_video_settings_after_it()
    {
        var video = new TimeshiftVideoArguments(
            ["-init_hw_device", "vaapi=va:/dev/dri/renderD128", "-filter_hw_device", "va"],
            ["-vf", "format=nv12,hwupload", "-c:v", "h264_vaapi", "-qp", "28", "-profile:v", "high", "-level", "41", "-force_key_frames", "expr:gte(t,n_forced*4)"],
            "VAAPI",
            OnGpu: true);

        Arguments(video).Should().Equal(
            "-hide_banner", "-nostats", "-loglevel", "warning",
            "-init_hw_device", "vaapi=va:/dev/dri/renderD128", "-filter_hw_device", "va",
            "-reconnect", "1",
            "-reconnect_streamed", "1",
            "-reconnect_delay_max", "5",
            "-i", StreamUrl,
            "-vf", "format=nv12,hwupload", "-c:v", "h264_vaapi", "-qp", "28", "-profile:v", "high", "-level", "41", "-force_key_frames", "expr:gte(t,n_forced*4)",
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "128k",
            "-f", "hls",
            "-hls_time", "2",
            "-hls_list_size", "0",
            "-hls_flags", "append_list+temp_file+omit_endlist",
            "-hls_segment_filename", Segments,
            Playlist);
    }

    [Fact]
    public void Ffmpeg_output_is_read_by_the_server_rather_than_written_to_the_console()
    {
        using var process = IptvManager.BuildTimeshiftProcess(new LiveInput(StreamUrl), IptvRequestPolicy.None, Playlist, Segments, TimeshiftVideoArguments.Copy);

        process.StartInfo.RedirectStandardError.Should().BeTrue();
        process.StartInfo.RedirectStandardInput.Should().BeTrue();
    }

    [Fact]
    public void A_channel_that_was_never_watched_has_no_stored_format()
    {
        var channel = new IptvChannel { ExternalChannelId = "action24", Name = "Action 24", StreamUrl = StreamUrl };

        IptvManager.StoredVideoFormat(channel).Should().BeNull();
    }

    [Fact]
    public void A_watched_channel_brings_back_the_format_its_last_session_saw()
    {
        var channel = new IptvChannel
        {
            ExternalChannelId = "action24",
            Name = "Action 24",
            StreamUrl = StreamUrl,
            VideoCodec = "h264",
            VideoProfile = "High 10",
            VideoLevel = 51,
            VideoHeight = 1080,
            VideoFrameRate = 25,
            VideoInterlaced = false,
        };

        IptvManager.StoredVideoFormat(channel).Should().Be(new LiveVideoFormat("h264", "High 10", 51, 1080, 25, false));
    }

    [Fact]
    public void A_channel_known_only_by_its_codec_brings_back_an_unknown_scan_type_not_a_progressive_one()
    {
        var channel = new IptvChannel { ExternalChannelId = "2.1", Name = "WCBS-HD", StreamUrl = StreamUrl, VideoCodec = "mpeg2video" };

        IptvManager.StoredVideoFormat(channel).Should().Be(new LiveVideoFormat("mpeg2video", null, null, null, null, null));
    }
}
