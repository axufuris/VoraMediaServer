using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class LiveHlsUpstreamTests : IAsyncDisposable
{
    private const int SegmentSeconds = 2;
    private const int PicturesPerSegment = SegmentSeconds * 25;
    private const string UnansweredSegment = "v06.ts";

    private static readonly LiveVideoLimits Roku = new(["h264", "hevc"], 42, ["baseline", "main", "high"]);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-live-hls-" + Guid.NewGuid().ToString("N"));
    private readonly IIptvRepository _repository = Substitute.For<IIptvRepository>();
    private readonly TimeshiftCoordinator _coordinator = new(NullLogger<TimeshiftCoordinator>.Instance);
    private readonly TunerRegistry _tuners = new();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly CancellationTokenSource _serving = new();
    private readonly List<StitchedSegment> _stitched = [];
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(16);
    private static readonly DateTimeOffset LiveDate = new(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

    private TcpListener? _listener;
    private int _unansweredRequests;
    private int _requestsFromFfmpeg;
    private DateTime? _liveSince;
    private bool _dated;
    private int _renditionNumberedAhead;

    private sealed record StitchedSegment(string Name, bool Discontinuity, bool Encrypted, bool Lost);

    private sealed record SplitSegment(string Clip, int Index, bool Discontinuity, bool AudioLost);

    private readonly List<SplitSegment> _split = [];

    private sealed class PlainHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    public LiveHlsUpstreamTests()
    {
        Directory.CreateDirectory(_root);
        _repository.GetServerSettingsAsync().Returns(new ServerSetting { TranscoderTempDirectory = _root });
        _repository.GetTunerProfileByPlaylistIdAsync(Arg.Any<Guid>()).Returns((IptvTunerProfile?)null);
    }

    public async ValueTask DisposeAsync()
    {
        await _coordinator.DetachAsync(_profileId);
        await _serving.CancelAsync();
        _listener?.Stop();
        _serving.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task A_segment_the_provider_never_answers_is_skipped_and_the_session_keeps_writing()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var media = await LiveMediaAsync(cancellationToken);
        var channel = Serve(media);

        var url = await Manager().StartTimeshiftSessionAsync(channel.Id, Guid.NewGuid(), _profileId, Roku);
        var playlist = PlaylistOf(url);
        var longestQuiet = await LongestQuietUntilAsync(playlist, segments: 8, TimeSpan.FromSeconds(60), cancellationToken);

        _unansweredRequests.Should().BePositive("the session reached the segment the provider never answers");
        SegmentCount(playlist).Should().BeGreaterThanOrEqualTo(8, "the session carries on past it");
        longestQuiet.Should().BeLessThan(TimeSpan.FromSeconds(12), "a dead segment costs one read timeout, not the stream");
    }

    [Fact]
    public async Task A_stitched_stream_plays_through_an_encrypted_ad_break_and_a_lost_segment_without_a_pause()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var media = await StitchedMediaAsync(cancellationToken);
        var channel = Serve(media, "/stitched.m3u8");

        var url = await Manager().StartTimeshiftSessionAsync(channel.Id, Guid.NewGuid(), _profileId, Roku);
        var playlist = PlaylistOf(url);
        await WaitForSecondsAsync(playlist, 23, TimeSpan.FromSeconds(75), cancellationToken);
        var (video, audio) = Timeline(playlist);

        video.Should().NotBeEmpty();
        audio.Should().NotBeEmpty();
        Steps(video).Max().Should().BeLessThan(0.5, "neither the ad break nor the lost segment leaves the picture standing");
        Steps(video).Min().Should().BeGreaterThan(0.001, "no frame is squeezed onto the one before it");
        Steps(audio).Max().Should().BeLessThan(0.5, "the sound carries on too");
        (video[^1] - video[0]).Should().BeInRange(21.5, 25.5, "the segments that were served play, and the lost one leaves no hole");
        Math.Abs(video[^1] - audio[^1]).Should().BeLessThan(0.3, "the picture and the sound end together");
    }

    public static TheoryData<string, int, bool> AudioNumberings => new()
    {
        { "numbered alike", 0, false },
        { "audio numbered one ahead, every playlist dated", 1, true },
    };

    [Theory]
    [MemberData(nameof(AudioNumberings))]
    public async Task A_stream_with_its_sound_in_a_playlist_of_its_own_keeps_it_with_the_picture_through_a_break_and_a_lost_audio_segment(string numbering, int audioNumberedAhead, bool dated)
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        _renditionNumberedAhead = audioNumberedAhead;
        _dated = dated;
        var media = Path.Combine(_root, "split");
        await SplitClipAsync(media, "c", "testsrc2", 440, 20, ["-output_ts_offset", "500"], cancellationToken);
        await SplitClipAsync(media, "a", "smptebars", 880, 6, [], cancellationToken);
        _split.AddRange(Enumerable.Range(0, 5).Select(index => new SplitSegment("c", index, false, false)));
        _split.AddRange(Enumerable.Range(0, 3).Select(index => new SplitSegment("a", index, index == 0, false)));
        _split.AddRange(Enumerable.Range(5, 5).Select(index => new SplitSegment("c", index, index == 5, index == 5)));
        var channel = Serve(media, "/split.m3u8");

        var url = await Manager().StartTimeshiftSessionAsync(channel.Id, Guid.NewGuid(), _profileId, Roku);
        var playlist = PlaylistOf(url);
        await WaitForSecondsAsync(playlist, 23, TimeSpan.FromSeconds(75), cancellationToken);
        var (video, audio) = Timeline(playlist);

        video.Should().NotBeEmpty();
        audio.Should().NotBeEmpty();
        Steps(video).Max().Should().BeLessThan(0.5, $"{numbering}: the picture plays through the break");
        Steps(audio).Max().Should().BeLessThan(2.5, $"{numbering}: the lost audio segment is a gap of its own length, no more");
        Math.Abs(video[^1] - audio[^1]).Should().BeLessThan(0.3, $"{numbering}: losing the sound of one segment does not leave the rest of the sound behind or ahead of the picture");
        _requestsFromFfmpeg.Should().Be(0, $"{numbering}: the server pairs each picture with its sound itself rather than leaving both playlists to FFmpeg");
    }

    public static TheoryData<string, LiveVideoLimits> CaptionedPlayers => new()
    {
        { "copied", Roku },
        { "encoded", new LiveVideoLimits(["h264"], 30, ["baseline", "main"]) },
    };

    [Theory]
    [MemberData(nameof(CaptionedPlayers))]
    public async Task Subtitles_in_a_dated_playlist_of_their_own_numbered_apart_from_the_video_stay_on_their_pictures_through_a_break_and_a_lost_segment(string mode, LiveVideoLimits limits)
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        _dated = true;
        _renditionNumberedAhead = 1;
        var media = await StitchedMediaAsync(cancellationToken);
        var channel = Serve(media, "/captioned.m3u8");

        var url = await Manager().StartTimeshiftSessionAsync(channel.Id, Guid.NewGuid(), _profileId, limits);
        var playlist = PlaylistOf(url);
        await WaitForSecondsAsync(playlist, 22, TimeSpan.FromSeconds(90), cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        var session = Path.GetDirectoryName(playlist) ?? string.Empty;

        url.Should().EndWith("/master.m3u8");
        File.ReadAllText(Path.Combine(session, "master.m3u8")).Should().Contain("TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"English\",LANGUAGE=\"en\"").And.Contain("SUBTITLES=\"subs\"");
        var subtitles = File.ReadAllLines(Path.Combine(session, "subs.m3u8")).Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();
        subtitles.Count.Should().BeGreaterThanOrEqualTo(SegmentCount(playlist) - 1, "every video segment but the newest has its subtitle segment");

        var pictures = PresentationTimes(playlist);
        pictures[0].Should().BeApproximately(FirstPicture(Path.Combine(session, "seg_000.ts")), 0.001);
        var cues = Cues(session, subtitles);
        cues.Should().NotBeEmpty();
        var firstIndex = _stitched.FindIndex(segment => segment.Name == cues[0].Text);
        var checkedCues = 0;
        foreach (var (start, text) in cues)
        {
            var index = _stitched.FindIndex(segment => segment.Name == text);
            var joinedBefore = _stitched.Skip(firstIndex).Take(index - firstIndex).Count(segment => !segment.Lost);
            if (joinedBefore * PicturesPerSegment >= pictures.Count) continue;
            var expected = pictures[joinedBefore * PicturesPerSegment] + 0.5;
            var clipChanges = Enumerable.Range(firstIndex + 1, Math.Max(0, index - firstIndex))
                .Count(at => _stitched[at].Discontinuity || _stitched[at - 1].Lost);
            if (mode == "copied" || clipChanges == 0)
            {
                start.Should().BeApproximately(expected, 0.03, $"{mode}: the caption of {text} starts half a second after that segment's first picture");
            }
            else
            {
                start.Should().BeInRange(expected - 0.03, expected + clipChanges * 0.12 + 0.03,
                    $"{mode}: constant-rate output repeats a frame or two to fill the short gap at each clip change, so counting frames runs at most that far ahead of {text}'s first picture");
            }
            checkedCues++;
        }
        checkedCues.Should().BeGreaterThanOrEqualTo(9, "captions from before the break, the advert and after the lost segment are all checked");
        cues.Select(cue => cue.Text).Should().NotContain(_stitched.Where(segment => segment.Lost).Select(segment => segment.Name), "a segment that never arrived brings no caption");
        cues.Select(cue => cue.Text).Should().Contain(_stitched.First(segment => segment.Encrypted).Name, "the advert after the break has its caption too");
        var pieces = Pieces(session, subtitles);
        pieces.GroupBy(piece => piece.Text).Count(group => group.Count() > 1).Should().BeGreaterThanOrEqualTo(5, "each caption runs half a second into the next segment, so most are split at a cut");
        foreach (var group in pieces.GroupBy(piece => piece.Text))
        {
            var ordered = group.OrderBy(piece => piece.Start).ToList();
            ordered.Zip(ordered.Skip(1)).Should().NotContain(pair => pair.Second.Start < pair.First.End - 0.001, $"{mode}: the pieces of {group.Key} on either side of a cut never show at once");
        }
    }

    private static List<(double Start, double End, string Text)> Pieces(string session, IEnumerable<string> subtitles)
    {
        var pieces = new List<(double Start, double End, string Text)>();
        foreach (var name in subtitles)
        {
            var lines = File.ReadAllLines(Path.Combine(session, name));
            var map = lines.First(line => line.StartsWith("X-TIMESTAMP-MAP=", StringComparison.Ordinal));
            var mpegts = long.Parse(map.Split("MPEGTS:")[1].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture) / 90_000.0;
            for (var at = 0; at < lines.Length - 1; at++)
            {
                if (!lines[at].Contains("-->", StringComparison.Ordinal)) continue;
                var times = lines[at].Split(" --> ");
                var from = TimeSpan.ParseExact(times[0], @"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture).TotalSeconds;
                var to = TimeSpan.ParseExact(times[1].Split(' ')[0], @"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture).TotalSeconds;
                pieces.Add((mpegts + from, mpegts + to, lines[at + 1]));
            }
        }
        return pieces;
    }

    private static List<double> PresentationTimes(string playlist)
    {
        var folder = Path.GetDirectoryName(playlist) ?? string.Empty;
        var times = new List<double>();
        foreach (var name in File.ReadAllLines(playlist).Where(line => line.Length > 0 && !line.StartsWith('#')))
        {
            var stream = File.ReadAllBytes(Path.Combine(folder, name));
            for (var at = 0; at + 188 <= stream.Length; at += 188)
            {
                var control = (stream[at + 3] >> 4) & 3;
                if ((stream[at + 1] & 0x40) == 0 || (control & 1) == 0) continue;
                var payload = (control & 2) != 0 ? at + 5 + stream[at + 4] : at + 4;
                if (payload + 14 > at + 188 || stream[payload] != 0 || stream[payload + 1] != 0 || stream[payload + 2] != 1) continue;
                if (stream[payload + 3] is < 0xE0 or > 0xEF || (stream[payload + 7] & 0x80) == 0) continue;
                times.Add(ReadTimestamp(stream, payload + 9) / 90_000.0);
            }
        }
        return times.Order().ToList();
    }

    private static double FirstPicture(string segment) =>
        (TransportStreamJoiner.FirstVideoPresentation(File.ReadAllBytes(segment)) ?? throw new InvalidOperationException("no picture")) / 90_000.0;

    private static List<(double Start, string Text)> Cues(string session, IEnumerable<string> subtitles)
    {
        var cues = new Dictionary<string, double>();
        foreach (var name in subtitles)
        {
            var lines = File.ReadAllLines(Path.Combine(session, name));
            var map = lines.First(line => line.StartsWith("X-TIMESTAMP-MAP=", StringComparison.Ordinal));
            var mpegts = long.Parse(map.Split("MPEGTS:")[1].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture) / 90_000.0;
            for (var at = 0; at < lines.Length - 1; at++)
            {
                if (!lines[at].Contains("-->", StringComparison.Ordinal)) continue;
                var local = TimeSpan.ParseExact(lines[at].Split(" --> ")[0], @"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture).TotalSeconds;
                if (local > 0 || !cues.ContainsKey(lines[at + 1])) cues[lines[at + 1]] = mpegts + local;
            }
        }
        return cues.Select(pair => (pair.Value, pair.Key)).OrderBy(cue => cue.Value).ToList();
    }

    private string SubtitlePlaylist()
    {
        _liveSince ??= DateTime.UtcNow;
        var available = Math.Min(_stitched.Count, 3 + (int)((DateTime.UtcNow - _liveSince.Value).TotalSeconds / SegmentSeconds));
        var first = Math.Max(0, available - 6);
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:{SegmentSeconds}\n#EXT-X-MEDIA-SEQUENCE:{first + _renditionNumberedAhead}\n");
        for (var index = first; index < available; index++)
        {
            if (_stitched[index].Discontinuity) playlist.Append("#EXT-X-DISCONTINUITY\n");
            if (_dated && (index == first || _stitched[index].Discontinuity)) playlist.Append(DateOf(index));
            playlist.Append($"#EXTINF:{SegmentSeconds}.000000,\nsubs/{_stitched[index].Name}.vtt\n");
        }
        if (available == _stitched.Count) playlist.Append("#EXT-X-ENDLIST\n");
        return playlist.ToString();
    }

    private static string SubtitleSegment(string media, string name)
    {
        var start = (TransportStreamJoiner.FirstVideoPresentation(File.ReadAllBytes(Path.Combine(media, name))) ?? 0) + 45_000;
        return $"WEBVTT\n\n{WebVttCues.Timestamp(start)} --> {WebVttCues.Timestamp(start + 180_000)} line:85%\n{name}\n";
    }

    private static Task SplitClipAsync(string media, string clip, string picture, int tone, int seconds, string[] timing, CancellationToken cancellationToken) =>
        FfmpegTool.RunAsync(cancellationToken,
        [
            "-f", "lavfi", "-i", $"{picture}=size=640x360:rate=25:duration={seconds}",
            "-f", "lavfi", "-i", $"sine=frequency={tone}:duration={seconds}",
            "-map", "0:v", "-map", "1:a",
            "-c:v", "libx264", "-preset", "veryfast", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p",
            "-force_key_frames", $"expr:gte(t,n_forced*{SegmentSeconds})",
            "-c:a", "aac",
            .. timing,
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-hls_playlist_type", "vod", "-hls_segment_type", "fmp4",
            "-var_stream_map", "v:0,agroup:aud a:0,agroup:aud", "-master_pl_name", "master.m3u8",
            "-hls_segment_filename", MuxerPath.For(Path.Combine(media, clip, "stream_%v", "seg_%d.m4s")), MuxerPath.For(Path.Combine(media, clip, "stream_%v", "index.m3u8"))
        ]);

    private string SplitPlaylist(int stream)
    {
        _liveSince ??= DateTime.UtcNow;
        var available = Math.Min(_split.Count, 3 + (int)((DateTime.UtcNow - _liveSince.Value).TotalSeconds / SegmentSeconds));
        var first = Math.Max(0, available - 6);
        var numberedAhead = stream == 1 ? _renditionNumberedAhead : 0;
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:{SegmentSeconds}\n#EXT-X-MEDIA-SEQUENCE:{first + numberedAhead}\n");
        for (var index = first; index < available; index++)
        {
            var segment = _split[index];
            if (segment.Discontinuity) playlist.Append("#EXT-X-DISCONTINUITY\n");
            if (_dated && (index == first || segment.Discontinuity)) playlist.Append(DateOf(index));
            if (index == first || segment.Clip != _split[index - 1].Clip) playlist.Append($"#EXT-X-MAP:URI=\"{segment.Clip}/stream_{stream}/init_{stream}.mp4\"\n");
            playlist.Append($"#EXTINF:{SegmentSeconds}.000000,\n{segment.Clip}/stream_{stream}/seg_{segment.Index}.m4s\n");
        }
        if (available == _split.Count) playlist.Append("#EXT-X-ENDLIST\n");
        return playlist.ToString();
    }

    private async Task<string> StitchedMediaAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_root, "stitched");
        Directory.CreateDirectory(folder);
        await EncodeAsync(folder, "c", "testsrc2", 440, 20, ["-output_ts_offset", "500"], cancellationToken);
        await EncodeAsync(folder, "a", "smptebars", 880, 6, [], cancellationToken);

        _stitched.AddRange(Enumerable.Range(0, 5).Select(index => new StitchedSegment($"c{index:00}.ts", false, false, false)));
        _stitched.AddRange(Enumerable.Range(0, 3).Select(index => new StitchedSegment($"a{index:00}.ts", index == 0, true, false)));
        _stitched.AddRange(Enumerable.Range(5, 5).Select(index => new StitchedSegment($"c{index:00}.ts", index == 5, false, index == 6)));
        return folder;
    }

    private static Task EncodeAsync(string folder, string prefix, string picture, int tone, int seconds, string[] timing, CancellationToken cancellationToken) =>
        FfmpegTool.RunAsync(cancellationToken,
        [
            "-f", "lavfi", "-i", $"{picture}=size=640x360:rate=25:duration={seconds}",
            "-f", "lavfi", "-i", $"sine=frequency={tone}:duration={seconds}",
            "-c:v", "libx264", "-preset", "veryfast", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p",
            "-force_key_frames", $"expr:gte(t,n_forced*{SegmentSeconds})",
            "-c:a", "aac",
            .. timing,
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-hls_playlist_type", "vod",
            "-hls_segment_filename", Path.Combine(folder, prefix + "%02d.ts"), Path.Combine(folder, prefix + ".m3u8")
        ]);

    private async Task<string> LiveMediaAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_root, "upstream");
        Directory.CreateDirectory(folder);
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=40",
            "-f", "lavfi", "-i", "sine=duration=40",
            "-c:v", "libx264", "-preset", "veryfast", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p",
            "-force_key_frames", $"expr:gte(t,n_forced*{SegmentSeconds})",
            "-c:a", "aac",
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-hls_playlist_type", "vod",
            "-hls_segment_filename", Path.Combine(folder, "v%02d.ts"), Path.Combine(folder, "vod.m3u8"));
        return folder;
    }

    private IptvChannel Serve(string media, string playlistPath = "/live.m3u8")
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync(_listener, media, _serving.Token);

        var channel = new IptvChannel
        {
            ExternalChannelId = "stitched",
            Name = "Stitched Live",
            StreamUrl = $"http://127.0.0.1:{port}{playlistPath}",
            PlaylistId = Guid.NewGuid(),
            VideoCodec = "h264",
            VideoProfile = "High",
            VideoLevel = 41,
            VideoHeight = 360,
            VideoFrameRate = 25,
            VideoInterlaced = false,
        };
        _repository.GetChannelWithPlaylistAsync(channel.Id).Returns(channel);
        return channel;
    }

    private async Task AcceptAsync(TcpListener listener, string media, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            _ = AnswerAsync(client, media, cancellationToken);
        }
    }

    private async Task AnswerAsync(TcpClient client, string media, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                var network = client.GetStream();
                var path = await RequestPathAsync(network, cancellationToken);
                if (path is null) return;

                var stitched = _stitched.FindIndex(segment => "/" + segment.Name == path);
                if (path == "/live.m3u8")
                {
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(LivePlaylist(media)), cancellationToken);
                }
                else if (path == "/stitched.m3u8")
                {
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(StitchedPlaylist()), cancellationToken);
                }
                else if (path == "/key")
                {
                    await WriteAsync(network, "application/octet-stream", _key, cancellationToken);
                }
                else if (path == "/captioned.m3u8")
                {
                    const string master = "#EXTM3U\n#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"English\",LANGUAGE=\"en\",DEFAULT=NO,URI=\"stitched_subs.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=1000000,SUBTITLES=\"subs\"\nstitched.m3u8\n";
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(master), cancellationToken);
                }
                else if (path == "/stitched_subs.m3u8")
                {
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(SubtitlePlaylist()), cancellationToken);
                }
                else if (path.StartsWith("/subs/", StringComparison.Ordinal) && _stitched.Any(segment => path == $"/subs/{segment.Name}.vtt"))
                {
                    await WriteAsync(network, "text/vtt", Encoding.UTF8.GetBytes(SubtitleSegment(media, path["/subs/".Length..^".vtt".Length])), cancellationToken);
                }
                else if (path == "/split.m3u8")
                {
                    const string master = "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud\",NAME=\"English\",DEFAULT=YES,URI=\"split_a.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=1000000,AUDIO=\"aud\"\nsplit_v.m3u8\n";
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(master), cancellationToken);
                }
                else if (path is "/split_v.m3u8" or "/split_a.m3u8")
                {
                    await WriteAsync(network, "application/vnd.apple.mpegurl", Encoding.ASCII.GetBytes(SplitPlaylist(path == "/split_v.m3u8" ? 0 : 1)), cancellationToken);
                }
                else if (path.StartsWith("/c/stream_", StringComparison.Ordinal) || path.StartsWith("/a/stream_", StringComparison.Ordinal))
                {
                    var lost = _split.Any(segment => segment.AudioLost && path == $"/{segment.Clip}/stream_1/seg_{segment.Index}.m4s");
                    var file = Path.Combine(media, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    if (!lost && !path.Contains("..", StringComparison.Ordinal) && File.Exists(file))
                    {
                        await WriteAsync(network, "video/mp4", await File.ReadAllBytesAsync(file, cancellationToken), cancellationToken);
                    }
                }
                else if (stitched >= 0)
                {
                    var segment = _stitched[stitched];
                    if (segment.Lost) return;
                    var bytes = await File.ReadAllBytesAsync(Path.Combine(media, segment.Name), cancellationToken);
                    await WriteAsync(network, "video/mp2t", segment.Encrypted ? Encrypt(bytes, stitched) : bytes, cancellationToken);
                }
                else if (path == "/" + UnansweredSegment)
                {
                    Interlocked.Increment(ref _unansweredRequests);
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                else
                {
                    var file = Path.Combine(media, Path.GetFileName(path));
                    if (File.Exists(file)) await WriteAsync(network, "video/mp2t", await File.ReadAllBytesAsync(file, cancellationToken), cancellationToken);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private string LivePlaylist(string media)
    {
        _liveSince ??= DateTime.UtcNow;
        var total = Directory.GetFiles(media, "v*.ts").Length;
        var available = Math.Min(total, 3 + (int)((DateTime.UtcNow - _liveSince.Value).TotalSeconds / SegmentSeconds));
        var first = Math.Max(0, available - 6);
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:{SegmentSeconds}\n#EXT-X-MEDIA-SEQUENCE:{first}\n");
        for (var index = first; index < available; index++)
        {
            playlist.Append($"#EXTINF:{SegmentSeconds}.000000,\nv{index:00}.ts\n");
        }
        return playlist.ToString();
    }

    private string StitchedPlaylist()
    {
        _liveSince ??= DateTime.UtcNow;
        var available = Math.Min(_stitched.Count, 3 + (int)((DateTime.UtcNow - _liveSince.Value).TotalSeconds / SegmentSeconds));
        var first = Math.Max(0, available - 6);
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:{SegmentSeconds}\n#EXT-X-MEDIA-SEQUENCE:{first}\n");
        for (var index = first; index < available; index++)
        {
            var segment = _stitched[index];
            if (segment.Discontinuity) playlist.Append("#EXT-X-DISCONTINUITY\n");
            if (_dated && (index == first || segment.Discontinuity)) playlist.Append(DateOf(index));
            playlist.Append(segment.Encrypted ? "#EXT-X-KEY:METHOD=AES-128,URI=\"/key\"\n" : "#EXT-X-KEY:METHOD=NONE\n");
            playlist.Append($"#EXTINF:{SegmentSeconds}.000000,\n{segment.Name}\n");
        }
        if (available == _stitched.Count) playlist.Append("#EXT-X-ENDLIST\n");
        return playlist.ToString();
    }

    private static string DateOf(int index) =>
        $"#EXT-X-PROGRAM-DATE-TIME:{LiveDate.AddSeconds(index * SegmentSeconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture)}\n";

    private byte[] Encrypt(byte[] segment, long sequence)
    {
        var iv = new byte[16];
        for (var index = 0; index < 8; index++) iv[15 - index] = (byte)(sequence >> (8 * index));
        using var aes = Aes.Create();
        aes.Key = _key;
        return aes.EncryptCbc(segment, iv, PaddingMode.PKCS7);
    }

    private static async Task WaitForSecondsAsync(string playlist, double seconds, TimeSpan limit, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (PlaylistSeconds(playlist) < seconds && watch.Elapsed < limit)
        {
            await Task.Delay(500, cancellationToken);
        }
    }

    private static double PlaylistSeconds(string playlist) =>
        File.Exists(playlist)
            ? File.ReadAllLines(playlist).Where(line => line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                .Sum(line => double.Parse(line[8..].TrimEnd(','), System.Globalization.CultureInfo.InvariantCulture))
            : 0;

    private static (List<double> Video, List<double> Audio) Timeline(string playlist)
    {
        var video = new List<double>();
        var audio = new List<double>();
        var folder = Path.GetDirectoryName(playlist) ?? string.Empty;
        foreach (var name in File.ReadAllLines(playlist).Where(line => line.Length > 0 && !line.StartsWith('#')))
        {
            var stream = File.ReadAllBytes(Path.Combine(folder, name));
            var programMap = -1;
            var kinds = new Dictionary<int, byte>();
            for (var at = 0; at + 188 <= stream.Length; at += 188)
            {
                var pid = ((stream[at + 1] & 0x1F) << 8) | stream[at + 2];
                var control = (stream[at + 3] >> 4) & 3;
                if ((stream[at + 1] & 0x40) == 0 || (control & 1) == 0) continue;
                var payload = (control & 2) != 0 ? at + 5 + stream[at + 4] : at + 4;
                if (pid == 0)
                {
                    var section = payload + 1 + stream[payload];
                    programMap = ((stream[section + 10] & 0x1F) << 8) | stream[section + 11];
                }
                else if (pid == programMap)
                {
                    var section = payload + 1 + stream[payload];
                    var end = section + 3 + (((stream[section + 1] & 0x0F) << 8) | stream[section + 2]) - 4;
                    for (var entry = section + 12 + (((stream[section + 10] & 0x0F) << 8) | stream[section + 11]); entry + 5 <= end; entry += 5 + (((stream[entry + 3] & 0x0F) << 8) | stream[entry + 4]))
                    {
                        kinds[((stream[entry + 1] & 0x1F) << 8) | stream[entry + 2]] = stream[entry];
                    }
                }
                else if (kinds.TryGetValue(pid, out var kind) && stream[payload] == 0 && stream[payload + 1] == 0 && stream[payload + 2] == 1 && (stream[payload + 7] & 0x80) != 0)
                {
                    var at90k = (stream[payload + 7] & 0x40) != 0 ? payload + 14 : payload + 9;
                    var seconds = ReadTimestamp(stream, at90k) / 90_000.0;
                    if (kind == 0x1B) video.Add(seconds);
                    else if (kind == 0x0F) audio.Add(seconds);
                }
            }
        }
        return (video, audio);
    }

    private static long ReadTimestamp(byte[] buffer, int at) =>
        ((long)(buffer[at] & 0x0E) << 29) | ((long)buffer[at + 1] << 22) | ((long)(buffer[at + 2] & 0xFE) << 14) | ((long)buffer[at + 3] << 7) | ((long)buffer[at + 4] >> 1);

    private static IEnumerable<double> Steps(List<double> times) => times.Zip(times.Skip(1)).Select(pair => pair.Second - pair.First);

    private async Task<string?> RequestPathAsync(NetworkStream network, CancellationToken cancellationToken)
    {
        var request = new byte[8192];
        var received = 0;
        while (received < request.Length)
        {
            var read = await network.ReadAsync(request.AsMemory(received), cancellationToken);
            if (read == 0) return null;
            received += read;
            var text = Encoding.ASCII.GetString(request, 0, received);
            if (!text.Contains("\r\n\r\n", StringComparison.Ordinal)) continue;
            if (text.Contains("\r\nUser-Agent: Lavf", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref _requestsFromFfmpeg);
            return text.Split(' ')[1].Split('?')[0];
        }
        return null;
    }

    private static async Task WriteAsync(NetworkStream network, string contentType, byte[] body, CancellationToken cancellationToken)
    {
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await network.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken);
        await network.WriteAsync(body, cancellationToken);
    }

    private string PlaylistOf(string? url)
    {
        url.Should().NotBeNull();
        var parts = (url ?? string.Empty).Split('/');
        return Path.Combine(_root, TimeshiftCoordinator.TimeshiftSubdirectory, parts[^3], parts[^2], "index.m3u8");
    }

    private static int SegmentCount(string playlist) =>
        File.Exists(playlist) ? File.ReadAllLines(playlist).Count(line => line.StartsWith("#EXTINF", StringComparison.Ordinal)) : 0;

    private static async Task<TimeSpan> LongestQuietUntilAsync(string playlist, int segments, TimeSpan limit, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var count = SegmentCount(playlist);
        var lastChange = watch.Elapsed;
        var longest = TimeSpan.Zero;
        while (count < segments && watch.Elapsed < limit)
        {
            await Task.Delay(250, cancellationToken);
            var now = SegmentCount(playlist);
            if (now == count) continue;

            if (watch.Elapsed - lastChange > longest) longest = watch.Elapsed - lastChange;
            count = now;
            lastChange = watch.Elapsed;
        }
        return count < segments ? limit : longest;
    }

    private IptvManager Manager()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { UseHardwareAcceleration = false });
        var slots = new EncodeSlots([_coordinator]);
        var signer = Substitute.For<IStreamingTokenSigner>();
        signer.Sign(default!, default!, default).ReturnsForAnyArgs("token");
        var users = Substitute.For<IUserManager>();
        users.GetUserAccountAsync(Arg.Any<Guid>()).Returns(new UserVM
        {
            HasAllIptvAccess = true,
            Profiles = new List<UserProfileVM> { new() { Id = _profileId, HasAllIptvAccess = true } }
        });
        var protector = Substitute.For<IIptvSecretProtector>();

        return new IptvManager(
            _repository,
            Substitute.For<IIptvEpgService>(),
            users,
            Substitute.For<ITaskQueueManager>(),
            _coordinator,
            _tuners,
            signer,
            new TimeshiftVideo(settings, Substitute.For<IHardwareCapabilityService>(), slots, NullLogger<TimeshiftVideo>.Instance),
            slots,
            Substitute.For<IIptvChannelLoader>(),
            new IptvUpstreamResolver(protector),
            new LiveInputResolver(new PlainHttp(), new FfmpegSegmentRemuxer(NullLogger<FfmpegSegmentRemuxer>.Instance), NullLogger<LiveInputResolver>.Instance),
            protector,
            NullLogger<IptvManager>.Instance);
    }
}
